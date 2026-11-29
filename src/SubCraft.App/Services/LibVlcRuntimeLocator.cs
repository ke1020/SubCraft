using System.Runtime.InteropServices;

namespace SubCraft.Services;

/// <summary>一次 LibVLC 原生运行时的定位结果。</summary>
public sealed record LibVlcRuntime(string LibraryDirectory, string LibraryPath, string? PluginsDirectory);

/// <summary>
/// 定位由 SubCraft.Installer 安装的 LibVLC 原生库；编辑器不引用任何 LibVLC 二进制包。
/// </summary>
public static class LibVlcRuntimeLocator
{
    public const string DirectoryVariable = "SUBCRAFT_LIBVLC_DIR";

    public static LibVlcRuntime? Resolve()
    {
        var rid = DetectRid();

        foreach (var directory in CandidateDirectories(rid))
        {
            var library = FindLibrary(directory);
            if (library is not null)
            {
                return new LibVlcRuntime(directory, library, FindPlugins(directory));
            }
        }

        return ResolveSystemLibrary();
    }

    private static IEnumerable<string> CandidateDirectories(string? rid)
    {
        var candidates = new List<string>();

        var configured = Environment.GetEnvironmentVariable(DirectoryVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            candidates.Add(configured);
            if (rid is not null)
            {
                candidates.Add(Path.Combine(configured, rid));
            }

            candidates.Add(Path.Combine(configured, "lib"));
        }

        var baseDirectory = AppContext.BaseDirectory;
        candidates.Add(Path.Combine(baseDirectory, "libvlc"));
        if (rid is not null)
        {
            candidates.Add(Path.Combine(baseDirectory, "libvlc", rid));
            candidates.Add(Path.Combine(baseDirectory, "libvlc", rid, "lib"));
        }

        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SubCraft", "runtime", "libvlc");

        candidates.Add(root);
        if (rid is not null)
        {
            candidates.Add(Path.Combine(root, rid));
            candidates.Add(Path.Combine(root, rid, "lib"));
        }

        return candidates.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string? FindLibrary(string directory)
    {
        string[] names = OperatingSystem.IsWindows()
            ? ["libvlc.dll"]
            : OperatingSystem.IsMacOS()
                ? ["libvlc.dylib"]
                : ["libvlc.so.5", "libvlc.so"];

        foreach (var name in names)
        {
            var path = Path.Combine(directory, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static string? FindPlugins(string libraryDirectory)
    {
        string[] candidates =
        [
            Path.Combine(libraryDirectory, "plugins"),
            Path.Combine(libraryDirectory, "vlc", "plugins"),
            Path.Combine(libraryDirectory, "lib", "vlc", "plugins")
        ];

        return candidates.FirstOrDefault(Directory.Exists);
    }

    private static LibVlcRuntime? ResolveSystemLibrary()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        foreach (var name in new[] { "libvlc.so.5", "libvlc.so" })
        {
            if (!NativeLibrary.TryLoad(name, out var handle))
            {
                continue;
            }

            NativeLibrary.Free(handle);
            return new LibVlcRuntime(string.Empty, name, null);
        }

        return null;
    }

    private static string? DetectRid()
    {
        var architecture = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.X86 => "x86",
            Architecture.Arm64 => "arm64",
            _ => null
        };

        if (architecture is null)
        {
            return null;
        }

        if (OperatingSystem.IsWindows())
        {
            return "win-" + architecture;
        }

        if (OperatingSystem.IsMacOS())
        {
            return "osx-" + architecture;
        }

        return OperatingSystem.IsLinux() ? "linux-" + architecture : null;
    }
}