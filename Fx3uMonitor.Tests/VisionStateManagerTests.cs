using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using Fx3uMonitor.Communication;
using Fx3uMonitor.Models;
using Xunit;

namespace Fx3uMonitor.Tests;

public sealed class VisionStateManagerTests
{
    [Theory]
    [InlineData("Yellow", false, true)]
    [InlineData("yellow", false, true)]
    [InlineData("Silver", true, false)]
    [InlineData("SILVER", true, false)]
    [InlineData("NULL", false, false)]
    [InlineData("", false, false)]
    [InlineData(null, false, false)]
    public void UpdateVision_MapsClassToExpectedLampTarget(
        string? label,
        bool expectedRed,
        bool expectedYellow)
    {
        var manager = new VisionStateManager();

        VisionUpdateResult result = manager.UpdateVision(label, 0.92, "camera", autoAddToChute: false);

        Assert.Equal(expectedRed, result.LampTarget.RedLampOn);
        Assert.Equal(expectedYellow, result.LampTarget.YellowLampOn);
    }

    [Fact]
    public void UpdateVision_AutoAddToChute_AddsOnlyOnClassTransition()
    {
        var manager = new VisionStateManager();

        VisionUpdateResult r1 = manager.UpdateVision("Yellow", 0.95, "camera", autoAddToChute: true);
        Assert.True(r1.ClassChanged);
        Assert.Equal("Yellow", r1.AddedChuteWorkpiece);
        Assert.Single(manager.GetChuteWorkpieces());

        // Same class repeated does not duplicate
        VisionUpdateResult r2 = manager.UpdateVision("Yellow", 0.96, "camera", autoAddToChute: true);
        Assert.False(r2.ClassChanged);
        Assert.Null(r2.AddedChuteWorkpiece);
        Assert.Single(manager.GetChuteWorkpieces());

        // Transition to NULL adds nothing
        VisionUpdateResult r3 = manager.UpdateVision("NULL", 0.88, "camera", autoAddToChute: true);
        Assert.True(r3.ClassChanged);
        Assert.Null(r3.AddedChuteWorkpiece);
        Assert.Single(manager.GetChuteWorkpieces());

        // Transition to Silver adds Silver
        VisionUpdateResult r4 = manager.UpdateVision("Silver", 0.91, "camera", autoAddToChute: true);
        Assert.True(r4.ClassChanged);
        Assert.Equal("Silver", r4.AddedChuteWorkpiece);
        Assert.Equal(new[] { "Yellow", "Silver" }, manager.GetChuteWorkpieces());
    }

    [Fact]
    public void ChuteOperations_AddConsumeClearAndFeedSensorRisingEdgeWorkCorrectly()
    {
        var manager = new VisionStateManager(maxChuteCapacity: 2);

        Assert.True(manager.AddWorkpieceToChute("Yellow"));
        Assert.True(manager.AddWorkpieceToChute("Silver"));
        Assert.False(manager.AddWorkpieceToChute("Yellow")); // At max capacity
        Assert.False(manager.AddWorkpieceToChute("NULL"));   // Invalid workpiece

        // Feed sensor OFF -> ON consumes front workpiece
        Assert.Null(manager.OnFeedSensorUpdated(false));
        Assert.Equal("Yellow", manager.OnFeedSensorUpdated(true));
        Assert.Equal(new[] { "Silver" }, manager.GetChuteWorkpieces());

        // Holding feed sensor ON does not consume again
        Assert.Null(manager.OnFeedSensorUpdated(true));
        Assert.Single(manager.GetChuteWorkpieces());

        manager.ClearChute();
        Assert.Empty(manager.GetChuteWorkpieces());
    }

    [Fact]
    public async Task TwinWebSocketServer_DispatchesVisionResultAndChuteAction()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        string prefix = $"http://localhost:{port}/";
        string webRoot = Path.Combine(Path.GetTempPath(), "fx3u-vision-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(webRoot);
        File.WriteAllText(Path.Combine(webRoot, "index.html"), "<html></html>");

        try
        {
            await using var server = new TwinWebSocketServer(prefix, webRoot);
            var visionTcs = new TaskCompletionSource<(string Label, double Conf, string? Source)>();
            var chuteTcs = new TaskCompletionSource<(string Action, string? Material)>();

            server.OnVisionResultReceived = (label, conf, source) =>
            {
                visionTcs.TrySetResult((label, conf, source));
                return Task.CompletedTask;
            };
            server.OnChuteActionRequested = (action, material) =>
            {
                chuteTcs.TrySetResult((action, material));
                return Task.CompletedTask;
            };
            server.Start();

            using var ws = new ClientWebSocket();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await ws.ConnectAsync(new Uri($"ws://localhost:{port}/ws"), cts.Token);

            byte[] visionPayload = Encoding.UTF8.GetBytes("{\"type\":\"visionResult\",\"label\":\"Yellow\",\"confidence\":0.93,\"source\":\"camera\"}");
            await ws.SendAsync(visionPayload, WebSocketMessageType.Text, true, cts.Token);

            byte[] chutePayload = Encoding.UTF8.GetBytes("{\"type\":\"chuteAction\",\"action\":\"add\",\"material\":\"Silver\"}");
            await ws.SendAsync(chutePayload, WebSocketMessageType.Text, true, cts.Token);

            var visionRes = await visionTcs.Task.WaitAsync(cts.Token);
            var chuteRes = await chuteTcs.Task.WaitAsync(cts.Token);

            Assert.Equal("Yellow", visionRes.Label);
            Assert.Equal(0.93, visionRes.Conf, 2);
            Assert.Equal("camera", visionRes.Source);

            Assert.Equal("add", chuteRes.Action);
            Assert.Equal("Silver", chuteRes.Material);
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }
}
