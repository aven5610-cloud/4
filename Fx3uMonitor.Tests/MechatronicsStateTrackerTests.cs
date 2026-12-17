using Fx3uMonitor.Models;
using Xunit;

namespace Fx3uMonitor.Tests;

public sealed class MechatronicsStateTrackerTests
{
    private static (bool[] x, bool[] y) CreateHomeState()
    {
        bool[] x = new bool[16];
        bool[] y = new bool[16];

        x[1] = true;  // X1 a0 蓋印缸上端點
        x[3] = true;  // X3 b0 鑽孔缸上端點
        x[4] = true;  // X4 c0 夾料缸後端點
        x[6] = true;  // X6 s0 分度盤定位
        x[11] = true; // X13 COS1 工作模式
        x[15] = true; // X17 EMS NC 正常
        y[15] = true; // Y17 GL 待機綠燈

        return (x, y);
    }

    [Fact]
    public void Update_WhenEmsOff_ReportsEmsTriggered()
    {
        var tracker = new MechatronicsStateTracker();
        var (x, y) = CreateHomeState();
        x[15] = false; // X17 斷開

        MechatronicsSnapshot s = tracker.Update(x, y);

        Assert.True(s.IsEmsTriggered);
        Assert.Equal("急停觸發 (EMS)", s.StepPhase);
    }

    [Fact]
    public void Update_WhenAtHome_ReportsAtHomeAndIdlePhase()
    {
        var tracker = new MechatronicsStateTracker();
        var (x, y) = CreateHomeState();

        MechatronicsSnapshot s = tracker.Update(x, y);

        Assert.False(s.IsEmsTriggered);
        Assert.True(s.IsAtHome);
        Assert.Equal("單一循環", s.ModeText);
        Assert.Equal("待機中（機械原點）", s.StepPhase);
    }

    [Fact]
    public void Update_PlasticCycle_IncrementsPlasticCountOnDischargeRemoval()
    {
        var tracker = new MechatronicsStateTracker();
        var (x, y) = CreateHomeState();
        y[15] = false;
        y[13] = true; // RL 運轉燈

        // 1. 進料且 X7=OFF (塑膠)
        x[8] = true;  // X10 p0
        x[7] = false; // X7 s1
        var s1 = tracker.Update(x, y);
        Assert.Equal(WorkpieceMaterial.Plastic, s1.Material);

        // 2. 第 1 站蓋印
        x[8] = false;
        y[0] = true;
        var s2 = tracker.Update(x, y);
        Assert.Equal("第 1 站：蓋印作業", s2.StepPhase);

        // 3. 第 3 站出料等候
        y[0] = false;
        x[9] = true;  // X11 p1
        y[14] = true; // Y16 YL
        var s3 = tracker.Update(x, y);
        Assert.Equal("第 3 站：出料等候取出", s3.StepPhase);
        Assert.Equal(0, s3.PlasticCount);

        // 4. 人工取出工件 (X11 ON -> OFF)
        x[9] = false;
        y[14] = false;
        var s4 = tracker.Update(x, y);
        Assert.Equal(1, s4.PlasticCount);
        Assert.Equal(0, s4.MetalCount);
        Assert.Equal(1, s4.TotalCount);
    }

    [Fact]
    public void Update_MetalCycle_IncrementsMetalCountAndResets()
    {
        var tracker = new MechatronicsStateTracker();
        var (x, y) = CreateHomeState();
        y[15] = false;
        y[13] = true;

        // 1. 進料且 X7=ON (金屬)
        x[8] = true;
        x[7] = true;
        var s1 = tracker.Update(x, y);
        Assert.Equal(WorkpieceMaterial.Metal, s1.Material);

        // 2. 第 2 站夾料/鑽孔
        x[8] = false;
        x[7] = false;
        y[5] = true; // 夾料伸出
        y[7] = true; // 鑽孔馬達
        var s2 = tracker.Update(x, y);
        Assert.Equal("第 2 站：夾料 / 鑽孔作業", s2.StepPhase);

        // 3. 出料到達與取出
        y[5] = false;
        y[7] = false;
        x[9] = true;
        tracker.Update(x, y);

        x[9] = false;
        var s4 = tracker.Update(x, y);
        Assert.Equal(0, s4.PlasticCount);
        Assert.Equal(1, s4.MetalCount);
        Assert.Equal(1, s4.TotalCount);

        tracker.ResetCounters();
        Assert.Equal(0, tracker.TotalCount);
    }

    [Fact]
    public void Update_ModesAndHoming_ReportExpectedModeAndPhase()
    {
        var tracker = new MechatronicsStateTracker();
        var (x, y) = CreateHomeState();

        // 復歸模式 + YL 亮燈
        x[11] = false; // COS1 = 復歸模式
        y[14] = true;  // YL
        var homing = tracker.Update(x, y);
        Assert.Equal("復歸模式 (COS1)", homing.ModeText);
        Assert.Equal("原點復歸中", homing.StepPhase);

        // 連續循環 (COS2_R)
        x[11] = true;
        x[13] = true;
        y[14] = false;
        var cont = tracker.Update(x, y);
        Assert.Equal("連續循環 (COS2_R)", cont.ModeText);

        // 指定功能 / 跳躍 (COS2_L) + STOP/ST_RST 按下
        x[13] = false;
        x[12] = true;
        x[10] = true; // STOP
        x[14] = true; // ST/RST
        var skip = tracker.Update(x, y);
        Assert.Equal("指定功能 / 跳躍 (COS2_L)", skip.ModeText);
        Assert.True(skip.Cos1WorkMode);
        Assert.True(skip.Cos2LeftOn);
        Assert.False(skip.Cos2RightOn);
        Assert.True(skip.StopButtonOn);
        Assert.True(skip.StartResetButtonOn);
        Assert.Equal(ActiveFlowMode.Skip, skip.FlowMode);
        Assert.Equal(5, skip.ActiveStepIndex);
    }

    [Fact]
    public void Update_FlowSteps_TrackExactStepIndices()
    {
        var tracker = new MechatronicsStateTracker();
        var (x, y) = CreateHomeState();

        // 復歸模式進行中 (YL=ON) -> step 2
        x[11] = false;
        y[14] = true;
        var h = tracker.Update(x, y);
        Assert.Equal(ActiveFlowMode.Homing, h.FlowMode);
        Assert.Equal(2, h.ActiveStepIndex);

        // 單一循環蓋印中 (Y0=ON) -> step 3
        x[11] = true;
        y[14] = false;
        y[13] = true;
        y[0] = true;
        var single = tracker.Update(x, y);
        Assert.Equal(ActiveFlowMode.Single, single.FlowMode);
        Assert.Equal(3, single.ActiveStepIndex);

        // 連續循環按下 STOP -> step 6
        y[0] = false;
        x[13] = true;
        x[10] = true;
        var contStop = tracker.Update(x, y);
        Assert.Equal(ActiveFlowMode.Continuous, contStop.FlowMode);
        Assert.Equal(6, contStop.ActiveStepIndex);
    }
}