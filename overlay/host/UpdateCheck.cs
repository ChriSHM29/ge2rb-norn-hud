using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NornOverlayHost;

/// <summary>Asks GitHub for the newest published version of this edition. It never downloads it.</summary>
internal static class UpdateCheck
{
    public sealed record Release(string Version, string Page);

    private const string Repo = "ChriSHM29/ge2rb-norn-hud";

    public static async Task<Release?> FindAsync(Version current)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 4_000_000 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("NORN-HUD"); // GitHub refuses requests without one
        return Newest(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases?per_page=20"), current);
    }

    /// <summary>The newest release above <paramref name="current"/>, or null. The other editions share the page.</summary>
    public static Release? Newest(string json, Version current)
    {
        Release? newest = null;
        using var doc = JsonDocument.Parse(json);
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.GetProperty("draft").GetBoolean() || r.GetProperty("prerelease").GetBoolean()) continue;
            string tag = r.GetProperty("tag_name").GetString() ?? "";
            var m = Regex.Match(tag, @"^v(\d{1,4}\.\d{1,4}(?:\.\d{1,4})?)-lightweight-wpf$");
            if (!m.Success) continue;
            var version = Three(Version.Parse(m.Groups[1].Value));
            if (version <= Three(current)) continue;
            current = version;
            newest = new Release(m.Groups[1].Value, $"https://github.com/{Repo}/releases/tag/{tag}");
        }
        return newest;
    }

    // "2.6" has no third number and would count as older than "2.6.0"
    private static Version Three(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
}
