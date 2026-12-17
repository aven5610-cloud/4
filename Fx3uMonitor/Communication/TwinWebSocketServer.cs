using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Fx3uMonitor.Communication;

/// <summary>
/// 內嵌 HTTP + WebSocket 伺服器（基於 <see cref="HttpListener"/> 與 <see cref="WebSocket"/>），
/// 負責提供 Web3D 靜態資源與雙向即時 PLC 數位孿生狀態通訊。
/// </summary>
public sealed class TwinWebSocketServer : IAsyncDisposable, IDisposable
{
    public const string DefaultPrefix = "http://localhost:18765/";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed class ClientConnection : IDisposable
    {
        public Guid Id { get; } = Guid.NewGuid();
        public WebSocket Socket { get; }
        public SemaphoreSlim SendLock { get; } = new(1, 1);

        public ClientConnection(WebSocket socket)
        {
            Socket = socket;
        }

        public void Dispose()
        {
            SendLock.Dispose();
            Socket.Dispose();
        }
    }

    private readonly ConcurrentDictionary<Guid, ClientConnection> _clients = new();
    private readonly object _lifecycleLock = new();
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private bool _disposed;

    public string Prefix { get; }
    public string StaticRoot { get; }

    public bool IsRunning => _listener is { IsListening: true };
    public int ClientCount => _clients.Count;

    /// <summary>
    /// 當前端發送 {"type":"forceY","index":int,"on":bool} 時觸發；
    /// 回傳 true 表示接受並執行，false 表示拒絕（例如急停互鎖中）。
    /// </summary>
    public Func<int, bool, Task<bool>>? OnForceYRequested { get; set; }

    /// <summary>
    /// 當前端發送 {"type":"visionResult","label":string,"confidence":double,"source":string} 時觸發。
    /// </summary>
    public Func<string, double, string?, Task>? OnVisionResultReceived { get; set; }

    /// <summary>
    /// 當前端發送 {"type":"chuteAction","action":string,"material":string} 時觸發。
    /// </summary>
    public Func<string, string?, Task>? OnChuteActionRequested { get; set; }

    public event Action<int>? ClientCountChanged;
    public event Action<string>? LogMessage;

    public TwinWebSocketServer(string prefix = DefaultPrefix, string? staticRoot = null)
    {
        if (string.IsNullOrWhiteSpace(prefix))
        {
            throw new ArgumentException("Prefix cannot be empty.", nameof(prefix));
        }

        Prefix = prefix.EndsWith('/') ? prefix : prefix + "/";
        StaticRoot = Path.GetFullPath(staticRoot ?? Path.Combine(AppContext.BaseDirectory, "Web3D"));
    }

    /// <summary>啟動 HTTP 與 WebSocket 監聽。</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_lifecycleLock)
        {
            if (IsRunning)
            {
                return;
            }

            var listener = new HttpListener();
            listener.Prefixes.Add(Prefix);
            listener.Start();

            var cts = new CancellationTokenSource();
            _listener = listener;
            _cts = cts;
            _acceptTask = Task.Run(() => AcceptLoopAsync(listener, cts.Token), cts.Token);

            LogMessage?.Invoke($"TwinWebSocketServer 已啟動於 {Prefix}（Web3D: {StaticRoot}）");
        }
    }

    /// <summary>停止伺服器並關閉所有 WebSocket 連線。</summary>
    public async Task StopAsync()
    {
        HttpListener? listener;
        CancellationTokenSource? cts;
        Task? acceptTask;

        lock (_lifecycleLock)
        {
            listener = _listener;
            cts = _cts;
            acceptTask = _acceptTask;
            _listener = null;
            _cts = null;
            _acceptTask = null;
        }

        if (cts is not null)
        {
            try
            {
                await cts.CancelAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore cancellation exceptions
            }
        }

        if (listener is not null)
        {
            try
            {
                listener.Stop();
                listener.Close();
            }
            catch
            {
                // Ignore listener shutdown errors
            }
        }

        foreach (var kvp in _clients.ToArray())
        {
            await RemoveAndCloseClientAsync(kvp.Value).ConfigureAwait(false);
        }

        if (acceptTask is not null)
        {
            try
            {
                await acceptTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown
            }
            catch
            {
                // Ignore accept loop shutdown errors
            }
        }

        cts?.Dispose();
        LogMessage?.Invoke("TwinWebSocketServer 已停止");
    }

    /// <summary>將目前 PLC 數位孿生狀態廣播至所有已連線的 WebSocket 用戶端。</summary>
    public async Task BroadcastStateAsync(TwinStateDto state, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (_clients.IsEmpty)
        {
            return;
        }

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(state, JsonOptions);
        var clients = _clients.Values.ToArray();
        if (clients.Length == 0)
        {
            return;
        }

        var tasks = new Task[clients.Length];
        for (int i = 0; i < clients.Length; i++)
        {
            tasks[i] = SendToClientAsync(clients[i], payload, ct);
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (HttpListenerException) when (ct.IsCancellationRequested || !listener.IsListening)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                LogMessage?.Invoke($"Accept error: {ex.Message}");
                continue;
            }

            _ = Task.Run(() => HandleContextAsync(context, ct), ct);
        }
    }

    private async Task HandleContextAsync(HttpListenerContext context, CancellationToken ct)
    {
        string path = context.Request.Url?.AbsolutePath ?? "/";

        if (string.Equals(path, "/ws", StringComparison.OrdinalIgnoreCase))
        {
            if (!context.Request.IsWebSocketRequest)
            {
                context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
                context.Response.Close();
                return;
            }

            await HandleWebSocketAsync(context, ct).ConfigureAwait(false);
            return;
        }

        await HandleStaticFileAsync(context, path, ct).ConfigureAwait(false);
    }

    private async Task HandleStaticFileAsync(HttpListenerContext context, string requestPath, CancellationToken ct)
    {
        try
        {
            if (!string.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(context.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
                context.Response.Close();
                return;
            }

            string relative = requestPath.TrimStart('/');
            if (string.IsNullOrEmpty(relative))
            {
                relative = "index.html";
            }

            relative = Uri.UnescapeDataString(relative).Replace('/', Path.DirectorySeparatorChar);
            string fullRoot = EnsureTrailingSeparator(StaticRoot);
            string fullPath = Path.GetFullPath(Path.Combine(fullRoot, relative));

            if (!fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                context.Response.Close();
                return;
            }

            if (!File.Exists(fullPath))
            {
                context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                context.Response.Close();
                return;
            }

            byte[] content = await File.ReadAllBytesAsync(fullPath, ct).ConfigureAwait(false);
            context.Response.StatusCode = (int)HttpStatusCode.OK;
            context.Response.ContentType = GetContentType(fullPath);
            context.Response.Headers["Cache-Control"] = "no-cache";
            context.Response.ContentLength64 = content.Length;

            if (string.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
            {
                await context.Response.OutputStream.WriteAsync(content, ct).ConfigureAwait(false);
            }

            context.Response.Close();
        }
        catch (OperationCanceledException)
        {
            // Ignore shutdown cancellation
        }
        catch (Exception ex)
        {
            LogMessage?.Invoke($"Static file error ({requestPath}): {ex.Message}");
            try
            {
                context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                context.Response.Close();
            }
            catch
            {
                // Ignore response close errors
            }
        }
    }

    private async Task HandleWebSocketAsync(HttpListenerContext context, CancellationToken ct)
    {
        ClientConnection? client = null;
        try
        {
            HttpListenerWebSocketContext wsContext = await context.AcceptWebSocketAsync(subProtocol: null)
                .ConfigureAwait(false);
            client = new ClientConnection(wsContext.WebSocket);
            _clients[client.Id] = client;
            NotifyClientCountChanged();
            LogMessage?.Invoke($"WebSocket 用戶端已連線（目前 {ClientCount} 個連線）");

            await ReceiveLoopAsync(client, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown
        }
        catch (WebSocketException ex)
        {
            LogMessage?.Invoke($"WebSocket 例外: {ex.Message}");
        }
        catch (Exception ex)
        {
            LogMessage?.Invoke($"WebSocket 處理錯誤: {ex.Message}");
        }
        finally
        {
            if (client is not null)
            {
                await RemoveAndCloseClientAsync(client).ConfigureAwait(false);
            }
        }
    }

    private async Task ReceiveLoopAsync(ClientConnection client, CancellationToken ct)
    {
        byte[] buffer = new byte[4096];
        using var ms = new MemoryStream();

        while (!ct.IsCancellationRequested && client.Socket.State == WebSocketState.Open)
        {
            ms.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await client.Socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    if (client.Socket.State == WebSocketState.CloseReceived)
                    {
                        await client.Socket.CloseOutputAsync(
                            WebSocketCloseStatus.NormalClosure,
                            "Closing",
                            CancellationToken.None).ConfigureAwait(false);
                    }
                    return;
                }

                ms.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text || ms.Length == 0)
            {
                continue;
            }

            string json = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            await ProcessClientMessageAsync(client, json, ct).ConfigureAwait(false);
        }
    }

    private async Task ProcessClientMessageAsync(ClientConnection client, string json, CancellationToken ct)
    {
        string? messageType;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("type", out JsonElement typeProp) ||
                typeProp.ValueKind != JsonValueKind.String)
            {
                return;
            }
            messageType = typeProp.GetString();
        }
        catch (JsonException)
        {
            return;
        }

        if (string.Equals(messageType, "visionResult", StringComparison.OrdinalIgnoreCase))
        {
            VisionResultRequestDto? visionReq = JsonSerializer.Deserialize<VisionResultRequestDto>(json, JsonOptions);
            if (visionReq is not null && OnVisionResultReceived is not null)
            {
                try
                {
                    await OnVisionResultReceived.Invoke(visionReq.Label, visionReq.Confidence, visionReq.Source).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LogMessage?.Invoke($"處理視覺辨識結果失敗：{ex.Message}");
                }
            }
            return;
        }

        if (string.Equals(messageType, "chuteAction", StringComparison.OrdinalIgnoreCase))
        {
            ChuteActionRequestDto? chuteReq = JsonSerializer.Deserialize<ChuteActionRequestDto>(json, JsonOptions);
            if (chuteReq is not null && OnChuteActionRequested is not null)
            {
                try
                {
                    await OnChuteActionRequested.Invoke(chuteReq.Action, chuteReq.Material).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LogMessage?.Invoke($"處理入料槽指令失敗：{ex.Message}");
                }
            }
            return;
        }

        if (!string.Equals(messageType, "forceY", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        ForceYRequestDto? req = JsonSerializer.Deserialize<ForceYRequestDto>(json, JsonOptions);
        if (req is null)
        {
            return;
        }

        bool accepted = false;
        string reason;

        if (req.Index < 0 || req.Index > 15)
        {
            reason = "Invalid Y index (must be 0..15).";
        }
        else if (OnForceYRequested is null)
        {
            reason = "No forceY handler registered.";
        }
        else
        {
            try
            {
                accepted = await OnForceYRequested.Invoke(req.Index, req.On).ConfigureAwait(false);
                reason = accepted ? "OK" : "Rejected by PLC or EMS interlock.";
            }
            catch (Exception ex)
            {
                accepted = false;
                reason = ex.Message;
            }
        }

        var resultDto = new ForceYResultDto("forceYResult", req.Index, req.On, accepted, reason);
        byte[] replyBytes = JsonSerializer.SerializeToUtf8Bytes(resultDto, JsonOptions);
        await SendToClientAsync(client, replyBytes, ct).ConfigureAwait(false);
    }

    private async Task SendToClientAsync(ClientConnection client, byte[] payload, CancellationToken ct)
    {
        if (client.Socket.State != WebSocketState.Open)
        {
            await RemoveAndCloseClientAsync(client).ConfigureAwait(false);
            return;
        }

        bool lockAcquired = false;
        try
        {
            await client.SendLock.WaitAsync(ct).ConfigureAwait(false);
            lockAcquired = true;

            if (client.Socket.State != WebSocketState.Open)
            {
                await RemoveAndCloseClientAsync(client).ConfigureAwait(false);
                return;
            }

            await client.Socket.SendAsync(
                new ArraySegment<byte>(payload),
                WebSocketMessageType.Text,
                endOfMessage: true,
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation
        }
        catch (Exception)
        {
            await RemoveAndCloseClientAsync(client).ConfigureAwait(false);
        }
        finally
        {
            if (lockAcquired)
            {
                try
                {
                    client.SendLock.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Client already disposed
                }
            }
        }
    }

    private async Task RemoveAndCloseClientAsync(ClientConnection client)
    {
        if (!_clients.TryRemove(client.Id, out _))
        {
            return;
        }

        NotifyClientCountChanged();
        try
        {
            if (client.Socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                await client.Socket.CloseAsync(
                    WebSocketCloseStatus.NormalClosure,
                    "Server closing",
                    closeCts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore close errors
        }
        finally
        {
            client.Dispose();
        }
    }

    private void NotifyClientCountChanged()
    {
        ClientCountChanged?.Invoke(_clients.Count);
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

    private static string GetContentType(string filePath) =>
        Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".html" or ".htm" => "text/html; charset=utf-8",
            ".js" or ".mjs" => "application/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".ico" => "image/x-icon",
            ".woff2" => "font/woff2",
            _ => "application/octet-stream"
        };

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopAsync().GetAwaiter().GetResult();
    }
}
