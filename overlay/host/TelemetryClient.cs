using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace NornOverlayHost;

public sealed class TelemetryClient : IDisposable
{
    public static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _httpBase;
    private readonly Uri _wsUri;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly HttpClient _slowHttp = new() { Timeout = TimeSpan.FromSeconds(30) }; // the first look at a build takes a moment
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public TelemetryState? Latest { get; private set; }
    public bool Connected { get; private set; }

    public event Action<TelemetryState>? StateUpdated;
    public event Action? SendFailed;

    public TelemetryClient(int port)
    {
        _httpBase = $"http://127.0.0.1:{port}";
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/telemetry");
    }


    public async Task<bool> IsBridgeAliveAsync()
    {
        try
        {
            using var resp = await _http.GetAsync($"{_httpBase}/api/state");
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Null when nothing answers, "" for a bridge from before it could identify itself.</summary>
    public async Task<string?> GetBridgeBuildAsync()
    {
        try
        {
            using var resp = await _http.GetAsync($"{_httpBase}/api/bridge");
            if (!resp.IsSuccessStatusCode) return await IsBridgeAliveAsync() ? "" : null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("build").GetString();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Clears what would be out of date, so a frozen boss HP bar is not mistaken for a live one.</summary>
    public void PublishOffline(string reason)
    {
        var state = Latest ?? new TelemetryState();
        state.GameRunning = false;
        state.DetectionSource = "standby";
        state.Field = new FieldState();
        state.StatusText = reason;
        PublishState(state);
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(() => RunWebSocketLoopAsync(ct), ct);
        _ = Task.Run(() => RunFallbackPollLoopAsync(ct), ct);
    }

    private async Task RunWebSocketLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[65536];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(_wsUri, ct);
                Connected = true;

                using var ms = new MemoryStream();
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    ms.SetLength(0);
                    WebSocketReceiveResult res;
                    do
                    {
                        res = await ws.ReceiveAsync(buffer, ct);
                        if (res.MessageType == WebSocketMessageType.Close)
                        {
                            goto closed;
                        }
                        ms.Write(buffer, 0, res.Count);
                    } while (!res.EndOfMessage);

                    if (res.MessageType == WebSocketMessageType.Text && ms.Length > 0)
                    {
                        try
                        {
                            var env = JsonSerializer.Deserialize<WsEnvelope>(ms.GetBuffer().AsSpan(0, (int)ms.Length), JsonOpts);
                            if (env?.Type == "state" && env.Data != null)
                            {
                                PublishState(env.Data);
                            }
                        }
                        catch (JsonException ex)
                        {
                            HostLog.Write($"Could not understand a message from the bridge: {ex.Message}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // Only when it was working: while the bridge starts, failing is normal
                if (Connected && !ct.IsCancellationRequested) HostLog.Write($"Lost the live link with the bridge, connecting again: {ex.Message}");
            }
        closed:
            Connected = false;
            try
            {
                await Task.Delay(1200, ct);
            }
            catch
            {
                break;
            }
        }
    }

    private async Task RunFallbackPollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (!Connected || Latest == null)
            {
                await FetchStateOnceAsync();
            }
            try
            {
                await Task.Delay(2500, ct);
            }
            catch
            {
                break;
            }
        }
    }

    public async Task FetchStateOnceAsync()
    {
        try
        {
            var json = await _http.GetStringAsync($"{_httpBase}/api/state");
            var st = JsonSerializer.Deserialize<TelemetryState>(json, JsonOpts);
            if (st != null)
            {
                PublishState(st);
            }
        }
        catch
        {
            // Bridge offline
        }
    }

    private void PublishState(TelemetryState state)
    {
        Latest = state;
        var app = Application.Current;
        if (app == null) return;
        app.Dispatcher.BeginInvoke(() => StateUpdated?.Invoke(state));
    }

    /// <summary>
    /// Asks the bridge to change something. When it does not arrive the player is told, because the click did nothing.
    /// It is tried twice: the bridge may be busy or starting again.
    /// </summary>
    private async Task SendAsync(string path, object? body, bool answersState = true, HttpClient? http = null)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var content = new StringContent(JsonSerializer.Serialize(body ?? new { }), Encoding.UTF8, "application/json");
                using var resp = await (http ?? _http).PostAsync($"{_httpBase}{path}", content);
                resp.EnsureSuccessStatusCode();
                if (!answersState) return;
                var st = JsonSerializer.Deserialize<TelemetryState>(await resp.Content.ReadAsStringAsync(), JsonOpts);
                if (st != null) PublishState(st);
                return;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or ObjectDisposedException)
            {
                if (_disposed) return;
                if (attempt == 1 && ex is HttpRequestException)
                {
                    await Task.Delay(400);
                    continue;
                }
                HostLog.Write($"Could not send {path}: {ex.Message}");
                Application.Current?.Dispatcher.BeginInvoke(() => SendFailed?.Invoke());
                return;
            }
        }
    }

    /// <summary>Null when it could not be read; the view keeps what it was showing.</summary>
    private async Task<T?> ReadAsync<T>(string path, HttpClient? http = null) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(await (http ?? _http).GetStringAsync($"{_httpBase}{path}"), JsonOpts);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or ObjectDisposedException)
        {
            if (!_disposed) HostLog.Write($"Could not read {path.Split('?')[0]}: {ex.Message}");
            return null;
        }
    }

    public Task PostConfigAsync(object patch) => SendAsync("/api/config", patch);

    public Task SelectMissionAsync(string missionId) => SendAsync("/api/select-mission", new { missionId });

    public Task RescanAsync(bool ocrFallback = true) => SendAsync("/api/rescan", new { ocrFallback }, http: _slowHttp); // reading the screen takes a while

    public Task ResetDpsAsync() => SendAsync("/api/dps/reset", null);

    public Task DeleteHuntAsync(int id) => SendAsync("/api/hunts/delete", new { id }, answersState: false);

    public Task<FindResponse?> FindAsync(string query) => ReadAsync<FindResponse>($"/api/find?q={Uri.EscapeDataString(query)}");

    public async Task<List<CraftHit>> SearchCraftableAsync(string query, string kind) =>
        (await ReadAsync<CraftSearchResponse>($"/api/planner/search?q={Uri.EscapeDataString(query)}&kind={Uri.EscapeDataString(kind)}"))?.Results ?? new List<CraftHit>();

    public Task<GearSkillResponse?> SearchGearSkillsAsync(IEnumerable<int> wanted, string query, string kind, string cls) =>
        ReadAsync<GearSkillResponse>($"/api/gear-skills?ids={string.Join(",", wanted)}&q={Uri.EscapeDataString(query)}&kind={Uri.EscapeDataString(kind)}&cls={Uri.EscapeDataString(cls)}");

    public Task<BuildResponse?> GetBuildAsync(string build, string blade, string gun, string element) =>
        ReadAsync<BuildResponse>($"/api/builds?build={build}&blade={Uri.EscapeDataString(blade)}&gun={Uri.EscapeDataString(gun)}&element={element}", _slowHttp);

    public Task<HuntsResponse?> GetHuntsAsync(bool here, int? open, int limit) =>
        ReadAsync<HuntsResponse>($"/api/hunts?here={(here ? 1 : 0)}&open={(open == null ? "last" : open)}&limit={limit}");

    public Task<JsonDocument?> GetWindowGeometryAsync() => ReadAsync<JsonDocument>("/api/window-geometry");

    public void DetachDpsSync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(700));
            _http.PostAsync($"{_httpBase}/api/dps/detach", null, cts.Token).GetAwaiter().GetResult();
        }
        catch
        {
            // Ignore
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _cts?.Cancel(); } catch { }
        _cts?.Dispose();
        _http.Dispose();
    }
}
