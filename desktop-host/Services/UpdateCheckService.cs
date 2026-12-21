using System.Net.Http;
using System.Text.Json;

namespace WinTweakStudio.Services;

public sealed record UpdateCheckResult(
    bool Ok,
    bool UpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string ReleaseNotes,
    string Message);

public static class UpdateCheckService
{
    public const string RepoOwner = "Seiiertags";
    public const string RepoName = "MyTweakerStudio";
    public const string ReleasesApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
    public const string ReleasesPageUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases";

    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(8)
    };

    static UpdateCheckService()
    {
        Client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"MyTweakerStudio/{PluginSystemService.CurrentAppVersion}");
        Client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        var current = PluginSystemService.CurrentAppVersion;
        try
        {
            using var resp = await Client.GetAsync(ReleasesApiUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(false, false, current, current, ReleasesPageUrl, "",
                    Loc.T($"GitHub returned {(int)resp.StatusCode}.", $"GitHub вернул код {(int)resp.StatusCode}."));
            }

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "") : "";
            var cleanTag = tag.Trim().TrimStart('v', 'V');
            var htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? (urlEl.GetString() ?? ReleasesPageUrl) : ReleasesPageUrl;
            var body = root.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? "") : "";

            if (string.IsNullOrWhiteSpace(cleanTag))
            {
                return new UpdateCheckResult(false, false, current, current, ReleasesPageUrl, "",
                    Loc.T("No release tag found on GitHub.", "На GitHub не найден тег релиза."));
            }

            int cmp = CompareVersion(cleanTag, current);
            bool newer = cmp > 0;
            var snippet = body.Replace("\r", "").Trim();
            if (snippet.Length > 180) snippet = snippet[..180].Trim() + "...";

            var msg = newer
                ? Loc.T($"Update available: v{cleanTag} (current: v{current})", $"Доступно обновление: v{cleanTag} (у вас v{current})")
                : Loc.T($"You are on the latest version (v{current}).", $"Установлена актуальная версия (v{current}).");

            return new UpdateCheckResult(true, newer, current, cleanTag, htmlUrl, snippet, msg);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, current, current, ReleasesPageUrl, "", ex.Message);
        }
    }

    public static int CompareVersion(string a, string b)
    {
        var pa = ParseParts(a);
        var pb = ParseParts(b);
        int len = Math.Max(pa.Length, pb.Length);
        for (int i = 0; i < len; i++)
        {
            int va = i < pa.Length ? pa[i] : 0;
            int vb = i < pb.Length ? pb[i] : 0;
            if (va != vb) return va.CompareTo(vb);
        }
        return 0;
    }

    private static int[] ParseParts(string v)
    {
        var clean = v.Trim().TrimStart('v', 'V');
        var dash = clean.IndexOf('-');
        if (dash >= 0) clean = clean[..dash];
        var raw = clean.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var parts = new int[raw.Length];
        for (int i = 0; i < raw.Length; i++)
            int.TryParse(raw[i], out parts[i]);
        return parts;
    }
}
