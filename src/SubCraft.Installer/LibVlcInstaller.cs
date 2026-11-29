using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace SubCraft.Installer;

public enum InstallOutcome
{
    Installed,
    UpToDate,
    Unavailable,
    Failed
}

public sealed record InstallResult(InstallOutcome Outcome, string Message, string? Directory = null);

/// <summary>LibVLC 原生库安装器：从 NuGet 下载官方二进制包并解压到用户数据目录。</summary>
public sealed class LibVlcInstaller
{
    private static readonly JsonSerializerOptions ManifestJsonOptions = new() { WriteIndented = true };

    private readonly HttpClient _http;
    private readonly Action<string> _log;

    public LibVlcInstaller(Action<string> log, HttpMessageHandler? handler = null)
    {
        _log = log;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = Timeout.InfiniteTimeSpan;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("SubCraft.Installer/1.0");
    }

    public async Task<InstallResult> InstallAsync(
        LibVlcTarget target,
        string root,
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        if (target.Kind == LibVlcInstallKind.SystemPackage)
        {
            return CheckSystemPackage(target);
        }

        var installDirectory = Path.Combine(root, target.Rid);
        var manifestPath = Path.Combine(installDirectory, ManifestFileName);
        var manifest = await ReadManifestAsync(manifestPath, cancellationToken);

        if (!force && manifest is { } existing
            && existing.Version == target.Version
            && existing.PackageId == target.PackageId
            && ContainsLibVlc(installDirectory))
        {
            _log($"{target.Rid}: 已安装 LibVLC {existing.Version}，跳过（--force 可重装）。");
            return new InstallResult(InstallOutcome.UpToDate, $"已安装 {existing.Version}", installDirectory);
        }

        var cacheDirectory = Path.Combine(root, ".cache");
        Directory.CreateDirectory(cacheDirectory);
        var packagePath = Path.Combine(cacheDirectory, $"{target.PackageId}.{target.Version}.nupkg");


        if (!File.Exists(packagePath))
        {
            var url = $"https://api.nuget.org/v3-flatcontainer/{target.PackageId.ToLowerInvariant()}/{target.Version}/{target.PackageId.ToLowerInvariant()}.{target.Version}.nupkg";
            _log($"{target.Rid}: 下载 {target.PackageId} {target.Version}");
            var downloaded = await DownloadAsync(url, packagePath, cancellationToken);
            if (!downloaded)
            {
                return new InstallResult(InstallOutcome.Failed, "下载失败，请检查网络后重试。");
            }
        }
        else
        {
            _log($"{target.Rid}: 使用缓存 {Path.GetFileName(packagePath)}");
        }

        try
        {
            RecreateDirectory(installDirectory);
            var fileCount = ExtractBuild(packagePath, target, installDirectory);
            if (fileCount == 0)
            {
                return new InstallResult(InstallOutcome.Failed, "包内未找到可安装的 build 目录。");
            }

            var sha256 = await ComputeSha256Async(packagePath, cancellationToken);
            var result = new LibVlcManifest(
                target.Rid, target.PackageId, target.Version, sha256,
                new FileInfo(packagePath).Length, fileCount, DateTimeOffset.Now);
            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(result, ManifestJsonOptions), cancellationToken);

            _log($"{target.Rid}: 安装完成，{fileCount} 个文件 → {installDirectory}");
            return new InstallResult(InstallOutcome.Installed, $"已安装 {target.Version}", installDirectory);
        }
        catch (InvalidDataException ex)
        {
            return new InstallResult(InstallOutcome.Failed, $"安装包损坏：{ex.Message}");
        }
        catch (IOException ex)
        {
            return new InstallResult(InstallOutcome.Failed, $"写入失败：{ex.Message}");
        }
    }

    public Task<InstallResult> CleanAsync(LibVlcTarget target, string root, CancellationToken cancellationToken = default)
    {
        var installDirectory = Path.Combine(root, target.Rid);
        if (Directory.Exists(installDirectory))
        {
            Directory.Delete(installDirectory, recursive: true);
            _log($"{target.Rid}: 已删除 {installDirectory}");
            return Task.FromResult(new InstallResult(InstallOutcome.Installed, "已清理", installDirectory));
        }

        return Task.FromResult(new InstallResult(InstallOutcome.UpToDate, "目录不存在，无需清理", installDirectory));
    }

    private const string ManifestFileName = "install.json";

    private InstallResult CheckSystemPackage(LibVlcTarget target)
    {
        var found = OperatingSystem.IsLinux()
            ? ExistingLinuxLibraries().FirstOrDefault()
            : null;

        if (found is not null)
        {
            _log($"{target.Rid}: 检测到系统 LibVLC {found}");
            return new InstallResult(InstallOutcome.UpToDate, $"系统已提供 {found}", null);
        }

        _log($"{target.Rid}: 不提供官方二进制包。{target.Note}");
        return new InstallResult(InstallOutcome.Unavailable, target.Note);
    }

    private static IEnumerable<string> ExistingLinuxLibraries()
    {
        string[] candidates =
        [
            "/usr/lib/x86_64-linux-gnu/libvlc.so.5",
            "/usr/lib/aarch64-linux-gnu/libvlc.so.5",
            "/usr/lib64/libvlc.so.5",
            "/usr/lib/libvlc.so.5"
        ];

        return candidates.Where(File.Exists);
    }

    private async Task<bool> DownloadAsync(string url, string destinationPath, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    _log($"下载地址不存在：{url}");
                    return false;
                }

                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? 0;

                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var destination = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
                var buffer = new byte[81920];
                long read = 0;
                int current;
                var lastPercent = -1;

                while ((current = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await destination.WriteAsync(buffer.AsMemory(0, current), cancellationToken);
                    read += current;

                    if (total > 0)
                    {
                        var percent = (int)(read * 100 / total);
                        if (percent != lastPercent && percent % 5 == 0)
                        {
                            lastPercent = percent;
                            _log($"  {percent}%  ({read / 1048576.0:F1} MB / {total / 1048576.0:F1} MB)");
                        }
                    }
                }

                if (total > 0 && read != total)
                {
                    _log($"下载不完整：{read}/{total} 字节");
                    continue;
                }

                return true;
            }
            catch (Exception ex) when ((ex is HttpRequestException or IOException or TaskCanceledException)
                                       && !cancellationToken.IsCancellationRequested)
            {
                _log($"下载中断（第 {attempt}/3 次）：{ex.Message}");
                if (File.Exists(destinationPath))
                {
                    File.Delete(destinationPath);
                }
            }
        }

        return false;
    }

    private static int ExtractBuild(string packagePath, LibVlcTarget target, string installDirectory)
    {
        using var archive = ZipFile.OpenRead(packagePath);
        var preferred = target.BuildFolder.Length > 0 ? $"build/{target.BuildFolder}/" : string.Empty;
        var entries = SelectBuildEntries(archive, preferred).ToList();
        var count = 0;

        foreach (var (entry, entryPrefix) in entries)
        {
            var relative = entry.FullName[entryPrefix.Length..].Replace('/', Path.DirectorySeparatorChar);
            if (relative.Length == 0)
            {
                continue;
            }

            var destination = Path.GetFullPath(Path.Combine(installDirectory, relative));
            if (!destination.StartsWith(Path.GetFullPath(installDirectory), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, overwrite: true);
            count++;
        }

        return count;
    }

    private static List<(ZipArchiveEntry Entry, string Prefix)> SelectBuildEntries(ZipArchive archive, string preferred)
    {
        var candidates = new[] { preferred, "build/" }
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in candidates)
        {
            var matches = archive.Entries
                .Where(entry => entry.FullName.StartsWith(candidate, StringComparison.OrdinalIgnoreCase)
                                && entry.Name.Length > 0)
                .Select(entry => (Entry: entry, Prefix: candidate))
                .ToList();

            if (matches.Count > 0)
            {
                return matches;
            }
        }

        return [];
    }

    private static bool ContainsLibVlc(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return false;
        }

        string[] names = ["libvlc.dll", "libvlc.dylib", "libvlc.so", "libvlc.so.5"];
        return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Any(path => names.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase));
    }

    private static void RecreateDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }

        Directory.CreateDirectory(path);
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexStringLower(hash);
    }

    private static async Task<LibVlcManifest?> ReadManifestAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<LibVlcManifest>(await File.ReadAllTextAsync(path, cancellationToken));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record LibVlcManifest(
        string Rid,
        string PackageId,
        string Version,
        string Sha256,
        long PackageBytes,
        int FileCount,
        DateTimeOffset InstalledAt);
}