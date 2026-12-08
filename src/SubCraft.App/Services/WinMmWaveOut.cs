using System.Runtime.InteropServices;
using NAudio.Wave;

namespace SubCraft.Services;

/// <summary>
/// 最小 winmm（waveOut）输出。
/// <para>
/// NAudio 自带的 <c>WasapiOut</c> 依赖 COM 协类激活，NativeAOT 下抛 InvalidProgramException；
/// <c>WaveOutEvent</c> / <c>WaveOut</c> 的 <c>ref</c> 结构体编组在 AOT 下拿不到 waveOutPrepareHeader
/// 回写的 dwFlags（报 WaveHeaderUnprepared），<c>DirectSoundOut</c> 又缺 COM 包装器。
/// 这里改为手动分配原生内存、自己维护 WAVEHDR，只走 winmm 的纯 P/Invoke，AOT 与 JIT 都可用。
/// </para>
/// </summary>
internal sealed class WinMmWaveOut : IWavePlayer
{
    private const int OpenMessage = 0x3BB;
    private const int DoneMessage = 0x3BD;
    private const int CallbackFunction = 0x00030000;
    private const int HeaderDone = 0x00000001;
    private const int HeaderPrepared = 0x00000002;
    private const int GmemFixed = 0x0040;
    private const int DefaultDevice = -1;

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort CbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr
    {
        public IntPtr Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public IntPtr User;
        public uint Flags;
        public uint Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(out IntPtr handle, int deviceId, ref WaveFormatEx format,
        WaveCallback callback, IntPtr instance, int flags);

    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(IntPtr handle, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(IntPtr handle, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(IntPtr handle, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutPause(IntPtr handle);

    [DllImport("winmm.dll")]
    private static extern int waveOutRestart(IntPtr handle);

    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr handle);

    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr handle);

    [DllImport("winmm.dll")]
    private static extern int waveOutSetVolume(IntPtr handle, uint volume);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalFree(IntPtr block);

    private delegate void WaveCallback(IntPtr handle, int message, IntPtr instance, IntPtr param1, IntPtr param2);

    private static readonly int HeaderSize = Marshal.SizeOf<WaveHdr>();

    private readonly object _sync = new();
    private readonly List<WaveBuffer> _buffers = new();
    private readonly WaveCallback _callback;
    private IWaveProvider? _provider;
    private IntPtr _handle;
    private int _bufferSize;
    private bool _disposed;
    private bool _ended;

    /// <param name="latencyMilliseconds">总缓冲时长，越大越不易断续，但播放位置跟随越迟钝。</param>
    /// <param name="bufferCount">缓冲块数量，实际解码粒度约为 latency / bufferCount。</param>
    public WinMmWaveOut(int latencyMilliseconds = 100, int bufferCount = 3)
    {
        LatencyMilliseconds = Math.Max(30, latencyMilliseconds);
        BufferCount = Math.Clamp(bufferCount, 2, 8);
        _callback = OnWaveOutMessage;
    }

    public int LatencyMilliseconds { get; }

    public int BufferCount { get; }

    public PlaybackState PlaybackState { get; private set; } = PlaybackState.Stopped;

    public WaveFormat OutputWaveFormat => _provider?.WaveFormat ?? WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

    /// <summary>winmm 音量接口未接入：应用内不提供音量控制，保持默认值。</summary>
    public float Volume
    {
        get => 1f;
        set => waveOutSetVolume(_handle, (uint)(Math.Clamp(value, 0f, 1f) * ushort.MaxValue));
    }

    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    public void Init(IWaveProvider waveProvider)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _provider = waveProvider;

        var format = ToNative(waveProvider.WaveFormat);
        var blockAlign = Math.Max(1, waveProvider.WaveFormat.BlockAlign);
        var perBuffer = waveProvider.WaveFormat.AverageBytesPerSecond * LatencyMilliseconds / BufferCount / 1000;
        _bufferSize = Math.Max(blockAlign, perBuffer / blockAlign * blockAlign);

        var result = waveOutOpen(out _handle, DefaultDevice, ref format, _callback, IntPtr.Zero, CallbackFunction);
        if (result != 0)
        {
            throw new InvalidOperationException($"waveOutOpen 失败：{result}");
        }

        for (var i = 0; i < BufferCount; i++)
        {
            var buffer = new WaveBuffer
            {
                Header = GlobalAlloc(GmemFixed, (UIntPtr)HeaderSize),
                Data = GlobalAlloc(GmemFixed, (UIntPtr)_bufferSize),
                Pcm = new byte[_bufferSize]
            };

            Marshal.StructureToPtr(
                new WaveHdr { Data = buffer.Data, BufferLength = (uint)_bufferSize }, buffer.Header, false);

            result = waveOutPrepareHeader(_handle, buffer.Header, HeaderSize);
            if (result != 0)
            {
                throw new InvalidOperationException($"waveOutPrepareHeader 失败：{result}");
            }

            _buffers.Add(buffer);
        }
    }

    public void Play()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_handle == IntPtr.Zero || PlaybackState == PlaybackState.Playing)
        {
            return;
        }

        if (PlaybackState == PlaybackState.Paused)
        {
            PlaybackState = PlaybackState.Playing;
            waveOutRestart(_handle);
            return;
        }

        PlaybackState = PlaybackState.Playing;
        _ended = false;
        lock (_sync)
        {
            foreach (var buffer in _buffers)
            {
                if (!Fill(buffer))
                {
                    break;
                }

                Write(buffer);
            }
        }
    }

    public void Pause()
    {
        if (PlaybackState != PlaybackState.Playing)
        {
            return;
        }

        PlaybackState = PlaybackState.Paused;
        waveOutPause(_handle);
    }

    public void Stop()
    {
        if (_handle == IntPtr.Zero || PlaybackState == PlaybackState.Stopped)
        {
            return;
        }

        PlaybackState = PlaybackState.Stopped;
        waveOutReset(_handle);

        // 与 WasapiOut 行为一致：主动停止也通知一次，调用方按 _expectedStops 计数忽略。
        ThreadPool.QueueUserWorkItem(_ => PlaybackStopped?.Invoke(this, new StoppedEventArgs()));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_handle != IntPtr.Zero)
        {
            PlaybackState = PlaybackState.Stopped;
            waveOutReset(_handle);
        }

        lock (_sync)
        {
            foreach (var buffer in _buffers)
            {
                if (_handle != IntPtr.Zero)
                {
                    waveOutUnprepareHeader(_handle, buffer.Header, HeaderSize);
                }

                if (buffer.Header != IntPtr.Zero)
                {
                    GlobalFree(buffer.Header);
                }

                if (buffer.Data != IntPtr.Zero)
                {
                    GlobalFree(buffer.Data);
                }

                buffer.Header = IntPtr.Zero;
                buffer.Data = IntPtr.Zero;
            }

            _buffers.Clear();
        }

        if (_handle != IntPtr.Zero)
        {
            waveOutClose(_handle);
            _handle = IntPtr.Zero;
        }
    }

    private void OnWaveOutMessage(IntPtr handle, int message, IntPtr instance, IntPtr param1, IntPtr param2)
    {
        if (message == OpenMessage)
        {
            return;
        }

        // 只在 WOM_DONE 里补缓冲；其余消息（关闭等）忽略。
        if (message != DoneMessage || _provider is null)
        {
            return;
        }

        lock (_sync)
        {
            if (PlaybackState != PlaybackState.Playing || _handle == IntPtr.Zero)
            {
                return;
            }

            var buffer = _buffers.Find(candidate => candidate.Header == param1);
            if (buffer is not null && Fill(buffer))
            {
                Write(buffer);
                return;
            }
        }

        if (_ended)
        {
            return;
        }

        _ended = true;
        PlaybackState = PlaybackState.Stopped;
        PlaybackStopped?.Invoke(this, new StoppedEventArgs());
    }

    /// <summary>把 provider 的数据填满一整块缓冲；流结束时返回 false。</summary>
    private bool Fill(WaveBuffer buffer)
    {
        if (_provider is null)
        {
            return false;
        }

        var read = _provider.Read(buffer.Pcm, 0, buffer.Pcm.Length);
        if (read <= 0)
        {
            return false;
        }

        if (read < buffer.Pcm.Length)
        {
            Array.Clear(buffer.Pcm, read, buffer.Pcm.Length - read);
        }

        Marshal.Copy(buffer.Pcm, 0, buffer.Data, buffer.Pcm.Length);
        return true;
    }

    private void Write(WaveBuffer buffer)
    {
        // dwFlags 直接声明为已准备：AOT 下不要依赖 PrepareHeader 的回写值。
        Marshal.StructureToPtr(
            new WaveHdr { Data = buffer.Data, BufferLength = (uint)buffer.Pcm.Length, Flags = HeaderPrepared },
            buffer.Header,
            false);

        var result = waveOutWrite(_handle, buffer.Header, HeaderSize);
        if (result != 0)
        {
            throw new InvalidOperationException($"waveOutWrite 失败：{result}");
        }
    }

    private static WaveFormatEx ToNative(WaveFormat format) => new()
    {
        FormatTag = (ushort)format.Encoding,
        Channels = (ushort)format.Channels,
        SamplesPerSec = (uint)format.SampleRate,
        AvgBytesPerSec = (uint)format.AverageBytesPerSecond,
        BlockAlign = (ushort)format.BlockAlign,
        BitsPerSample = (ushort)format.BitsPerSample
    };

    private sealed class WaveBuffer
    {
        public IntPtr Header { get; set; }

        public IntPtr Data { get; set; }

        public byte[] Pcm { get; init; } = Array.Empty<byte>();
    }
}
