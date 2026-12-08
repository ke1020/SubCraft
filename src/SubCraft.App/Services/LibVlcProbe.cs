using System.Runtime.InteropServices;
using System.Text;
using LibVLCSharp.Shared;

namespace SubCraft.Services;

/// <summary>
/// 命令行自检：`subcraft --libvlc-probe [媒体文件]` 打印版本、库加载与 LibVLC 初始化结果；
/// 带媒体文件时再用 vmem 回调实际解一段画面，判断解码器（H.264/HEVC）是否可用。
/// 只依赖控制台，不初始化 Avalonia，Linux 上的“无法解码”可直接用它定位。
/// </summary>
internal static class LibVlcProbe
{
    public static int Run(string? mediaPath = null)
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
            runtime?.ApplyEnvironment();
            // 完全限定：命名空间 SubCraft.Core 会盖住 LibVLCSharp.Shared.Core。
            LibVLCSharp.Shared.Core.Initialize(runtime?.LibraryDirectory is { Length: > 0 } directory ? directory : null!);

            var logs = new List<string>();
            using var libVlc = new LibVLC("--no-video-title-show");
            libVlc.Log += (_, e) =>
            {
                if (e.Level < LogLevel.Warning)
                {
                    return;
                }

                lock (logs)
                {
                    logs.Add($"[{e.Level}] {e.Message.Trim()}");
                }
            };

            Console.WriteLine($"LibVLC 初始化：成功，版本 {libVlc.Version}");

            if (string.IsNullOrWhiteSpace(mediaPath))
            {
                return 0;
            }

            return Decode(libVlc, mediaPath, logs) ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"LibVLC 初始化：失败 {ex.GetType().FullName}：{ex.Message}");
            return 1;
        }
    }

    /// <summary>vmem 输出实际解一帧：能拿到视频帧说明解码器与插件都齐了。</summary>
    private static bool Decode(LibVLC libVlc, string mediaPath, List<string> logs)
    {
        if (!File.Exists(mediaPath))
        {
            Console.WriteLine($"解码测试：找不到文件 {mediaPath}");
            return false;
        }

        var probe = new VmemProbe();
        using var media = new Media(libVlc, mediaPath, FromType.FromPath);
        using var player = new MediaPlayer(media);
        player.EnableHardwareDecoding = false;
        player.SetVideoFormatCallbacks(probe.Format, probe.Cleanup);
        player.SetVideoCallbacks(probe.Lock, probe.Unlock, probe.Display);
        player.Mute = true;

        Console.WriteLine($"解码测试：{mediaPath}");
        if (!player.Play())
        {
            Console.WriteLine("解码测试：播放启动失败");
            probe.Free();
            DumpLogs(logs);
            return false;
        }

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline && probe.FrameCount == 0)
        {
            Thread.Sleep(50);
        }

        player.Stop();
        var frames = probe.FrameCount;
        if (frames > 0)
        {
            Console.WriteLine($"解码结果：收到 {frames} 帧，画面 {probe.Width}x{probe.Height}，首帧有像素数据：{(probe.HasPixels() ? "是" : "否")}");
        }
        else
        {
            Console.WriteLine("解码结果：未收到视频帧（解码器缺失，或文件没有视频轨）");
        }

        probe.Free();
        DumpLogs(logs);
        return frames > 0;
    }

    private static void DumpLogs(List<string> logs)
    {
        lock (logs)
        {
            if (logs.Count == 0)
            {
                return;
            }

            Console.WriteLine($"LibVLC 日志（警告及以上 {logs.Count} 条，显示前 20 条）：");
            foreach (var line in logs.Take(20))
            {
                Console.WriteLine($"  {line}");
            }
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

    /// <summary>接住 vmem 帧的探针：格式回调里按 RV32 申请缓冲，显示回调里计数。</summary>
    private sealed class VmemProbe
    {
        private const int BufferCount = 3;

        private readonly IntPtr[] _buffers = new IntPtr[BufferCount];
        private readonly object _sync = new();
        private int _writeIndex = -1;
        private int _lastSlot = -1;
        private int _frames;
        private int _stride;

        public int Width { get; private set; }

        public int Height { get; private set; }

        public int FrameCount => Volatile.Read(ref _frames);

        public uint Format(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
        {
            var tag = Encoding.ASCII.GetBytes("RV32");
            Marshal.Copy(tag, 0, chroma, tag.Length);

            var stride = (int)width * 4;
            pitches = (uint)stride;
            lines = height;

            lock (_sync)
            {
                Free();
                Width = (int)width;
                Height = (int)height;
                _stride = stride;
                for (var slot = 0; slot < BufferCount; slot++)
                {
                    _buffers[slot] = Marshal.AllocHGlobal(Math.Max(4, stride * Height));
                }
            }

            return 1;
        }

        public void Cleanup(ref IntPtr opaque)
        {
            lock (_sync)
            {
                Free();
            }
        }

        public IntPtr Lock(IntPtr opaque, IntPtr planes)
        {
            IntPtr buffer;
            lock (_sync)
            {
                if (_buffers[0] == IntPtr.Zero)
                {
                    return IntPtr.Zero;
                }

                var slot = Interlocked.Increment(ref _writeIndex);
                slot = (slot % BufferCount + BufferCount) % BufferCount;
                buffer = _buffers[slot];
                _lastSlot = slot;
            }

            Marshal.WriteIntPtr(planes, 0, buffer);
            for (var plane = 1; plane < 4; plane++)
            {
                Marshal.WriteIntPtr(planes, IntPtr.Size * plane, IntPtr.Zero);
            }

            return buffer;
        }

        public void Unlock(IntPtr opaque, IntPtr picture, IntPtr planes)
        {
        }

        public void Display(IntPtr opaque, IntPtr picture)
        {
            Interlocked.Increment(ref _frames);
        }

        public bool HasPixels()
        {
            lock (_sync)
            {
                var slot = _lastSlot;
                if (slot < 0 || _buffers[slot] == IntPtr.Zero || _stride <= 0)
                {
                    return false;
                }

                unsafe
                {
                    var pixels = (int*)_buffers[slot];
                    for (var index = 0; index < _stride / 4; index++)
                    {
                        if (pixels[index] != 0)
                        {
                            return true;
                        }
                    }
                }

                return false;
            }
        }

        public void Free()
        {
            for (var slot = 0; slot < BufferCount; slot++)
            {
                if (_buffers[slot] != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(_buffers[slot]);
                    _buffers[slot] = IntPtr.Zero;
                }
            }

            _lastSlot = -1;
        }
    }

    [DllImport("libdl.so.2", EntryPoint = "dlopen")]
    private static extern IntPtr DlOpen(string fileName, int flags);

    [DllImport("libdl.so.2", EntryPoint = "dlclose")]
    private static extern int DlClose(IntPtr handle);

    [DllImport("libdl.so.2", EntryPoint = "dlerror")]
    private static extern IntPtr DlError();
}
