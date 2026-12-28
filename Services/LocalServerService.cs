using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using OWHudVisualizer.Models;

namespace OWHudVisualizer.Services;

/// <summary>
/// Hosts the local Control Panel, OBS Browser Source / Overlay page, cover art endpoint,
/// REST config/requester API, and 60 FPS WebSocket telemetry stream.
/// </summary>
public class LocalServerService : IDisposable
{
    private sealed class WsClient
    {
        public WebSocket Socket { get; }
        public SemaphoreSlim SendLock { get; } = new(1, 1);
        public WsClient(WebSocket socket) => Socket = socket;
    }

    private readonly string _wwwRoot;
    private readonly MediaSessionService _media;
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<Guid, WsClient> _wsClients = new();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public int Port { get; private set; } = 47920;
    public int ClientCount => _wsClients.Count;
    public string BaseUrl => $"http://127.0.0.1:{Port}";
    public string OverlayUrl => $"{BaseUrl}/overlay";
    public string ObsOverlayUrl => $"{BaseUrl}/overlay?obs=1";

    public Func<HudConfig>? GetConfig { get; set; }
    public Func<string>? BuildInitialStateJson { get; set; }
    public Action<HudConfig>? UpdateConfig { get; set; }
    public Action<string, string?>? SetRequester { get; set; }
    public Action<string>? TriggerAction { get; set; }

    public LocalServerService(string wwwRoot, MediaSessionService media)
    {
        _wwwRoot = wwwRoot;
        _media = media;
    }

    public void Start()
    {
        for (int p = 47920; p < 47940; p++)
        {
            try
            {
                _listener.Prefixes.Clear();
                _listener.Prefixes.Add($"http://127.0.0.1:{p}/");
                _listener.Start();
                Port = p;
                break;
            }
            catch { }
        }

        Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    public void BroadcastFrame(string jsonPayload)
    {
        if (_wsClients.IsEmpty) return;
        var bytes = Encoding.UTF8.GetBytes(jsonPayload);
        var seg = new ArraySegment<byte>(bytes);

        foreach (var kvp in _wsClients)
        {
            var client = kvp.Value;
            if (client.Socket.State != WebSocketState.Open)
            {
                _wsClients.TryRemove(kvp.Key, out _);
                continue;
            }

            // Skip frame if previous send on this socket is still in-flight (prevents concurrent SendAsync crash!)
            if (!client.SendLock.Wait(0)) continue;

            _ = SendSafeAsync(kvp.Key, client, seg);
        }
    }

    private async Task SendSafeAsync(Guid id, WsClient client, ArraySegment<byte> seg)
    {
        try
        {
            await client.Socket.SendAsync(seg, WebSocketMessageType.Text, true, _cts.Token);
        }
        catch
        {
            _wsClients.TryRemove(id, out _);
            try { client.Socket.Dispose(); } catch { }
        }
        finally
        {
            try { client.SendLock.Release(); } catch { }
        }
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                _ = Task.Run(() => HandleRequestAsync(ctx, ct), ct);
            }
            catch when (ct.IsCancellationRequested) { break; }
            catch { }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        res.Headers.Add("Access-Control-Allow-Origin", "*");
        res.Headers.Add("Access-Control-Allow-Headers", "Content-Type");
        res.Headers.Add("Access-Control-Allow-Methods", "GET, POST, OPTIONS");

        if (req.HttpMethod == "OPTIONS")
        {
            res.StatusCode = 204;
            res.Close();
            return;
        }

        var path = req.Url?.AbsolutePath ?? "/";

        try
        {
            if (path == "/ws" && req.IsWebSocketRequest)
            {
                await HandleWebSocketAsync(ctx, ct);
                return;
            }

            if (path == "/api/cover")
            {
                var cover = _media.GetCover();
                if (cover == null)
                {
                    res.StatusCode = 404;
                    res.Close();
                    return;
                }
                res.ContentType = cover.Value.Mime;
                res.Headers.Add("Cache-Control", "no-cache");
                res.ContentLength64 = cover.Value.Bytes.Length;
                await res.OutputStream.WriteAsync(cover.Value.Bytes, ct);
                res.Close();
                return;
            }

            if (path == "/api/lyrics")
            {
                res.Headers.Add("Cache-Control", "no-cache");
                await WriteJsonAsync(res, _media.GetLyrics(), ct);
                return;
            }

            if (path == "/api/config")
            {
                if (req.HttpMethod == "POST")
                {
                    using var sr = new StreamReader(req.InputStream, Encoding.UTF8);
                    var body = await sr.ReadToEndAsync(ct);
                    var incoming = JsonSerializer.Deserialize<HudConfig>(body, JsonOpts);
                    if (incoming != null)
                        UpdateConfig?.Invoke(incoming);
                }

                var current = GetConfig?.Invoke() ?? new HudConfig();
                await WriteJsonAsync(res, new
                {
                    config = current,
                    obsUrl = ObsOverlayUrl,
                    port = Port
                }, ct);
                return;
            }

            if (path == "/api/requester" && req.HttpMethod == "POST")
            {
                using var sr = new StreamReader(req.InputStream, Encoding.UTF8);
                var body = await sr.ReadToEndAsync(ct);
                using var doc = JsonDocument.Parse(body);
                var name = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var label = doc.RootElement.TryGetProperty("label", out var l) ? l.GetString() : null;
                SetRequester?.Invoke(name, label);
                await WriteJsonAsync(res, new { ok = true }, ct);
                return;
            }

            if (path.StartsWith("/api/action/", StringComparison.OrdinalIgnoreCase) && req.HttpMethod == "POST")
            {
                var action = path["/api/action/".Length..];
                if (action is "playpause" or "next" or "prev")
                    await _media.SendMediaCommandAsync(action);
                else
                    TriggerAction?.Invoke(action);

                await WriteJsonAsync(res, new { ok = true }, ct);
                return;
            }

            // Static files from www/
            string relPath = path switch
            {
                "/" => "index.html",
                "/overlay" => "overlay.html",
                _ => path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)
            };

            var fullPath = Path.GetFullPath(Path.Combine(_wwwRoot, relPath));
            if (!fullPath.StartsWith(Path.GetFullPath(_wwwRoot), StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
            {
                res.StatusCode = 404;
                res.Close();
                return;
            }

            res.ContentType = GetMimeType(fullPath);
            res.Headers.Add("Cache-Control", "no-cache");
            var bytes = await File.ReadAllBytesAsync(fullPath, ct);
            res.ContentLength64 = bytes.Length;
            await res.OutputStream.WriteAsync(bytes, ct);
            res.Close();
        }
        catch
        {
            try { res.Abort(); } catch { }
        }
    }

    private async Task HandleWebSocketAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        var wsCtx = await ctx.AcceptWebSocketAsync(null);
        var ws = wsCtx.WebSocket;
        var id = Guid.NewGuid();
        var client = new WsClient(ws);
        _wsClients[id] = client;

        // Immediately push a full state snapshot so the new client gets config + media right away
        var initJson = BuildInitialStateJson?.Invoke();
        if (!string.IsNullOrEmpty(initJson))
        {
            var initBytes = Encoding.UTF8.GetBytes(initJson);
            if (client.SendLock.Wait(0))
                _ = SendSafeAsync(id, client, new ArraySegment<byte>(initBytes));
        }

        var buf = new byte[512];
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var result = await ws.ReceiveAsync(buf, ct);
                if (result.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch { }
        finally
        {
            _wsClients.TryRemove(id, out _);
            try { ws.Dispose(); } catch { }
        }
    }

    private static async Task WriteJsonAsync(HttpListenerResponse res, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload, JsonOpts);
        var bytes = Encoding.UTF8.GetBytes(json);
        res.ContentType = "application/json; charset=utf-8";
        res.ContentLength64 = bytes.Length;
        await res.OutputStream.WriteAsync(bytes, ct);
        res.Close();
    }

    private static string GetMimeType(string filePath) => Path.GetExtension(filePath).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".js" => "application/javascript; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        _ => "application/octet-stream"
    };

    public void Dispose()
    {
        _cts.Cancel();
        foreach (var client in _wsClients.Values)
            try { client.Socket.Dispose(); } catch { }
        _wsClients.Clear();
        try { _listener.Stop(); _listener.Close(); } catch { }
    }
}
