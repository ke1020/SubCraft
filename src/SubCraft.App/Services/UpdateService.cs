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

/// <summary>版本检测：从版本档的 updateApi 拉取 { version, downloadUrl, notes, publishedAt }。</summary>
public sealed class UpdateService : IUpdateService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly IEditionService _edition;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public UpdateService(IEditionService edition) => _edition = edition;

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var info = _edition.Current;
        if (string.IsNullOrWhiteSpace(info.UpdateApi))
        {
            return Failed();
        }

        try
        {
            using var response = await _http.GetAsync(info.UpdateApi, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Failed();
            }

            var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var latest = JsonSerializer.Deserialize<UpdatePayload>(payload, JsonOptions);
            if (string.IsNullOrWhiteSpace(latest?.Version))
            {
                return Failed();
            }

            var hasUpdate = CompareVersions(latest.Version, info.Version) > 0;
            return new UpdateCheckResult(true, latest.Version, latest.DownloadUrl, latest.Notes, hasUpdate);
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
        var builder = new System.Text.StringBuilder();
        foreach (var ch in value.Trim())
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

    private sealed record UpdatePayload(string? Version, string? DownloadUrl, string? Notes, string? PublishedAt);
}