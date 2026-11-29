using System.Runtime.InteropServices;

namespace SubCraft.Installer;

/// <summary>LibVLC 原生运行时的提供方式。</summary>
public enum LibVlcInstallKind
{
    /// <summary>从 NuGet 下载官方二进制包并解压。</summary>
    NuGetPackage,

    /// <summary>由系统包管理器提供，安装器只做检测与提示。</summary>
    SystemPackage
}

/// <summary>一个目标平台（RID）对应的 LibVLC 来源。</summary>
public sealed record LibVlcTarget(
    string Rid,
    LibVlcInstallKind Kind,
    string PackageId = "",
    string Version = "",
    string BuildFolder = "",
    string Note = "");

/// <summary>LibVLC 原生库清单：编辑器不引用这些包，仅由安装器按平台落盘。</summary>
public static class LibVlcCatalog
{
    public const string WindowsPackageId = "VideoLAN.LibVLC.Windows";
    public const string MacPackageId = "VideoLAN.LibVLC.Mac";
    public const string WindowsVersion = "3.0.24";
    public const string MacVersion = "3.1.3.2";

    public const string LinuxNote = "Linux 不提供官方 NuGet 二进制包，请用系统包：Debian/Ubuntu 执行 apt install libvlc5，Fedora 执行 dnf install libvlc。";

    public static IReadOnlyList<LibVlcTarget> All { get; } =
    [
        new("win-x64", LibVlcInstallKind.NuGetPackage, WindowsPackageId, WindowsVersion, "x64"),
        new("win-x86", LibVlcInstallKind.NuGetPackage, WindowsPackageId, WindowsVersion, "x86"),
        new("win-arm64", LibVlcInstallKind.NuGetPackage, WindowsPackageId, WindowsVersion, "arm64"),
        new("osx-x64", LibVlcInstallKind.NuGetPackage, MacPackageId, MacVersion, "macos/osx-x64"),
        new("osx-arm64", LibVlcInstallKind.NuGetPackage, MacPackageId, MacVersion, "macos/osx-arm64"),
        new("linux-x64", LibVlcInstallKind.SystemPackage, Note: LinuxNote),
        new("linux-arm64", LibVlcInstallKind.SystemPackage, Note: LinuxNote)
    ];

    /// <summary>默认安装根目录：<c>%LOCALAPPDATA%\SubCraft\runtime\libvlc</c>（macOS/Linux 由 .NET 映射到用户数据目录）。</summary>
    public static string DefaultRoot
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SubCraft", "runtime", "libvlc");

    public static LibVlcTarget? Find(string rid)
        => All.FirstOrDefault(target => string.Equals(target.Rid, rid, StringComparison.OrdinalIgnoreCase));

    /// <summary>推断当前系统 RID；无法识别时返回 null。</summary>
    public static string? DetectRid()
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