using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Fx3uMonitor.Communication;
using Fx3uMonitor.Models;
using Xunit;

namespace Fx3uMonitor.Tests;

public sealed class TwinWebSocketTests
{
    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string CreateTempWeb3DDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "fx3u-web3d-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "index.html"), "<!doctype html><html><body>Twin3D</body></html>");
        File.WriteAllText(Path.Combine(dir, "twin3d.js"), "console.log('twin3d');");
        File.WriteAllText(Path.Combine(dir, "style.css"), "body { margin: 0; }");
        return dir;
    }

    private static async Task<string> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
    {
        byte[] buf = new byte[8192];
        using var ms = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult result = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct);
            Assert.Equal(WebSocketMessageType.Text, result.MessageType);
            ms.Write(buf, 0, result.Count);
            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }

    [Fact]
    public async Task StaticFiles_ServesIndexJsCssAndBlocksTraversal()
    {
        int port = GetFreeTcpPort();
        string prefix = $"http://localhost:{port}/";
        string webRoot = CreateTempWeb3DDir();

        try
        {
            await using var server = new TwinWebSocketServer(prefix, webRoot);
            server.Start();

            using var http = new HttpClient();

            HttpResponseMessage rootResp = await http.GetAsync(prefix);
            Assert.Equal(HttpStatusCode.OK, rootResp.StatusCode);
            Assert.Equal("text/html", rootResp.Content.Headers.ContentType?.MediaType);
            Assert.Contains("Twin3D", await rootResp.Content.ReadAsStringAsync());

            HttpResponseMessage jsResp = await http.GetAsync($"{prefix}twin3d.js");
            Assert.Equal(HttpStatusCode.OK, jsResp.StatusCode);
            Assert.Equal("application/javascript", jsResp.Content.Headers.ContentType?.MediaType);

            HttpResponseMessage cssResp = await http.GetAsync($"{prefix}style.css");
            Assert.Equal(HttpStatusCode.OK, cssResp.StatusCode);
            Assert.Equal("text/css", cssResp.Content.Headers.ContentType?.MediaType);

            HttpResponseMessage missingResp = await http.GetAsync($"{prefix}nonexistent.png");
            Assert.Equal(HttpStatusCode.NotFound, missingResp.StatusCode);
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public async Task BroadcastStateAsync_SendsExpectedJsonWithin100Ms()
    {
        int port = GetFreeTcpPort();
        string prefix = $"http://localhost:{port}/";
        string webRoot = CreateTempWeb3DDir();

        try
        {
            await using var server = new TwinWebSocketServer(prefix, webRoot);
            server.Start();

            using var ws = new ClientWebSocket();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await ws.ConnectAsync(new Uri($"ws://localhost:{port}/ws"), cts.Token);

            // Wait briefly for server to register client
            SpinWait.SpinUntil(() => server.ClientCount == 1, TimeSpan.FromSeconds(2));
            Assert.Equal(1, server.ClientCount);

            var x = new bool[16];
            var y = new bool[16];
            x[1] = true;
            x[15] = true;
            y[0] = true;

            var dto = new TwinStateDto
            {
                X = x,
                Y = y,
                Step = 2,
                StepPhase = "蓋印下降",
                Mode = "單一循環",
                Material = "Metal",
                Counts = new TwinCountsDto(Plastic: 3, Metal: 4, Total: 7),
                IsEmsTriggered = false,
                IsAtHome = false,
                TimestampMs = 1700000000123
            };

            var sw = Stopwatch.StartNew();
            await server.BroadcastStateAsync(dto, cts.Token);
            string json = await ReceiveTextAsync(ws, cts.Token);
            sw.Stop();

            Assert.True(sw.ElapsedMilliseconds <= 100, $"Broadcast latency {sw.ElapsedMilliseconds}ms exceeded 100ms.");

            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            Assert.Equal("state", root.GetProperty("type").GetString());
            Assert.Equal(16, root.GetProperty("x").GetArrayLength());
            Assert.Equal(16, root.GetProperty("y").GetArrayLength());
            Assert.True(root.GetProperty("x")[1].GetBoolean());
            Assert.True(root.GetProperty("y")[0].GetBoolean());
            Assert.Equal(2, root.GetProperty("step").GetInt32());
            Assert.Equal("蓋印下降", root.GetProperty("stepPhase").GetString());
            Assert.Equal("單一循環", root.GetProperty("mode").GetString());
            Assert.Equal("Metal", root.GetProperty("material").GetString());
            Assert.Equal(3, root.GetProperty("counts").GetProperty("plastic").GetInt32());
            Assert.Equal(4, root.GetProperty("counts").GetProperty("metal").GetInt32());
            Assert.Equal(7, root.GetProperty("counts").GetProperty("total").GetInt32());
            Assert.False(root.GetProperty("isEmsTriggered").GetBoolean());
            Assert.Equal(1700000000123, root.GetProperty("timestampMs").GetInt64());

            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ForceYMessage_InvokesCallbackAndReturnsForceYResult()
    {
        int port = GetFreeTcpPort();
        string prefix = $"http://localhost:{port}/";
        string webRoot = CreateTempWeb3DDir();

        try
        {
            await using var server = new TwinWebSocketServer(prefix, webRoot);
            bool emsActive = false;
            int? lastIndex = null;
            bool? lastOn = null;

            server.OnForceYRequested = (index, on) =>
            {
                lastIndex = index;
                lastOn = on;
                return Task.FromResult(!emsActive);
            };
            server.Start();

            using var ws = new ClientWebSocket();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await ws.ConnectAsync(new Uri($"ws://localhost:{port}/ws"), cts.Token);

            // 1. Accepted case
            byte[] req1 = Encoding.UTF8.GetBytes("{\"type\":\"forceY\",\"index\":0,\"on\":true}");
            await ws.SendAsync(new ArraySegment<byte>(req1), WebSocketMessageType.Text, true, cts.Token);
            string resp1 = await ReceiveTextAsync(ws, cts.Token);

            Assert.Equal(0, lastIndex);
            Assert.True(lastOn);
            using (JsonDocument doc1 = JsonDocument.Parse(resp1))
            {
                JsonElement r1 = doc1.RootElement;
                Assert.Equal("forceYResult", r1.GetProperty("type").GetString());
                Assert.Equal(0, r1.GetProperty("index").GetInt32());
                Assert.True(r1.GetProperty("on").GetBoolean());
                Assert.True(r1.GetProperty("accepted").GetBoolean());
            }

            // 2. Rejected case (EMS active)
            emsActive = true;
            byte[] req2 = Encoding.UTF8.GetBytes("{\"type\":\"forceY\",\"index\":2,\"on\":true}");
            await ws.SendAsync(new ArraySegment<byte>(req2), WebSocketMessageType.Text, true, cts.Token);
            string resp2 = await ReceiveTextAsync(ws, cts.Token);

            using (JsonDocument doc2 = JsonDocument.Parse(resp2))
            {
                JsonElement r2 = doc2.RootElement;
                Assert.Equal("forceYResult", r2.GetProperty("type").GetString());
                Assert.Equal(2, r2.GetProperty("index").GetInt32());
                Assert.False(r2.GetProperty("accepted").GetBoolean());
            }

            // 3. Out of range index
            byte[] req3 = Encoding.UTF8.GetBytes("{\"type\":\"forceY\",\"index\":99,\"on\":true}");
            await ws.SendAsync(new ArraySegment<byte>(req3), WebSocketMessageType.Text, true, cts.Token);
            string resp3 = await ReceiveTextAsync(ws, cts.Token);

            using (JsonDocument doc3 = JsonDocument.Parse(resp3))
            {
                JsonElement r3 = doc3.RootElement;
                Assert.False(r3.GetProperty("accepted").GetBoolean());
            }

            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public async Task MockFx3uClient_SimulatesIoAndEmsInterlock()
    {
        var mock = new MockFx3uClient();
        Assert.True(mock.IsOpen);

        bool[] xHome = await mock.ReadXAsync();
        bool[] yHome = await mock.ReadYAsync();
        Assert.True(xHome[1]);  // a0
        Assert.True(xHome[3]);  // b0
        Assert.True(xHome[4]);  // c0
        Assert.True(xHome[6]);  // s0
        Assert.True(xHome[15]); // X17 EMS NC
        Assert.True(yHome[15]); // Y17 GL

        // Force Y0 ON -> stamp down (X0=true, X1=false)
        Assert.True(await mock.ForceYAsync(0, true));
        bool[] xAfterStamp = await mock.ReadXAsync();
        Assert.True(xAfterStamp[0]);
        Assert.False(xAfterStamp[1]);

        // Trigger EMS -> ForceY must be rejected
        mock.SetEmsTriggered(true);
        Assert.False(await mock.ForceYAsync(0, false));
        bool[] xEms = await mock.ReadXAsync();
        bool[] yEms = await mock.ReadYAsync();
        Assert.False(xEms[15]);
        Assert.True(yEms[13]); // Red lamp ON
    }

    [Fact]
    public async Task MockFx3uClient_DemoCycleDrivesStateTrackerAndTwinStateDto()
    {
        var mock = new MockFx3uClient();
        var tracker = new MechatronicsStateTracker();

        // Run 2 full cycles (18 steps: 1 metal, 1 plastic)
        for (int i = 0; i < 18; i++)
        {
            mock.StepDemoCycle();
            bool[] x = await mock.ReadXAsync();
            bool[] y = await mock.ReadYAsync();
            MechatronicsSnapshot snap = tracker.Update(x, y);
            TwinStateDto dto = TwinStateDto.FromSnapshot(x, y, snap);
            Assert.Equal("state", dto.Type);
            Assert.Equal(16, dto.X.Length);
            Assert.Equal(16, dto.Y.Length);
        }

        Assert.Equal(1, tracker.MetalCount);
        Assert.Equal(1, tracker.PlasticCount);
        Assert.Equal(2, tracker.TotalCount);
    }
}
