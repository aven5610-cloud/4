using Fx3uMonitor.Models;
using Xunit;

namespace Fx3uMonitor.Tests;

public sealed class SfcRunnerTests
{
    private static (bool[] x, bool[] y) CreateHome()
    {
        bool[] x = new bool[16];
        bool[] y = new bool[16];
        x[1] = true;  // a0
        x[3] = true;  // b0
        x[4] = true;  // c0
        x[6] = true;  // s0
        x[11] = true; // COS1 工作模式
        x[15] = true; // EMS NC 正常
        return (x, y);
    }

    [Fact]
    public void SingleCycle_Plastic_RunsFullFlowToStep1()
    {
        DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var runner = new SfcRunner(() => now);
        var (x, y) = CreateHome();

        runner.Start();
        Assert.Equal(SfcStep.Step1_Idle, runner.CurrentStep);

        // 1 -> 2 (p0=ON, X7=OFF 塑膠, ST/RST)
        x[8] = true;
        x[14] = true;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step2_SortAndDelay, runner.CurrentStep);
        Assert.True(y[13]); // RL 亮

        // T0 1.5s 延遲 -> 3
        x[14] = false;
        now = now.AddSeconds(2);
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step3_Index90, runner.CurrentStep);
        Assert.True(y[6]); // R1

        // s0 離開再定位 -> 4
        x[8] = false;
        x[6] = false;
        y = runner.Update(x, y)!;
        x[6] = true;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step4_StampDown, runner.CurrentStep);
        Assert.True(y[0]); // 蓋印缸下降 A

        // a1 -> 5
        x[1] = false;
        x[0] = true;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step5_StampUp, runner.CurrentStep);
        Assert.False(y[0]);

        // a0 -> 6 (塑膠轉 180° = 2 pulses of s0)
        x[0] = false;
        x[1] = true;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step6_PlasticIndex180, runner.CurrentStep);
        Assert.True(y[6]);

        // pulse 1
        x[6] = false;
        y = runner.Update(x, y)!;
        x[6] = true;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step6_PlasticIndex180, runner.CurrentStep);

        // pulse 2 -> 7
        x[6] = false;
        y = runner.Update(x, y)!;
        x[6] = true;
        x[9] = true; // p1
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step7_DischargeWait, runner.CurrentStep);
        Assert.True(y[14]); // YL 亮

        // 取出 (/p1) -> 8 -> 1 (單一循環)
        x[9] = false;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step8_ModeCheck, runner.CurrentStep);

        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step1_Idle, runner.CurrentStep);
        Assert.True(y[15]); // GL 亮
    }

    [Fact]
    public void SkipMode_Metal_SkipsStampAndRunsDrillFlow()
    {
        DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var runner = new SfcRunner(() => now);
        var (x, y) = CreateHome();
        x[12] = true; // COS2_L 指定(跳躍)
        x[7] = true;  // s1=ON (鋁料)
        x[8] = true;  // p0=ON

        runner.Start();
        runner.TriggerSoftwareStart();
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step2_SortAndDelay, runner.CurrentStep);

        // T0 -> 3'
        now = now.AddSeconds(2);
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step3p_SkipMetalIndex180, runner.CurrentStep);

        // 2 pulses of s0 -> 4'
        x[8] = false;
        x[6] = false; runner.Update(x, y); x[6] = true; runner.Update(x, y);
        x[6] = false; runner.Update(x, y); x[6] = true; y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step4p_ClampExtend, runner.CurrentStep);
        Assert.True(y[5]); // C+

        // c1 -> 5'
        x[4] = false; x[5] = true;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step5p_DrillDown, runner.CurrentStep);
        Assert.True(y[7]); // R2
        Assert.True(y[2]); // B+

        // b1 -> 6'
        x[3] = false; x[2] = true;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step6p_DrillUp, runner.CurrentStep);
        Assert.True(y[3]); // B-

        // b0 -> 7'
        x[2] = false; x[3] = true;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step7p_ClampRetract, runner.CurrentStep);
        Assert.False(y[7]);
        Assert.True(y[4]); // C-

        // c0 -> 8'
        x[5] = false; x[4] = true;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step8p_Index90ToDischarge, runner.CurrentStep);

        // s0 & p1 -> 7
        x[6] = false; runner.Update(x, y);
        x[6] = true; x[9] = true;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step7_DischargeWait, runner.CurrentStep);
    }

    [Fact]
    public void EmergencyStopAndHoming_PreservesClampAndCompletesReset()
    {
        DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var runner = new SfcRunner(() => now);
        var (x, y) = CreateHome();
        y[5] = true; // 模擬夾料缸目前夾緊

        runner.Start();
        x[15] = false; // EMS 按下
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step22_EmergencyStop, runner.CurrentStep);
        Assert.True(y[5]);  // 夾料不可掉落
        Assert.False(y[6]); // 馬達停止
        Assert.False(y[15]); // 燈號全滅

        // 解除 EMS + COS1 左切 + ST/RST -> 23
        x[15] = true;
        x[11] = false;
        x[3] = false; // 鑽孔尚未在上位
        x[4] = false; // 夾料尚未在後位
        runner.TriggerSoftwareStart();
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step23_HomeDrillUp, runner.CurrentStep);
        Assert.True(y[3]); // B-

        // b0 -> 24
        x[3] = true;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step24_HomeClampBack, runner.CurrentStep);
        Assert.True(y[4]); // C-

        // c0 -> 25
        x[4] = true;
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step25_HomeTurntable, runner.CurrentStep);
        Assert.True(y[6]); // R1

        // T1 (3s) + s0 -> 26 -> 1
        now = now.AddSeconds(3.5);
        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step26_HomeComplete, runner.CurrentStep);

        y = runner.Update(x, y)!;
        Assert.Equal(SfcStep.Step1_Idle, runner.CurrentStep);
        Assert.True(y[15]); // GL 亮
    }
}