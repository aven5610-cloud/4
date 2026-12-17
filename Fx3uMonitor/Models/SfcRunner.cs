namespace Fx3uMonitor.Models;

public enum SfcStep
{
    Step1_Idle = 1,
    Step2_SortAndDelay = 2,
    Step3_Index90 = 3,
    Step4_StampDown = 4,
    Step5_StampUp = 5,
    Step6_PlasticIndex180 = 6,
    Step6pp_MetalIndex90 = 60,
    Step3p_SkipMetalIndex180 = 31,
    Step4p_ClampExtend = 41,
    Step5p_DrillDown = 51,
    Step6p_DrillUp = 61,
    Step7p_ClampRetract = 71,
    Step8p_Index90ToDischarge = 81,
    Step7_DischargeWait = 7,
    Step8_ModeCheck = 8,
    Step22_EmergencyStop = 22,
    Step23_HomeDrillUp = 23,
    Step24_HomeClampBack = 24,
    Step25_HomeTurntable = 25,
    Step26_HomeComplete = 26
}

/// <summary>
/// 依據「十一、動作流程圖」實作之可執行 SFC 步進控制器（Step 1~8, 3'~8', 6'', 22~26）。
/// </summary>
public sealed class SfcRunner
{
    private readonly Func<DateTime> _utcNow;

    private bool _isRunning;
    private SfcStep _currentStep = SfcStep.Step1_Idle;
    private DateTime _stepEnteredAtUtc;
    private DateTime _t1StartedAtUtc;
    private bool _t1Active;

    private bool _mS1Metal;
    private bool _mStop;
    private bool _prevS0;
    private bool _turntableLeftHome;
    private int _s0PulseCount;

    private bool _softStartPulse;
    private bool _softStopPulse;

    public SfcRunner(Func<DateTime>? utcNow = null)
    {
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _stepEnteredAtUtc = _utcNow();
    }

    public bool IsRunning => _isRunning;
    public SfcStep CurrentStep => _currentStep;
    public bool LatchedMetal => _mS1Metal;
    public bool LatchedStop => _mStop;

    public event Action<string>? StepLog;

    public void Start()
    {
        _isRunning = true;
        _mS1Metal = false;
        _mStop = false;
        _t1Active = false;
        _softStartPulse = false;
        _softStopPulse = false;
        TransitionTo(SfcStep.Step1_Idle, "啟動 SFC 流程控制器 -> 進入步驟 1 (待機)");
    }

    public void Stop()
    {
        _isRunning = false;
        _t1Active = false;
        _softStartPulse = false;
        _softStopPulse = false;
        StepLog?.Invoke("停止 SFC 流程控制器");
    }

    /// <summary>由 PC 畫面觸發一次相當於按下 ST/RST 按鈕的訊號。</summary>
    public void TriggerSoftwareStart() => _softStartPulse = true;

    /// <summary>由 PC 畫面觸發一次相當於按下 STOP 按鈕的訊號。</summary>
    public void TriggerSoftwareStop() => _softStopPulse = true;

    /// <summary>
    /// 依據目前 X0~X17 輸入更新 SFC 狀態，並回傳目標 Y0~Y17 輸出陣列（null 表示不需要更新 Y）。
    /// </summary>
    public bool[]? Update(ReadOnlySpan<bool> x, ReadOnlySpan<bool> currentY)
    {
        if (x.Length < 16 || currentY.Length < 16)
        {
            throw new ArgumentException("X 與 Y 狀態陣列長度必須至少為 16。");
        }
        if (!_isRunning)
        {
            return null;
        }

        bool a1 = x[0];       // X0 蓋印缸下端點
        bool a0 = x[1];       // X1 蓋印缸上端點
        bool b1 = x[2];       // X2 鑽孔缸下端點
        bool b0 = x[3];       // X3 鑽孔缸上端點
        bool c0 = x[4];       // X4 夾料缸後端點
        bool c1 = x[5];       // X5 夾料缸前端點
        bool s0 = x[6];       // X6 分度盤定位
        bool s1 = x[7];       // X7 材質感測 (ON=金屬)
        bool p0 = x[8];       // X10 進料感測
        bool p1 = x[9];       // X11 出料感測
        bool stopBtn = x[10] || _softStopPulse; // X12 STOP
        bool cos1Work = x[11]; // X13 COS1 (ON=工作, OFF=復歸)
        bool cos2L = x[12];    // X14 COS2_L 指定(跳躍)
        bool cos2R = x[13];    // X15 COS2_R 連續
        bool stRst = x[14] || _softStartPulse; // X16 ST/RST
        bool emsOk = x[15];    // X17 EMS NC (ON=正常, OFF=急停)

        _softStartPulse = false;
        _softStopPulse = false;

        if (stopBtn)
        {
            _mStop = true;
        }

        // 任何狀態按下急停 (!X17) -> 步驟 22
        if (!emsOk && _currentStep != SfcStep.Step22_EmergencyStop)
        {
            _t1Active = false;
            TransitionTo(SfcStep.Step22_EmergencyStop, "緊急停止觸發 (X17=OFF) -> 步驟 22");
        }

        // 更新分度盤脈衝計數
        if (!s0)
        {
            _turntableLeftHome = true;
        }
        else if (_turntableLeftHome && !_prevS0 && s0)
        {
            _s0PulseCount++;
            _turntableLeftHome = false;
        }
        _prevS0 = s0;

        DateTime now = _utcNow();
        bool isAtHome = a0 && !a1 && b0 && !b1 && c0 && !c1 && s0;

        switch (_currentStep)
        {
            case SfcStep.Step1_Idle:
                if (cos1Work && isAtHome && p0 && stRst)
                {
                    _mS1Metal = s1;
                    _mStop = false;
                    TransitionTo(SfcStep.Step2_SortAndDelay,
                        $"工作模式啟動 (進料 p0=ON, 材質={(_mS1Metal ? "金屬" : "塑膠")}) -> 步驟 2");
                }
                else if (!cos1Work && stRst && !isAtHome)
                {
                    _t1StartedAtUtc = now;
                    _t1Active = true;
                    TransitionTo(SfcStep.Step23_HomeDrillUp, "復歸模式啟動 -> 步驟 23");
                }
                break;

            case SfcStep.Step2_SortAndDelay:
                if (s1) _mS1Metal = true;
                bool t0Done = (now - _stepEnteredAtUtc).TotalMilliseconds >= 1500;
                if (p0 && !p1 && t0Done)
                {
                    if (cos2L && _mS1Metal)
                    {
                        ResetTurntableCounter(s0);
                        TransitionTo(SfcStep.Step3p_SkipMetalIndex180, "跳躍功能(鋁料) -> 步驟 3' (分度盤轉 180°)");
                    }
                    else
                    {
                        ResetTurntableCounter(s0);
                        TransitionTo(SfcStep.Step3_Index90, "進料延遲 T0 完成 -> 步驟 3 (分度盤轉 90°)");
                    }
                }
                break;

            case SfcStep.Step3_Index90:
                if (_s0PulseCount >= 1)
                {
                    TransitionTo(SfcStep.Step4_StampDown, "分度盤定位 s0 -> 步驟 4 (蓋印缸下降 A)");
                }
                break;

            case SfcStep.Step4_StampDown:
                if (a1)
                {
                    TransitionTo(SfcStep.Step5_StampUp, "蓋印下端點 a1 -> 步驟 5 (蓋印缸上升)");
                }
                break;

            case SfcStep.Step5_StampUp:
                if (a0)
                {
                    ResetTurntableCounter(s0);
                    if (_mS1Metal)
                    {
                        TransitionTo(SfcStep.Step6pp_MetalIndex90, "鋁料 (M_s1) -> 步驟 6'' (分度盤轉 90°)");
                    }
                    else
                    {
                        TransitionTo(SfcStep.Step6_PlasticIndex180, "塑膠料 (/M_s1) -> 步驟 6 (分度盤轉 180°)");
                    }
                }
                break;

            case SfcStep.Step6_PlasticIndex180:
                if (_s0PulseCount >= 2)
                {
                    TransitionTo(SfcStep.Step7_DischargeWait, "C2 計數完成 (180°) -> 步驟 7 (黃燈亮/手動出料)");
                }
                break;

            case SfcStep.Step6pp_MetalIndex90:
                if (_s0PulseCount >= 1)
                {
                    TransitionTo(SfcStep.Step4p_ClampExtend, "s0 定位 -> 步驟 4' (夾料缸前進 C+)");
                }
                break;

            case SfcStep.Step3p_SkipMetalIndex180:
                if (_s0PulseCount >= 2)
                {
                    TransitionTo(SfcStep.Step4p_ClampExtend, "C1 計數完成 (180°) -> 步驟 4' (夾料缸前進 C+)");
                }
                break;

            case SfcStep.Step4p_ClampExtend:
                if (c1)
                {
                    TransitionTo(SfcStep.Step5p_DrillDown, "夾料前端點 c1 -> 步驟 5' (鑽孔馬達 R2 / 下降 B+)");
                }
                break;

            case SfcStep.Step5p_DrillDown:
                if (b1)
                {
                    TransitionTo(SfcStep.Step6p_DrillUp, "鑽孔下端點 b1 -> 步驟 6' (鑽孔缸上升 B-)");
                }
                break;

            case SfcStep.Step6p_DrillUp:
                if (b0)
                {
                    TransitionTo(SfcStep.Step7p_ClampRetract, "鑽孔上端點 b0 -> 步驟 7' (鑽孔停止 / 夾料後退 C-)");
                }
                break;

            case SfcStep.Step7p_ClampRetract:
                if (c0)
                {
                    ResetTurntableCounter(s0);
                    TransitionTo(SfcStep.Step8p_Index90ToDischarge, "夾料後端點 c0 -> 步驟 8' (分度盤轉 90°)");
                }
                break;

            case SfcStep.Step8p_Index90ToDischarge:
                if (_s0PulseCount >= 1 && p1)
                {
                    TransitionTo(SfcStep.Step7_DischargeWait, "s0 & p1 到達出料 -> 步驟 7 (黃燈亮/手動出料)");
                }
                break;

            case SfcStep.Step7_DischargeWait:
                if (!p1)
                {
                    TransitionTo(SfcStep.Step8_ModeCheck, "出料取出 (/p1) -> 步驟 8 (黃燈滅/模式判別)");
                }
                break;

            case SfcStep.Step8_ModeCheck:
                if (cos2R && !cos2L && !_mStop)
                {
                    if (p0)
                    {
                        _mS1Metal = s1;
                        _mStop = false;
                        TransitionTo(SfcStep.Step2_SortAndDelay, "連續循環 (手動進料 p0=ON) -> 回到步驟 2");
                    }
                }
                else
                {
                    TransitionTo(SfcStep.Step1_Idle, "循環結束 -> 回到步驟 1 (待機)");
                }
                break;

            case SfcStep.Step22_EmergencyStop:
                if (emsOk && !cos1Work && stRst)
                {
                    _t1StartedAtUtc = now;
                    _t1Active = true;
                    TransitionTo(SfcStep.Step23_HomeDrillUp, "急停解除 + 自動復歸 -> 步驟 23 (鑽孔缸上升/黃燈閃爍)");
                }
                break;

            case SfcStep.Step23_HomeDrillUp:
                if (b0)
                {
                    TransitionTo(SfcStep.Step24_HomeClampBack, "鑽孔上端點 b0 -> 步驟 24 (夾料缸後退 C-)");
                }
                break;

            case SfcStep.Step24_HomeClampBack:
                if (c0)
                {
                    ResetTurntableCounter(s0);
                    TransitionTo(SfcStep.Step25_HomeTurntable, "夾料後端點 c0 -> 步驟 25 (分度盤轉一格 R1)");
                }
                break;

            case SfcStep.Step25_HomeTurntable:
                bool t1Done = _t1Active && (now - _t1StartedAtUtc).TotalMilliseconds >= 3000;
                if (s0 && (_s0PulseCount >= 1 || isAtHome) && t1Done)
                {
                    _t1Active = false;
                    TransitionTo(SfcStep.Step26_HomeComplete, "s0 & T1 (3秒) 完成 -> 步驟 26 (回機械原點)");
                }
                break;

            case SfcStep.Step26_HomeComplete:
                TransitionTo(SfcStep.Step1_Idle, "復歸完成 -> 回到步驟 1 (待機)");
                break;
        }

        return ComputeDesiredOutputs(currentY, now);
    }

    private bool[] ComputeDesiredOutputs(ReadOnlySpan<bool> currentY, DateTime now)
    {
        bool[] y = new bool[16];

        // 步驟 22 急停時：夾料缸(Y4/Y5)維持原狀不可掉落，其餘電磁閥/馬達/燈號全滅
        if (_currentStep == SfcStep.Step22_EmergencyStop)
        {
            y[4] = currentY[4];
            y[5] = currentY[5];
            return y;
        }

        bool blinkOn = _t1Active && ((int)((now - _t1StartedAtUtc).TotalMilliseconds / 500) % 2 == 0);

        switch (_currentStep)
        {
            case SfcStep.Step1_Idle:
            case SfcStep.Step26_HomeComplete:
                y[15] = true; // Y17 GL 待機燈亮
                break;

            case SfcStep.Step2_SortAndDelay:
            case SfcStep.Step8_ModeCheck:
                y[13] = true; // Y15 RL 運轉燈亮
                break;

            case SfcStep.Step3_Index90:
            case SfcStep.Step6_PlasticIndex180:
            case SfcStep.Step6pp_MetalIndex90:
            case SfcStep.Step3p_SkipMetalIndex180:
            case SfcStep.Step8p_Index90ToDischarge:
                y[6] = true;  // Y6 轉盤 R1
                y[13] = true; // Y15 RL
                break;

            case SfcStep.Step4_StampDown:
                y[0] = true;  // Y0 蓋印缸下降 A
                y[13] = true; // Y15 RL
                break;

            case SfcStep.Step5_StampUp:
                y[0] = false; // 蓋印缸上升
                y[13] = true; // Y15 RL
                break;

            case SfcStep.Step4p_ClampExtend:
                y[5] = true;  // Y5 夾料前進 C+
                y[13] = true; // Y15 RL
                break;

            case SfcStep.Step5p_DrillDown:
                y[2] = true;  // Y2 鑽孔下降 B+
                y[5] = true;  // 維持夾緊
                y[7] = true;  // Y7 鑽孔馬達 R2
                y[13] = true; // Y15 RL
                break;

            case SfcStep.Step6p_DrillUp:
                y[3] = true;  // Y3 鑽孔上升 B-
                y[5] = true;  // 維持夾緊
                y[7] = true;  // Y7 鑽孔馬達 R2
                y[13] = true; // Y15 RL
                break;

            case SfcStep.Step7p_ClampRetract:
                y[4] = true;  // Y4 夾料後退 C-
                y[13] = true; // Y15 RL
                break;

            case SfcStep.Step7_DischargeWait:
                y[13] = true; // Y15 RL
                y[14] = true; // Y16 YL 黃燈亮等候出料
                break;

            case SfcStep.Step23_HomeDrillUp:
                y[3] = true;    // Y3 B-
                y[14] = blinkOn; // YL 0.5s 閃爍
                break;

            case SfcStep.Step24_HomeClampBack:
                y[4] = true;    // Y4 C-
                y[14] = blinkOn; // YL 0.5s 閃爍
                break;

            case SfcStep.Step25_HomeTurntable:
                y[6] = true;    // Y6 R1
                y[14] = blinkOn; // YL 0.5s 閃爍
                break;
        }

        return y;
    }

    private void ResetTurntableCounter(bool currentS0)
    {
        _prevS0 = currentS0;
        _turntableLeftHome = !currentS0;
        _s0PulseCount = 0;
    }

    private void TransitionTo(SfcStep next, string logMessage)
    {
        _currentStep = next;
        _stepEnteredAtUtc = _utcNow();
        StepLog?.Invoke(logMessage);
    }

    public static string FormatStepName(SfcStep step) => step switch
    {
        SfcStep.Step1_Idle => "步驟 1：系統初始 / 待機 (GL亮)",
        SfcStep.Step2_SortAndDelay => "步驟 2：分揀材質 / 延遲 T0",
        SfcStep.Step3_Index90 => "步驟 3：分度盤轉 90° (R1)",
        SfcStep.Step4_StampDown => "步驟 4：蓋印缸下降 (A)",
        SfcStep.Step5_StampUp => "步驟 5：蓋印缸上升",
        SfcStep.Step6_PlasticIndex180 => "步驟 6：塑膠料分度盤轉 180°",
        SfcStep.Step6pp_MetalIndex90 => "步驟 6''：鋁料分度盤轉 90°",
        SfcStep.Step3p_SkipMetalIndex180 => "步驟 3'：跳躍鋁料分度盤轉 180°",
        SfcStep.Step4p_ClampExtend => "步驟 4'：夾料缸前進 (C+)",
        SfcStep.Step5p_DrillDown => "步驟 5'：鑽孔馬達 R2 / 下降 B(+)",
        SfcStep.Step6p_DrillUp => "步驟 6'：鑽孔缸上升 B(-)",
        SfcStep.Step7p_ClampRetract => "步驟 7'：鑽孔停止 / 夾料後退 C(-)",
        SfcStep.Step8p_Index90ToDischarge => "步驟 8'：分度盤轉 90° 至出料站",
        SfcStep.Step7_DischargeWait => "步驟 7：黃燈亮 / 手動出料",
        SfcStep.Step8_ModeCheck => "步驟 8：黃燈滅 / 模式判別",
        SfcStep.Step22_EmergencyStop => "步驟 22：緊急停止 (EMS)",
        SfcStep.Step23_HomeDrillUp => "步驟 23：復歸鑽孔缸上升 / YL閃爍",
        SfcStep.Step24_HomeClampBack => "步驟 24：復歸夾料缸後退 C(-)",
        SfcStep.Step25_HomeTurntable => "步驟 25：復歸分度盤轉一格 R1",
        SfcStep.Step26_HomeComplete => "步驟 26：復歸完成 / 待機燈亮",
        _ => step.ToString()
    };
}