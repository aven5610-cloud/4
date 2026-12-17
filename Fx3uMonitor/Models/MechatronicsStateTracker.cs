namespace Fx3uMonitor.Models;

public enum WorkpieceMaterial
{
    None,
    Plastic,
    Metal
}

public enum ActiveFlowMode
{
    None,
    Homing,
    Single,
    Continuous,
    Skip
}

public sealed record MechatronicsSnapshot(
    bool IsEmsTriggered,
    bool IsAtHome,
    ActiveFlowMode FlowMode,
    int ActiveStepIndex,
    string ModeText,
    string StepPhase,
    WorkpieceMaterial Material,
    string StampCylinderStatus,
    string DrillCylinderStatus,
    string ClampCylinderStatus,
    bool TurntableRunning,
    bool TurntablePositioned,
    bool DrillMotorRunning,
    bool FeedSensorOn,
    bool DischargeSensorOn,
    bool RedLampOn,
    bool YellowLampOn,
    bool GreenLampOn,
    bool StopButtonOn,
    bool Cos1WorkMode,
    bool Cos2LeftOn,
    bool Cos2RightOn,
    bool StartResetButtonOn,
    int PlasticCount,
    int MetalCount,
    int TotalCount);

/// <summary>
/// 依據機電整合丙級第四題（分度盤／蓋印／鑽孔／材質感測）X/Y 狀態推算步進階段、材質與產量計數。
/// </summary>
public sealed class MechatronicsStateTracker
{
    private WorkpieceMaterial _latchedMaterial = WorkpieceMaterial.None;
    private bool _prevDischargeOn;
    private bool _stopRequested;

    public int PlasticCount { get; private set; }
    public int MetalCount { get; private set; }
    public int TotalCount => PlasticCount + MetalCount;

    public void ResetCounters()
    {
        PlasticCount = 0;
        MetalCount = 0;
        _latchedMaterial = WorkpieceMaterial.None;
        _prevDischargeOn = false;
        _stopRequested = false;
    }

    public MechatronicsSnapshot Update(ReadOnlySpan<bool> x, ReadOnlySpan<bool> y)
    {
        if (x.Length < 16 || y.Length < 16)
        {
            throw new ArgumentException("X 與 Y 狀態陣列長度必須至少為 16。");
        }

        // X 點位對照
        bool a1 = x[0];       // X0 蓋印缸下端點
        bool a0 = x[1];       // X1 蓋印缸上端點
        bool b1 = x[2];       // X2 鑽孔缸下端點
        bool b0 = x[3];       // X3 鑽孔缸上端點
        bool c0 = x[4];       // X4 夾料缸後端點
        bool c1 = x[5];       // X5 夾料缸前端點
        bool s0 = x[6];       // X6 分度盤定位
        bool s1 = x[7];       // X7 材質感測 (ON=金屬, OFF=塑膠)
        bool p0 = x[8];       // X10 進料感測
        bool p1 = x[9];       // X11 出料感測
        bool stopBtn = x[10]; // X12 STOP 停止鈕
        bool cos1 = x[11];    // X13 復歸/工作模式
        bool cos2L = x[12];   // X14 單一/指定(跳躍)
        bool cos2R = x[13];   // X15 單一/連續循環
        bool stRst = x[14];   // X16 ST/RST 啟動/復歸鈕
        bool emsOk = x[15];   // X17 急停 (NC: ON=正常, OFF=急停)

        // Y 點位對照
        bool yStampDown = y[0];  // Y0
        bool yDrillDown = y[2];  // Y2
        bool yDrillUp = y[3];    // Y3
        bool yClampBack = y[4];  // Y4
        bool yClampOut = y[5];   // Y5
        bool yTurntable = y[6];  // Y6
        bool yDrillMotor = y[7]; // Y7
        bool redLamp = y[13];    // Y15 RL
        bool yellowLamp = y[14]; // Y16 YL
        bool greenLamp = y[15];  // Y17 GL

        bool isEmsTriggered = !emsOk;
        bool isAtHome = a0 && !a1 && b0 && !b1 && c0 && !c1 && s0 && !yTurntable && !yDrillMotor;

        if (stopBtn)
        {
            _stopRequested = true;
        }
        else if (isAtHome && greenLamp && !redLamp)
        {
            _stopRequested = false;
        }

        // 栓鎖材質（X7 ON = 金屬；進料 p0 時若 X7 OFF 則暫定塑膠，若後續看到鑽孔動作亦視為金屬）
        if (s1)
        {
            _latchedMaterial = WorkpieceMaterial.Metal;
        }
        else if (p0 && _latchedMaterial == WorkpieceMaterial.None)
        {
            _latchedMaterial = WorkpieceMaterial.Plastic;
        }

        if (yClampOut || c1 || yDrillDown || b1 || yDrillMotor)
        {
            _latchedMaterial = WorkpieceMaterial.Metal;
        }

        // 出料完成計數（p1 由 ON 轉 OFF 代表人工取出完成）
        if (!isEmsTriggered && _prevDischargeOn && !p1)
        {
            if (_latchedMaterial == WorkpieceMaterial.Metal)
            {
                MetalCount++;
            }
            else
            {
                PlasticCount++;
            }
            _latchedMaterial = WorkpieceMaterial.None;
        }
        _prevDischargeOn = p1;

        ActiveFlowMode flowMode = DetermineFlowMode(cos1, cos2L, cos2R);
        string modeText = DetermineModeText(flowMode);
        string stepPhase = DetermineStepPhase(
            isEmsTriggered, isAtHome, cos1, p0, p1,
            a1, b1, c1, yStampDown, yDrillDown, yClampOut, yTurntable, yDrillMotor,
            redLamp, yellowLamp, greenLamp);

        int activeStepIndex = DetermineActiveStepIndex(
            flowMode, isEmsTriggered, isAtHome, stRst, _stopRequested,
            p0, p1, a1, b1, c1,
            yStampDown, yDrillDown, yClampOut, yTurntable, yDrillMotor,
            redLamp, yellowLamp, greenLamp);

        string stampStatus = FormatCylinderStatus(a0, a1, yStampDown, "上位", "下位");
        string drillStatus = FormatCylinderStatus(b0, b1, yDrillDown, "上位", "下位", yDrillUp);
        string clampStatus = FormatCylinderStatus(c0, c1, yClampOut, "後位(鬆開)", "前位(夾緊)", yClampBack);

        return new MechatronicsSnapshot(
            IsEmsTriggered: isEmsTriggered,
            IsAtHome: isAtHome,
            FlowMode: flowMode,
            ActiveStepIndex: activeStepIndex,
            ModeText: modeText,
            StepPhase: stepPhase,
            Material: _latchedMaterial,
            StampCylinderStatus: stampStatus,
            DrillCylinderStatus: drillStatus,
            ClampCylinderStatus: clampStatus,
            TurntableRunning: yTurntable,
            TurntablePositioned: s0,
            DrillMotorRunning: yDrillMotor,
            FeedSensorOn: p0,
            DischargeSensorOn: p1,
            RedLampOn: redLamp,
            YellowLampOn: yellowLamp,
            GreenLampOn: greenLamp,
            StopButtonOn: stopBtn,
            Cos1WorkMode: cos1,
            Cos2LeftOn: cos2L,
            Cos2RightOn: cos2R,
            StartResetButtonOn: stRst,
            PlasticCount: PlasticCount,
            MetalCount: MetalCount,
            TotalCount: TotalCount);
    }

    private static ActiveFlowMode DetermineFlowMode(bool cos1, bool cos2L, bool cos2R)
    {
        if (!cos1) return ActiveFlowMode.Homing;
        if (cos2L) return ActiveFlowMode.Skip;
        if (cos2R) return ActiveFlowMode.Continuous;
        return ActiveFlowMode.Single;
    }

    private static string DetermineModeText(ActiveFlowMode flowMode) => flowMode switch
    {
        ActiveFlowMode.Homing => "復歸模式 (COS1)",
        ActiveFlowMode.Skip => "指定功能 / 跳躍 (COS2_L)",
        ActiveFlowMode.Continuous => "連續循環 (COS2_R)",
        ActiveFlowMode.Single => "單一循環",
        _ => "-"
    };

    private static int DetermineActiveStepIndex(
        ActiveFlowMode flowMode,
        bool isEmsTriggered,
        bool isAtHome,
        bool stRst,
        bool stopRequested,
        bool p0,
        bool p1,
        bool a1,
        bool b1,
        bool c1,
        bool yStampDown,
        bool yDrillDown,
        bool yClampOut,
        bool yTurntable,
        bool yDrillMotor,
        bool redLamp,
        bool yellowLamp,
        bool greenLamp)
    {
        if (isEmsTriggered)
        {
            return -1;
        }

        switch (flowMode)
        {
            case ActiveFlowMode.Homing:
                // 0: 確認急停解除且切至復歸模式
                // 1: 按下 ST/RST 啟動復歸
                // 2: YL 閃爍，氣壓缸復歸
                // 3: 轉盤回歸定位點
                // 4: 復歸完成，待機燈 GL 亮
                if (isAtHome && greenLamp && !yellowLamp) return 4;
                if (yTurntable) return 3;
                if (yellowLamp || !isAtHome) return 2;
                if (stRst) return 1;
                return 0;

            case ActiveFlowMode.Single:
                // 0: 待機原點，第0站放入料件
                // 1: 按下 ST/RST，RL 亮、GL 滅
                // 2: 判別材質 / 進料傳送
                // 3: 第1站：蓋印作業
                // 4: 第2站：夾料鑽孔作業
                // 5: 第3站：黃燈亮，等候人工取出
                // 6: 取出完成，回到待機原點
                if (p1 && yellowLamp) return 5;
                if (yDrillDown || b1 || yDrillMotor || yClampOut || c1) return 4;
                if (yStampDown || a1) return 3;
                if (redLamp && (yTurntable || p0)) return 2;
                if (stRst || redLamp) return 1;
                if (isAtHome && greenLamp && !redLamp) return p0 ? 0 : 6;
                return 0;

            case ActiveFlowMode.Continuous:
                // 0: 切至連續循環，按下 ST/RST
                // 1: 第0站進料並判別材質
                // 2: 第1站：蓋印作業
                // 3: 第2站：金屬料夾料鑽孔
                // 4: 第3站：出料等候取出
                // 5: 取出後延遲進入下一循環
                // 6: 按下 STOP，完成當下料件後回待機
                if (stopRequested) return 6;
                if (p1 && yellowLamp) return 4;
                if (yDrillDown || b1 || yDrillMotor || yClampOut || c1) return 3;
                if (yStampDown || a1) return 2;
                if (p0 && redLamp) return 1;
                if (redLamp) return 5;
                return 0;

            case ActiveFlowMode.Skip:
                // 0: 切至指定功能，按下 ST/RST
                // 1: 第0站進料並判別材質
                // 2: 第1站：金屬料跳過不蓋印｜塑膠料蓋印
                // 3: 第2站：金屬料夾料鑽孔
                // 4: 第3站：黃燈亮，等候人工取出
                // 5: 取出完成，回到待機原點
                if (p1 && yellowLamp) return 4;
                if (yDrillDown || b1 || yDrillMotor || yClampOut || c1) return 3;
                if (yStampDown || a1) return 2;
                if (redLamp && (yTurntable || p0)) return 1;
                if (isAtHome && greenLamp && !redLamp) return 5;
                return 0;

            default:
                return -1;
        }
    }

    private static string DetermineStepPhase(
        bool isEmsTriggered,
        bool isAtHome,
        bool cos1,
        bool p0,
        bool p1,
        bool a1,
        bool b1,
        bool c1,
        bool yStampDown,
        bool yDrillDown,
        bool yClampOut,
        bool yTurntable,
        bool yDrillMotor,
        bool redLamp,
        bool yellowLamp,
        bool greenLamp)
    {
        if (isEmsTriggered)
        {
            return "急停觸發 (EMS)";
        }
        if (!cos1 && (yellowLamp || !isAtHome))
        {
            return "原點復歸中";
        }
        if (p1 && yellowLamp)
        {
            return "第 3 站：出料等候取出";
        }
        if (yDrillDown || b1 || yDrillMotor || yClampOut || c1)
        {
            return "第 2 站：夾料 / 鑽孔作業";
        }
        if (yStampDown || a1)
        {
            return "第 1 站：蓋印作業";
        }
        if (yTurntable)
        {
            return "分度盤傳送中";
        }
        if (p0)
        {
            return "第 0 站：進料 / 材質判別";
        }
        if (isAtHome && greenLamp && !redLamp)
        {
            return "待機中（機械原點）";
        }
        return redLamp ? "自動運轉中" : "待機 / 準備中";
    }

    private static string FormatCylinderStatus(
        bool homeSensor,
        bool endSensor,
        bool forwardOut,
        string homeText,
        string endText,
        bool returnOut = false)
    {
        if (endSensor && !homeSensor) return endText;
        if (homeSensor && !endSensor) return homeText;
        if (forwardOut) return "動作中（伸出/下降）";
        if (returnOut) return "動作中（縮回/上升）";
        return "中間位置";
    }
}