using System.Text.Json;

namespace SubCraft.Services;

public sealed record UpdateCheckResult(
    bool Succeeded,
    string? LatestVersion,
    string? DownloadUrl,
    string? Notes,
    bool HasUpdate,
    string? PublishedAt = null);

public interface IUpdateService
{
    Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 版本检测：从版本档的 updateManifest 读取清单。兼容两种格式——
/// GitHub Release latest（tag_name / html_url / body / assets）与
/// 仓库内静态清单（version / downloadUrl / notes，如 Gitee raw 直链）。
/// </summary>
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

            string? version;
            string? pageUrl;
            string? body;
            string? publishedAt;
            string? assetUrl = null;

            if (root.TryGetProperty("tag_name", out var tagElement))
            {
                version = tagElement.GetString();
                pageUrl = ReadString(root, "html_url");
                body = ReadString(root, "body");
                publishedAt = ReadString(root, "published_at");
                assetUrl = ReadAssetUrl(root, info.Edition);
            }
            else if (root.TryGetProperty("version", out var versionElement))
            {
                version = versionElement.GetString();
                pageUrl = ReadString(root, "downloadUrl")
                          ?? ReadString(root, "download_url")
                          ?? ReadString(root, "url");
                body = ReadString(root, "notes") ?? ReadString(root, "body") ?? ReadString(root, "changelog");
                publishedAt = ReadString(root, "publishedAt") ?? ReadString(root, "published_at");
            }
            else
            {
                return Failed();
            }

            if (string.IsNullOrWhiteSpace(version))
            {
                return Failed();
            }

            // 下载地址优先取发布附件，其次清单里的页面地址，最后回退官网。
            var downloadUrl = assetUrl ?? pageUrl;
            if (string.IsNullOrWhiteSpace(downloadUrl) && !string.IsNullOrWhiteSpace(info.OfficialWebsite))
            {
                downloadUrl = info.OfficialWebsite;
            }

            var hasUpdate = CompareVersions(version, info.Version) > 0;
            return new UpdateCheckResult(true, version, downloadUrl, body, hasUpdate, publishedAt);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return Failed();
        }
    }

    private static string? ReadString(JsonElement root, string property)
        => root.TryGetProperty(property, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    /// <summary>
    /// GitHub Release 附件的下载地址：优先挑与当前版本档（cn / intl）同名的包，
    /// 同版本档里优先完整版（video），都没有匹配时回退到第一个附件。
    /// </summary>
    private static string? ReadAssetUrl(JsonElement root, string edition)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var marker = string.Equals(edition, "intl", StringComparison.OrdinalIgnoreCase) ? "intl" : "cn";
        string? first = null;
        string? editionMatch = null;
        foreach (var asset in assets.EnumerateArray())
        {
            var url = ReadString(asset, "browser_download_url");
            if (string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            first ??= url;
            var name = ReadString(asset, "name") ?? url;
            if (!name.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            editionMatch ??= url;
            if (name.Contains("video", StringComparison.OrdinalIgnoreCase))
            {
                return url;
            }
        }

        return editionMatch ?? first;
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