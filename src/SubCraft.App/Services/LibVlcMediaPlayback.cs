using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LibVLCSharp.Shared;

namespace SubCraft.Services;

/// <summary>
/// 基于 LibVLC 的播放实现。原生库由 SubCraft.Installer 落盘，视频帧通过 vmem 回调
/// 拷贝到 <see cref="WriteableBitmap"/>，不依赖原生窗口嵌入，Windows/macOS/Linux 表现一致。
/// </summary>
internal sealed class LibVlcMediaPlayback : IMediaPlayback
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(60);
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(4);
    private const string Chroma = "RV32";
    private const int FrameBufferCount = 3;
    private const long FrameRefreshDurationMs = 120;
    private const int FrameRefreshTimeoutMs = 900;

    private readonly LibVlcRuntime _runtime;
    private readonly DispatcherTimer _timer;
    private readonly object _bufferLock = new();
    private readonly MediaPlayer.LibVLCVideoFormatCb _formatCallback;
    private readonly MediaPlayer.LibVLCVideoCleanupCb _cleanupCallback;
    private readonly MediaPlayer.LibVLCVideoLockCb _lockCallback;
    private readonly MediaPlayer.LibVLCVideoUnlockCb _unlockCallback;
    private readonly MediaPlayer.LibVLCVideoDisplayCb _displayCallback;

    private readonly IntPtr[] _frameBuffers = new IntPtr[FrameBufferCount];
    private int _writeFrameIndex = -1;
    private int _readyFrameIndex = -1;

    private LibVLC? _libVlc;
    private MediaPlayer? _player;
    private Media? _media;
    private int _pixelWidth;
    private int _pixelHeight;
    private int _stride;
    private WriteableBitmap? _bitmap;
    private bool _framePostQueued;
    private bool _hasVideo;
    private bool _disposed;
    private TimeSpan _duration;
    private bool _frameRefreshActive;
    private bool _userMuted;
    private long _frameRefreshStopMs;
    private DateTime _frameRefreshDeadline;
    private long _lastSeekTargetMs = -1;

    public LibVlcMediaPlayback(LibVlcRuntime runtime)
    {
        _runtime = runtime;
        _formatCallback = HandleFormat;
        _cleanupCallback = HandleCleanup;
        _lockCallback = HandleLock;
        _unlockCallback = HandleUnlock;
        _displayCallback = HandleDisplay;
        _timer = new DispatcherTimer(PollInterval, DispatcherPriority.Background, (_, _) => Poll());
        _timer.Stop();

        Initialize();
    }

    public bool IsLoaded => _player is not null;

    public bool IsPlaying => _player?.IsPlaying ?? false;

    public bool HasVideo => _hasVideo;

    public bool SupportsVideo => _libVlc is not null;


    public TimeSpan Duration => _duration > TimeSpan.Zero ? _duration : TimeSpan.FromMilliseconds(Math.Max(0, _player?.Length ?? 0));

    public TimeSpan Position => TimeSpan.FromMilliseconds(Math.Max(0, _player?.Time ?? 0));

    public IImage? Frame { get; private set; }

    public string? BackendError { get; private set; }

    public event EventHandler<TimeSpan>? PositionChanged;

    public event EventHandler? PlaybackEnded;

    public event EventHandler? FrameChanged;

    public async Task<bool> LoadAsync(string mediaPath, CancellationToken cancellationToken = default)
    {
        ReleaseMedia();

        if (_libVlc is null || string.IsNullOrWhiteSpace(mediaPath))
        {
            return false;
        }

        try
        {
            _media = new Media(_libVlc, mediaPath, FromType.FromPath);
            await ParseDurationAsync(_media).ConfigureAwait(false);

            _player = new MediaPlayer(_media);

            // vmem 输出只能拿到 CPU 内存：libvlc 尝试硬解（dxva2_vld）会失败并重建 vout，
            // 造成明显卡顿，因此显式使用软解。
            _player.EnableHardwareDecoding = false;
            _player.SetVideoFormatCallbacks(_formatCallback, _cleanupCallback);
            _player.SetVideoCallbacks(_lockCallback, _unlockCallback, _displayCallback);
            _player.Mute = true;
            _player.Play();

            await WaitForOpenAsync(cancellationToken).ConfigureAwait(false);
            _player.SetPause(true);
            _player.Mute = false;
            _userMuted = false;

            if (_media.Duration > 0)
            {
                _duration = TimeSpan.FromMilliseconds(_media.Duration);
            }

            return true;
        }
        catch (Exception ex) when (ex is VLCException or DllNotFoundException or InvalidOperationException
                                       or ArgumentException or EntryPointNotFoundException)
        {
            BackendError = ex.Message;
            ReleaseMedia();
            return false;
        }
    }

    public void Play()
    {
        if (_player is null || _disposed)
        {
            return;
        }

        CancelFrameRefresh();
        if (_player.State is VLCState.Ended or VLCState.Error)
        {
            _player.Stop();
        }

        _player.Play();
        _timer.Start();
    }

    public void Pause()
    {
        if (_player is null)
        {
            return;
        }

        CancelFrameRefresh();
        _player.SetPause(true);
        _timer.Stop();
        RaisePositionChanged();
    }

    public void Seek(TimeSpan position)
    {
        if (_player is null)
        {
            return;
        }

        var mediaDurationMs = _duration > TimeSpan.Zero
            ? (long)_duration.TotalMilliseconds
            : Math.Max(0L, _player.Length);
        var milliseconds = (long)Math.Max(0, position.TotalMilliseconds);
        if (mediaDurationMs > 0)
        {
            milliseconds = Math.Min(milliseconds, Math.Max(0L, mediaDurationMs - 1));
        }

        if (_player.IsPlaying || !_hasVideo)
        {
            _player.Time = milliseconds;
        }
        else if (Math.Abs(milliseconds - _lastSeekTargetMs) > 50)
        {
            BeginFrameRefresh(milliseconds);
        }

        _lastSeekTargetMs = milliseconds;
        RaisePositionChanged();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        ReleaseMedia();
        FreeBuffers();

        _libVlc?.Dispose();
        _libVlc = null;
    }

    /// <summary>暂停态 seek 时 vmem 不会出帧：短暂静音播放并在播放态 seek，随后暂停回目标位置。</summary>
    private void BeginFrameRefresh(long targetMilliseconds)
    {
        if (_player is null)
        {
            return;
        }

        if (!_frameRefreshActive)
        {
            _userMuted = _player.Mute;
        }

        _frameRefreshStopMs = targetMilliseconds + FrameRefreshDurationMs;
        _frameRefreshDeadline = DateTime.UtcNow.AddMilliseconds(FrameRefreshTimeoutMs);
        _frameRefreshActive = true;
        _player.Mute = true;
        _player.Play();
        _player.Time = targetMilliseconds;
        _timer.Start();
    }

    private void CancelFrameRefresh()
    {
        if (!_frameRefreshActive)
        {
            return;
        }

        _frameRefreshActive = false;
        if (_player is not null)
        {
            _player.Mute = _userMuted;
        }
    }

    private void Initialize()
    {
        try
        {
            if (OperatingSystem.IsWindows() && _runtime.LibraryDirectory.Length > 0)
            {
                SetDllDirectory(_runtime.LibraryDirectory);
            }

            _runtime.ApplyEnvironment();
            LibVLCSharp.Shared.Core.Initialize(_runtime.LibraryDirectory.Length > 0 ? _runtime.LibraryDirectory : null!);

            var options = new List<string>
            {
                "--no-video-title-show",
                "--no-sub-autodetect-file",
                "--quiet"
            };

            _libVlc = new LibVLC(options.ToArray());
            BackendError = null;
        }
        catch (Exception ex)
        {
            // 原生库加载失败是最常见的降级原因，原因记下来给界面提示用。
            BackendError = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            _libVlc = null;
        }
    }

    private static async Task ParseDurationAsync(Media media)
    {
        try
        {
            await media.Parse(MediaParseOptions.ParseLocal, (int)LoadTimeout.TotalMilliseconds).ConfigureAwait(false);
        }
        catch (VLCException)
        {
        }
    }

    private async Task WaitForOpenAsync(CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + LoadTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (_player is null || _player.Length > 0 || _hasVideo)
            {
                return;
            }

            await Task.Delay(80, cancellationToken).ConfigureAwait(false);
        }
    }

    private void Poll()
    {
        if (_player is null)
        {
            return;
        }

        if (_frameRefreshActive)
        {
            if (_player.Time >= _frameRefreshStopMs || DateTime.UtcNow >= _frameRefreshDeadline)
            {
                var target = _frameRefreshStopMs - FrameRefreshDurationMs;
                _frameRefreshActive = false;
                _player.SetPause(true);
                _player.Time = target;
                _player.Mute = _userMuted;
                _timer.Stop();
                RaisePositionChanged();
            }

            return;
        }

        var state = _player.State;
        if (state is VLCState.Ended or VLCState.Error)
        {
            _timer.Stop();
            if (state == VLCState.Ended)
            {
                Dispatcher.UIThread.Post(() => PlaybackEnded?.Invoke(this, EventArgs.Empty));
            }

            return;
        }

        if (_player.IsPlaying)
        {
            RaisePositionChanged();
        }
    }

    private void RaisePositionChanged()
    {
        var position = Position;
        Dispatcher.UIThread.Post(() => PositionChanged?.Invoke(this, position));
    }

    private uint HandleFormat(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        var tag = System.Text.Encoding.ASCII.GetBytes(Chroma);
        Marshal.Copy(tag, 0, chroma, tag.Length);

        var stride = (int)(width * 4);
        var pixelHeight = (int)height;
        pitches = (uint)stride;
        lines = height;

        // 尺寸可能随 vout 重配置变化（例如 1088 → 1090），必须按新尺寸重建缓冲，
        // 否则 VLC 会按新行数写入旧大小的缓冲，造成越界写与画面冻结。
        lock (_bufferLock)
        {
            FreeBuffersUnsafe();
            _pixelWidth = (int)width;
            _pixelHeight = pixelHeight;
            _stride = stride;
            AllocateBuffersUnsafe(stride * pixelHeight);
        }

        _hasVideo = true;
        return 1;
    }

    private void HandleCleanup(ref IntPtr opaque)
    {
        lock (_bufferLock)
        {
            FreeBuffersUnsafe();
        }
    }

    private IntPtr HandleLock(IntPtr opaque, IntPtr planes)
    {
        if (_frameBuffers[0] == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var slot = Interlocked.Increment(ref _writeFrameIndex);
        slot = (slot % FrameBufferCount + FrameBufferCount) % FrameBufferCount;
        var buffer = _frameBuffers[slot];
        Marshal.WriteIntPtr(planes, 0, buffer);
        return buffer;
    }

    private void HandleUnlock(IntPtr opaque, IntPtr picture, IntPtr planes)
    {
        var slot = FindSlot(picture);
        if (slot >= 0)
        {
            Interlocked.Exchange(ref _readyFrameIndex, slot);
        }
    }

    private void HandleDisplay(IntPtr opaque, IntPtr picture)
    {
        if (_framePostQueued || _hasVideo is false)
        {
            return;
        }

        _framePostQueued = true;
        Dispatcher.UIThread.Post(PublishFrame, DispatcherPriority.Render);
    }

    private void PublishFrame()
    {
        _framePostQueued = false;

        var slot = Interlocked.Exchange(ref _readyFrameIndex, -1);
        if (slot < 0)
        {
            return;
        }

        lock (_bufferLock)
        {
            var source = _frameBuffers[slot];
            if (source == IntPtr.Zero || _pixelWidth <= 0 || _pixelHeight <= 0 || _stride <= 0)
            {
                return;
            }

            if (_bitmap is null || _bitmap.PixelSize.Width != _pixelWidth || _bitmap.PixelSize.Height != _pixelHeight)
            {
                _bitmap = new WriteableBitmap(
                    new PixelSize(_pixelWidth, _pixelHeight),
                    new Vector(96, 96),
                    PixelFormat.Bgra8888,
                    AlphaFormat.Opaque);
            }

            using (var buffer = _bitmap.Lock())
            {
                unsafe
                {
                    if (buffer.RowBytes == _stride)
                    {
                        Buffer.MemoryCopy(
                            (void*)source,
                            (void*)buffer.Address,
                            _stride * (long)_pixelHeight,
                            _stride * (long)_pixelHeight);
                    }
                    else
                    {
                        var rowBytes = Math.Min(buffer.RowBytes, _stride);
                        for (var row = 0; row < _pixelHeight; row++)
                        {
                            Buffer.MemoryCopy(
                                (void*)(source + row * _stride),
                                (void*)(buffer.Address + row * buffer.RowBytes),
                                rowBytes,
                                rowBytes);
                        }
                    }
                }
            }
        }

        Frame = _bitmap;
        FrameChanged?.Invoke(this, EventArgs.Empty);
    }

    private int FindSlot(IntPtr picture)
    {
        for (var slot = 0; slot < FrameBufferCount; slot++)
        {
            if (_frameBuffers[slot] == picture)
            {
                return slot;
            }
        }

        return -1;
    }

    private void AllocateBuffersUnsafe(int length)
    {
        if (length <= 0)
        {
            return;
        }

        for (var slot = 0; slot < FrameBufferCount; slot++)
        {
            _frameBuffers[slot] = Marshal.AllocHGlobal(length);
        }
    }

    private void FreeBuffersUnsafe()
    {
        _hasVideo = false;
        _readyFrameIndex = -1;
        _writeFrameIndex = -1;

        for (var slot = 0; slot < FrameBufferCount; slot++)
        {
            if (_frameBuffers[slot] != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_frameBuffers[slot]);
                _frameBuffers[slot] = IntPtr.Zero;
            }
        }

        _pixelWidth = 0;
        _pixelHeight = 0;
        _stride = 0;
    }

    private void FreeBuffers()
    {
        lock (_bufferLock)
        {
            FreeBuffersUnsafe();
        }

        Frame = null;
        _bitmap = null;
    }

    private void ReleaseMedia()
    {
        _timer.Stop();
        _frameRefreshActive = false;
        _player?.Stop();
        _player?.Dispose();
        _player = null;
        _media?.Dispose();
        _media = null;
        _duration = TimeSpan.Zero;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string path);
}