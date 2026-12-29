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
                        catch
                        {
                            // Ignore malformed frame
                        }
                    }
                }
            }
            catch
            {
                // Reconnect cleanly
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

    public async Task PostConfigAsync(object patch)
    {
        try
        {
            var json = JsonSerializer.Serialize(patch);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync($"{_httpBase}/api/config", content);
            if (resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync();
                var st = JsonSerializer.Deserialize<TelemetryState>(body, JsonOpts);
                if (st != null) PublishState(st);
            }
        }
        catch
        {
            // Ignore transient network errors
        }
    }

    public async Task SelectMissionAsync(string missionId)
    {
        try
        {
            var json = JsonSerializer.Serialize(new { missionId });
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync($"{_httpBase}/api/select-mission", content);
            if (resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync();
                var st = JsonSerializer.Deserialize<TelemetryState>(body, JsonOpts);
                if (st != null) PublishState(st);
            }
        }
        catch
        {
            // Ignore
        }
    }

    public async Task RescanAsync(bool ocrFallback = true)
    {
        try
        {
            var json = JsonSerializer.Serialize(new { ocrFallback });
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync($"{_httpBase}/api/rescan", content);
            if (resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync();
                var st = JsonSerializer.Deserialize<TelemetryState>(body, JsonOpts);
                if (st != null) PublishState(st);
            }
        }
        catch
        {
            // Ignore
        }
    }

    public async Task ResetDpsAsync()
    {
        try
        {
            using var resp = await _http.PostAsync($"{_httpBase}/api/dps/reset", null);
            if (resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync();
                var st = JsonSerializer.Deserialize<TelemetryState>(body, JsonOpts);
                if (st != null) PublishState(st);
            }
        }
        catch
        {
            // Ignore
        }
    }

    public async Task<List<MissionSearchHit>> SearchMissionsAsync(string query)
    {
        try
        {
            var q = Uri.EscapeDataString(query);
            var json = await _http.GetStringAsync($"{_httpBase}/api/search-missions?q={q}");
            var parsed = JsonSerializer.Deserialize<SearchResponse>(json, JsonOpts);
            return parsed?.Results ?? new List<MissionSearchHit>();
        }
        catch
        {
            return new List<MissionSearchHit>();
        }
    }

    public async Task<List<CraftHit>> SearchCraftableAsync(string query, string kind)
    {
        try
        {
            var json = await _http.GetStringAsync(
                $"{_httpBase}/api/planner/search?q={Uri.EscapeDataString(query)}&kind={Uri.EscapeDataString(kind)}");
            return JsonSerializer.Deserialize<CraftSearchResponse>(json, JsonOpts)?.Results ?? new List<CraftHit>();
        }
        catch
        {
            return new List<CraftHit>();
        }
    }

    public async Task<GearSkillResponse?> SearchGearSkillsAsync(IEnumerable<int> wanted, string query, string kind, string cls)
    {
        try
        {
            var json = await _http.GetStringAsync($"{_httpBase}/api/gear-skills?ids={string.Join(",", wanted)}"
                + $"&q={Uri.EscapeDataString(query)}&kind={Uri.EscapeDataString(kind)}&cls={Uri.EscapeDataString(cls)}");
            return JsonSerializer.Deserialize<GearSkillResponse>(json, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    public async Task<BuildResponse?> GetBuildAsync(string build, string blade, string gun, string element)
    {
        try
        {
            var json = await _slowHttp.GetStringAsync($"{_httpBase}/api/builds?build={build}&blade={Uri.EscapeDataString(blade)}"
                + $"&gun={Uri.EscapeDataString(gun)}&element={element}");
            return JsonSerializer.Deserialize<BuildResponse>(json, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    public async Task<HuntsResponse?> GetHuntsAsync(bool here, int? open, int limit)
    {
        try
        {
            var json = await _http.GetStringAsync($"{_httpBase}/api/hunts?here={(here ? 1 : 0)}&open={(open == null ? "last" : open)}&limit={limit}");
            return JsonSerializer.Deserialize<HuntsResponse>(json, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    public async Task DeleteHuntAsync(int id)
    {
        try
        {
            using var body = new StringContent(JsonSerializer.Serialize(new { id }), System.Text.Encoding.UTF8, "application/json");
            using var _ = await _http.PostAsync($"{_httpBase}/api/hunts/delete", body);
        }
        catch
        {
            // It stays in the list, so the player can try again
        }
    }

    public async Task<JsonDocument?> GetWindowGeometryAsync()
    {
        try
        {
            var json = await _http.GetStringAsync($"{_httpBase}/api/window-geometry");
            return JsonDocument.Parse(json);
        }
        catch
        {
            return null;
        }
    }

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
