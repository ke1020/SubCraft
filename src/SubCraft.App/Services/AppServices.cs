using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using NAudio;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SubCraft.Core;

namespace SubCraft.Services;

/// <summary>应用配置（变更即存，默认值只在此定义一次）。</summary>
public sealed class AppSettings
{
    /// <summary>字幕列表面板宽度，默认 460。</summary>
    public double CuePanelWidth { get; set; } = 420;

    /// <summary>时间轴画布高度，默认 172。</summary>
    public double TimelineHeight { get; set; } = 102;

    /// <summary>时间轴是否折叠。</summary>
    public bool TimelineCollapsed { get; set; }

    /// <summary>搜索框是否展开。</summary>
    public bool SearchOpen { get; set; }

    /// <summary>主题：Dark / Light，默认 Dark。</summary>
    public string Theme { get; set; } = "Dark";

    /// <summary>界面语言：zh-CN / en-US；null 表示跟随版本默认语言。</summary>
    public string? Language { get; set; }

    /// <summary>时间轴拖拽吸附是否开启，默认开启。</summary>
    public bool SnapEnabled { get; set; } = true;

    /// <summary>导入字幕时保留原文换行（关闭则合并为一行），默认开启。</summary>
    public bool PreserveLineBreaks { get; set; } = true;

    /// <summary>播放倍速，默认 1。</summary>
    public double PlaybackSpeed { get; set; } = 1;

    /// <summary>ASS 导出样式设置。</summary>
    public AssStyleSettings AssStyle { get; set; } = new();

    /// <summary>窗口宽度（逻辑像素），默认 1180（与 XAML 初值一致）。</summary>
    public double WindowWidth { get; set; } = 1180;

    /// <summary>窗口高度（逻辑像素），默认 720（与 XAML 初值一致）。</summary>
    public double WindowHeight { get; set; } = 720;

    /// <summary>窗口左上角 X（屏幕像素）；null 表示未设置，使用默认居中。</summary>
    public double? WindowX { get; set; }

    /// <summary>窗口左上角 Y（屏幕像素）；null 表示未设置，使用默认居中。</summary>
    public double? WindowY { get; set; }

    /// <summary>关闭时是否处于最大化。</summary>
    public bool WindowMaximized { get; set; }
}

public interface IAppSettingsStore
{
    /// <summary>当前配置实例（Reset 后会替换为新实例，订阅方须每次读取本属性）。</summary>
    AppSettings Current { get; }

    /// <summary>配置被整体重置后触发；变更即存时不触发。</summary>
    event EventHandler<AppSettings>? Changed;

    void Save();

    /// <summary>全部字段恢复出厂默认（换新实例）并立即落盘，随后通知订阅方。</summary>
    void Reset();
}

public sealed class JsonSettingsStore : IAppSettingsStore
{

    private readonly string _path;

    public JsonSettingsStore(IEditionService edition)
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SubCraft");
        _path = Path.Combine(directory, SettingsFileName(edition.Current.Edition));
        Current = Load(directory);
    }

    /// <summary>
    /// 版本档各自的配置文件：国内版沿用 settings.json，国际版另存一份，
    /// 避免国内版记住的语言、窗口位置等偏好让国际版一启动就不是英文。
    /// </summary>
    private static string SettingsFileName(string edition)
        => string.Equals(edition, "intl", StringComparison.OrdinalIgnoreCase)
            ? "settings.intl.json"
            : "settings.json";

    public AppSettings Current { get; private set; }

    public event EventHandler<AppSettings>? Changed;

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(Current, AppJsonContext.Default.AppSettings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            // 配置写盘失败只影响下次启动，允许静默。
        }
    }

    public void Reset()
    {
        // 换实例而不是逐字段清空：默认值只写在 AppSettings 一处，新增字段不会漏。
        Current = new AppSettings();
        Save();
        Changed?.Invoke(this, Current);
    }

    private AppSettings Load(string directory)
    {
        try
        {
            if (File.Exists(_path))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), AppJsonContext.Default.AppSettings)
                       ?? new AppSettings();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 配置损坏时回落默认值，保证可启动。
        }

        Directory.CreateDirectory(directory);
        return new AppSettings();
    }
}

public interface IThemeService
{
    bool IsDark { get; }

    void Toggle();

    void Apply();
}

public sealed class ThemeService : IThemeService
{
    private readonly IAppSettingsStore _settings;

    public ThemeService(IAppSettingsStore settings) => _settings = settings;

    public bool IsDark => !string.Equals(_settings.Current.Theme, "Light", StringComparison.OrdinalIgnoreCase);

    public void Toggle()
    {
        _settings.Current.Theme = IsDark ? "Light" : "Dark";
        _settings.Save();
        Apply();
    }

    public void Apply()
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        }
    }
}

/// <summary>编辑器的媒体播放抽象；视频帧可选，不支持的格式返回 false 并降级为静音预览。</summary>
public interface IMediaPlayback : IDisposable
{
    bool IsLoaded { get; }

    bool IsPlaying { get; }

    bool HasVideo { get; }

    bool SupportsVideo { get; }

    /// <summary>播放后端自身的故障原因（如 LibVLC 原生库加载失败），供界面提示用；正常时为 null。</summary>
    string? BackendError { get; }

    TimeSpan Duration { get; }

    TimeSpan Position { get; }

    IImage? Frame { get; }

    event EventHandler<TimeSpan>? PositionChanged;

    event EventHandler? PlaybackEnded;

    event EventHandler? FrameChanged;

    Task<bool> LoadAsync(string mediaPath, CancellationToken cancellationToken = default);

    void Play();

    void Pause();

    void Seek(TimeSpan position);
}

public interface IMediaPlaybackFactory
{
    bool IsSupported { get; }

    IMediaPlayback Create();
}

/// <summary>优先使用 Installer 安装的 LibVLC；Windows 无 LibVLC 时回退到 NAudio 纯音频播放。</summary>
public sealed class MediaPlaybackFactory : IMediaPlaybackFactory
{
    public bool IsSupported => LibVlcRuntimeLocator.Resolve() is not null || OperatingSystem.IsWindows();

    public IMediaPlayback Create()
        => LibVlcRuntimeLocator.Resolve() is { } runtime
            ? new LibVlcMediaPlayback(runtime)
            : new AudioPlayback();
}

internal sealed class AudioPlayback : IMediaPlayback
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

    private readonly DispatcherTimer _timer;
    private WaveStream? _reader;
    private IWavePlayer? _output;
    private TimeSpan _outputLatency;
    private bool _disposed;
    private bool _atEnd;
    private int _expectedStops;

    public AudioPlayback()
    {
        _timer = new DispatcherTimer(PollInterval, DispatcherPriority.Background, (_, _) => RaisePositionChanged());
        _timer.Stop();
    }

    public bool IsLoaded => _reader is not null;

    public bool IsPlaying => _output?.PlaybackState == PlaybackState.Playing;

    public bool HasVideo => false;

    public bool SupportsVideo => false;

    public string? BackendError => null;

    public TimeSpan Duration => _reader?.TotalTime ?? TimeSpan.Zero;

    /// <summary>扣除输出缓冲造成的延迟；播放到结尾时直接给总时长，避免差一点导致无法重新从头播放。</summary>
    public TimeSpan Position => _reader is null
        ? TimeSpan.Zero
        : _atEnd
            ? _reader.TotalTime
            : Clamp(_reader.CurrentTime - _outputLatency);

    public IImage? Frame => null;

    public event EventHandler? FrameChanged
    {
        add { }
        remove { }
    }

    public event EventHandler<TimeSpan>? PositionChanged;

    public event EventHandler? PlaybackEnded;

    public Task<bool> LoadAsync(string mediaPath, CancellationToken cancellationToken = default)
    {
        Release();

        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(mediaPath))
        {
            return Task.FromResult(false);
        }

        try
        {
            var reader = OpenReader(mediaPath);
            var output = CreateOutput(reader);
            output.PlaybackStopped += OnPlaybackStopped;
            _reader = reader;
            _output = output;
            return Task.FromResult(true);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException
                                       or UnauthorizedAccessException or MmException or COMException
                                       or ArgumentException or InvalidProgramException or TypeLoadException
                                       or MissingMethodException)
        {
            Release();
            return Task.FromResult(false);
        }
    }

    /// <summary>
    /// NativeAOT 下 NAudio 的三种输出都不可用：WasapiOut 依赖 COM 协类激活（InvalidProgramException），
    /// WaveOutEvent / WaveOut 的 ref 结构体编组拿不到 waveOutPrepareHeader 回写的 dwFlags，
    /// DirectSoundOut 缺 COM 包装器；因此 AOT 发布改用自维护 WAVEHDR 的 winmm 输出。
    /// </summary>
    private IWavePlayer CreateOutput(WaveStream reader)
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            var waveOut = new WinMmWaveOut(100, 3);
            waveOut.Init(reader);
            _outputLatency = TimeSpan.FromMilliseconds(waveOut.LatencyMilliseconds);
            return waveOut;
        }

        var wasapi = new WasapiOut(AudioClientShareMode.Shared, 60);
        wasapi.Init(reader);
        _outputLatency = TimeSpan.FromMilliseconds(30);
        return wasapi;
    }

    public void Play()
    {
        if (_output is null || _disposed)
        {
            return;
        }

        _atEnd = false;
        _output.Play();
        _timer.Start();
    }

    public void Pause()
    {
        _output?.Pause();
        _timer.Stop();
        RaisePositionChanged();
    }

    public void Seek(TimeSpan position)
    {
        if (_reader is null || _output is null)
        {
            return;
        }

        var wasPlaying = _output.PlaybackState == PlaybackState.Playing;
        _atEnd = false;
        if (_output.PlaybackState != PlaybackState.Stopped)
        {
            _expectedStops++;
            try
            {
                _output.Stop();
            }
            catch (Exception ex) when (ex is MmException or COMException or InvalidOperationException
                                           or ObjectDisposedException)
            {
                _expectedStops--;
            }
        }

        _reader.CurrentTime = Clamp(position);
        if (wasPlaying)
        {
            _output.Play();
            _timer.Start();
        }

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
        Release();
    }

    private static WaveStream OpenReader(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".mp4" or ".m4a" or ".mov" or ".aac")
        {
            return new MediaFoundationReader(path);
        }

        try
        {
            return new AudioFileReader(path);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException)
        {
            return new MediaFoundationReader(path);
        }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (_expectedStops > 0)
        {
            _expectedStops--;
            return;
        }

        _timer.Stop();
        _atEnd = e.Exception is null;
        RaisePositionChanged();
        if (e.Exception is null)
        {
            Dispatcher.UIThread.Post(() => PlaybackEnded?.Invoke(this, EventArgs.Empty));
        }
    }

    private void RaisePositionChanged()
    {
        var position = Position;
        Dispatcher.UIThread.Post(() => PositionChanged?.Invoke(this, position));
    }

    private TimeSpan Clamp(TimeSpan value)
    {
        if (value < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        return _reader is { } reader && reader.TotalTime > TimeSpan.Zero && value > reader.TotalTime
            ? reader.TotalTime
            : value;
    }

    private void Release()
    {
        if (_output is not null)
        {
            _output.PlaybackStopped -= OnPlaybackStopped;
            try
            {
                _output.Stop();
            }
            catch (Exception ex) when (ex is MmException or COMException or InvalidOperationException
                                           or ObjectDisposedException)
            {
                // 设备已被移除时停止失败，直接释放。
            }

            _output.Dispose();
            _output = null;
        }

        _reader?.Dispose();
        _reader = null;
        _atEnd = false;
    }
}

public interface IFileDialogService
{
    Task<string?> PickSubtitleAsync();

    Task<string?> PickMediaAsync();

    Task<string?> PickSaveSubtitleAsync(string suggestedName, SubtitleFormat format);
}

public sealed class FileDialogService : IFileDialogService
{
    private readonly ILocalizationService _localization;

    public FileDialogService(ILocalizationService localization) => _localization = localization;

    private static Window? Owner
        => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    public async Task<string?> PickSubtitleAsync()
    {
        if (Owner is not { } owner)
        {
            return null;
        }

        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _localization.Get("Dialog.OpenSubtitle"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(_localization.Get("Dialog.SubtitleFiles"))
                {
                    Patterns = ["*.srt", "*.vtt", "*.ass", "*.ssa", "*.txt"]
                }
            ]
        });

        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    /// <summary>可选媒体后缀（解码能力由 LibVLC 提供）。</summary>
    private static readonly string[] MediaPatterns =
    [
        "*.mp4", "*.mkv", "*.mov", "*.avi", "*.webm", "*.mp3", "*.wav",
        "*.m4a", "*.aac", "*.flac", "*.ogg"
    ];

    public async Task<string?> PickMediaAsync()
    {
        if (Owner is not { } owner)
        {
            return null;
        }

        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _localization.Get("Dialog.LoadMedia"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(_localization.Get("Dialog.MediaFiles"))
                {
                    Patterns = MediaPatterns
                }
            ]
        });

        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickSaveSubtitleAsync(string suggestedName, SubtitleFormat format)
    {
        if (Owner is not { } owner)
        {
            return null;
        }

        var extension = SubtitleFormats.Extension(format);
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = _localization.Get("Dialog.SaveSubtitle"),
            SuggestedFileName = suggestedName + extension,
            DefaultExtension = extension.TrimStart('.'),
            ShowOverwritePrompt = true,
            FileTypeChoices =
            [
                new FilePickerFileType(format switch
                {
                    SubtitleFormat.Ass => "ASS 字幕",
                    SubtitleFormat.Vtt => "WebVTT 字幕",
                    _ => "SRT 字幕"
                })
                {
                    Patterns = ["*" + extension]
                }
            ]
        });

        return file?.TryGetLocalPath();
    }
}