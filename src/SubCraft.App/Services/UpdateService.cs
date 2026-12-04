using System.Text.Json;

namespace SubCraft.Services;

public sealed record UpdateCheckResult(
    bool Succeeded,
    string? LatestVersion,
    string? DownloadUrl,
    string? Notes,
    bool HasUpdate);

public interface IUpdateService
{
    Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default);
}

/// <summary>版本检测：从版本档的 updateManifest（GitHub Release latest）解析 tag_name / html_url / body / assets。</summary>
public sealed class UpdateService : IUpdateService
{
    private readonly IEditionService _edition;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public UpdateService(IEditionService edition) => _edition = edition;

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var info = _edition.Current;
        if (string.IsNullOrWhiteSpace(info.UpdateManifest))
        {
            return Failed();
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, info.UpdateManifest);
            request.Headers.UserAgent.ParseAdd("SubCraft");
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Failed();
            }

            var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            // 用 JsonDocument 按名取值，避免反射序列化在裁剪后失效。
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (!root.TryGetProperty("tag_name", out var tagElement)
                || string.IsNullOrWhiteSpace(tagElement.GetString()))
            {
                return Failed();
            }

            var tag = tagElement.GetString()!;
            var htmlUrl = root.TryGetProperty("html_url", out var htmlElement) ? htmlElement.GetString() : null;
            var body = root.TryGetProperty("body", out var bodyElement) ? bodyElement.GetString() : null;

            // 下载地址优先取第一个发布附件，没有附件时回退到 Release 页面。
            string? downloadUrl = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    if (asset.TryGetProperty("browser_download_url", out var urlElement)
                        && urlElement.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(urlElement.GetString()))
                    {
                        downloadUrl = urlElement.GetString();
                        break;
                    }
                }
            }

            var hasUpdate = CompareVersions(tag, info.Version) > 0;
            return new UpdateCheckResult(true, tag, downloadUrl ?? htmlUrl, body, hasUpdate);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return Failed();
        }
    }

    private static UpdateCheckResult Failed() => new(false, null, null, null, false);

    private static int CompareVersions(string latest, string current)
    {
        if (!Version.TryParse(Normalize(latest), out var latestVersion) ||
            !Version.TryParse(Normalize(current), out var currentVersion))
        {
            return 0;
        }

        return latestVersion.CompareTo(currentVersion);
    }

    private static string Normalize(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        var builder = new System.Text.StringBuilder();
        foreach (var ch in trimmed)
        {
            if (char.IsDigit(ch) || ch == '.')
            {
                builder.Append(ch);
            }
            else
            {
                break;
            }
        }

        var result = builder.ToString().Trim('.');
        return result.Length == 0 ? "0.0.0" : result;
    }

}