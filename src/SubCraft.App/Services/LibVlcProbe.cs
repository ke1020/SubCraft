using System.Runtime.InteropServices;
using LibVLCSharp.Shared;

namespace SubCraft.Services;

/// <summary>
/// 命令行自检：`subcraft --libvlc-probe` 打印版本、库加载与 LibVLC 初始化结果。
/// 只依赖控制台，不初始化 Avalonia，Linux 上的“无法解码”可直接用它定位。
/// </summary>
internal static class LibVlcProbe
{
    public static int Run()
    {
        Console.WriteLine($"SubCraft {typeof(LibVlcProbe).Assembly.GetName().Version}");
        Console.WriteLine($"平台：{RuntimeInformation.OSDescription} / {RuntimeInformation.ProcessArchitecture}");
        Console.WriteLine($"LD_LIBRARY_PATH：{Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? "(未设置)"}");

        foreach (var name in new[] { "libvlc", "libvlc.so", "libvlc.so.5", "libvlccore.so.9" })
        {
            Report($"裸库名 {name}", name);
            Report($"程序目录 {name}", Path.Combine(AppContext.BaseDirectory, name));
        }

        DumpDlopenErrors();

        var runtime = LibVlcRuntimeLocator.Resolve();
        Console.WriteLine(runtime is null
            ? "运行时定位：未找到"
            : $"运行时定位：{runtime.LibraryPath}（目录 {runtime.LibraryDirectory}，插件 {runtime.PluginsDirectory ?? "无"}）");

        try
        {
            // 完全限定：命名空间 SubCraft.Core 会盖住 LibVLCSharp.Shared.Core。
            LibVLCSharp.Shared.Core.Initialize(runtime?.LibraryDirectory is { Length: > 0 } directory ? directory : null!);
            using var libVlc = new LibVLC("--quiet");
            Console.WriteLine($"LibVLC 初始化：成功，版本 {libVlc.Version}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"LibVLC 初始化：失败 {ex.GetType().FullName}：{ex.Message}");
            return 1;
        }
    }

    /// <summary>裸库名要走 ldconfig / LD_LIBRARY_PATH，绝对路径对应 .NET 在程序目录的探测。</summary>
    private static void Report(string label, string library)
    {
        var loaded = NativeLibrary.TryLoad(library, out var handle);
        Console.WriteLine($".NET 加载 {label}：{(loaded ? "成功" : "失败")}");
        if (loaded)
        {
            NativeLibrary.Free(handle);
        }
    }

    /// <summary>NativeLibrary 不返回失败原因，这里用 dlopen/dlerror 把动态加载器的原话打出来。</summary>
    private static void DumpDlopenErrors()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            foreach (var name in new[] { "libvlc", "libvlc.so", "libvlc.so.5" })
            {
                var handle = DlOpen(name, 1);
                if (handle != IntPtr.Zero)
                {
                    Console.WriteLine($"dlopen {name}：成功");
                    DlClose(handle);
                    continue;
                }

                var error = DlError();
                Console.WriteLine($"dlopen {name}：失败 {Marshal.PtrToStringAnsi(error)}");
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Console.WriteLine($"dlopen 不可用：{ex.Message}");
        }
    }

    [DllImport("libdl.so.2", EntryPoint = "dlopen")]
    private static extern IntPtr DlOpen(string fileName, int flags);

    [DllImport("libdl.so.2", EntryPoint = "dlclose")]
    private static extern int DlClose(IntPtr handle);

    [DllImport("libdl.so.2", EntryPoint = "dlerror")]
    private static extern IntPtr DlError();
}
