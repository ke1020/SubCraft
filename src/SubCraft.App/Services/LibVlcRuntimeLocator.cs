using System.Runtime.InteropServices;

namespace SubCraft.Services;

/// <summary>一次 LibVLC 原生运行时的定位结果。</summary>
public sealed record LibVlcRuntime(string LibraryDirectory, string LibraryPath, string? PluginsDirectory)
{
    public const string PluginsVariable = "VLC_PLUGIN_PATH";

    /// <summary>
    /// 让 LibVLC 找到随包分发的插件目录。LibVLC 只会扫描编译期写死的系统路径
    /// （发行版 VLC 的 plugins 目录），包内自带的运行时必须用 VLC_PLUGIN_PATH 补上；
    /// 解码器（含 H.264/HEVC）都在插件里，缺了这一句就无法解码。
    /// 必须在创建 LibVLC 实例之前调用。
    /// </summary>
    public void ApplyEnvironment()
    {
        if (!string.IsNullOrEmpty(PluginsDirectory))
        {
            Environment.SetEnvironmentVariable(PluginsVariable, PluginsDirectory);
        }
    }

    /// <summary>
    /// 初始化原生库，必须在创建 LibVLC 之前调用：设置插件目录，并在 Linux 上先按绝对路径
    /// 把自带的 libvlc 载进进程。LibVLCSharp 在 Linux 上拒绝自定义运行时目录（只认默认搜索
    /// 路径），名字解析又会被系统的 libvlc.so.5 抢先，所以先载入包内副本，后续按名字加载
    /// 会复用同一个对象；它的 $ORIGIN 相对路径也能把依赖都指向包内目录。
    /// </summary>
    public void Prepare()
    {
        ApplyEnvironment();

        if (OperatingSystem.IsLinux() && Path.IsPathRooted(LibraryPath))
        {
            try
            {
                NativeLibrary.Load(LibraryPath);
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
            {
                // 预加载失败不算错：后面按名字加载还会再试一次，失败原因也会由它报出来。
            }
        }
    }

    /// <summary>交给 LibVLCSharp 的运行时目录：只有 Windows/macOS 支持自定义目录，Linux 必须传 null。</summary>
    public string? DirectoryArgument
        => OperatingSystem.IsLinux() || LibraryDirectory.Length == 0 ? null : LibraryDirectory;
}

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
        // 包内自带的运行时放在 libvlc-runtime/lib（与发行版的 /usr/lib/<triplet> 同布局，
        // 插件在其下的 vlc/plugins），由 FindPlugins 的 "vlc/plugins" 候选命中。
        // 目录名不能叫 libvlc：/opt/subcraft/libvlc 会被当成裸库名的候选去 dlopen。
        candidates.Add(Path.Combine(baseDirectory, "libvlc-runtime", "lib"));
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