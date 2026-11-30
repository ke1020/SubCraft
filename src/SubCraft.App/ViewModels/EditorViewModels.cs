using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SubCraft.Core;
using SubCraft.Services;

namespace SubCraft.ViewModels;

public abstract class ViewModelBase : ObservableObject
{
}

/// <summary>字幕列表中的一条：时间以文本编辑，时间轴拖拽后回写文本。</summary>
public sealed partial class SubtitleCueItemViewModel : ViewModelBase
{
    private readonly Action _dirty;
    private readonly Action<SubtitleCueItemViewModel> _seek;
    private readonly Action<SubtitleCueItemViewModel> _remove;
    private readonly Action<SubtitleCueItemViewModel> _timesChanged;
    private readonly Action<SubtitleCueItemViewModel> _textChanged;
    private bool _applyingTimes;

    public SubtitleCueItemViewModel(
        int id,
        double start,
        double end,
        string text,
        Action dirty,
        Action<SubtitleCueItemViewModel> seek,
        Action<SubtitleCueItemViewModel> remove,
        Action<SubtitleCueItemViewModel> timesChanged,
        Action<SubtitleCueItemViewModel> textChanged)
    {
        Id = id;
        _dirty = dirty;
        _seek = seek;
        _remove = remove;
        _timesChanged = timesChanged;
        _textChanged = textChanged;

        var clampedStart = Math.Max(0, start);
        var clampedEnd = Math.Max(clampedStart + 0.1, end);
        Start = TimeSpan.FromSeconds(clampedStart);
        End = TimeSpan.FromSeconds(clampedEnd);
        _startText = SubtitleTime.Format(Start);
        _endText = SubtitleTime.Format(End);
        _text = text;
        _hasValidTimes = End > Start;
    }

    public int Id { get; }

    [ObservableProperty]
    private int _index;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeRangeText))]
    private string _startText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeRangeText))]
    private string _endText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewText))]
    private string _text = string.Empty;

    [ObservableProperty]
    private bool _hasValidTimes = true;

    public TimeSpan Start { get; private set; }

    public TimeSpan End { get; private set; }

    public double StartSeconds => Start.TotalSeconds;

    public double EndSeconds => End.TotalSeconds;

    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;

    public string TimeRangeText => $"{SubtitleTime.Format(Start)} → {SubtitleTime.Format(End)}";

    public string PreviewText => Text.Replace('\n', ' ').Trim();

    public void SetTimes(double startSeconds, double endSeconds)
    {
        var start = Math.Max(0, startSeconds);
        var end = Math.Max(start + 0.1, endSeconds);

        Start = TimeSpan.FromSeconds(start);
        End = TimeSpan.FromSeconds(end);

        _applyingTimes = true;
        try
        {
            StartText = SubtitleTime.Format(Start);
            EndText = SubtitleTime.Format(End);
        }
        finally
        {
            _applyingTimes = false;
        }

        HasValidTimes = true;
        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(TimeRangeText));
        _dirty();
        _timesChanged(this);
    }

    partial void OnStartTextChanged(string value) => ParseTimes();

    partial void OnEndTextChanged(string value) => ParseTimes();

    partial void OnTextChanged(string value)
    {
        _dirty();
        _textChanged(this);
    }

    [RelayCommand]
    private void Seek() => _seek(this);

    [RelayCommand]
    private void Delete() => _remove(this);

    private void ParseTimes()
    {
        if (_applyingTimes)
        {
            return;
        }

        var hasStart = SubtitleTime.TryParse(StartText, out var start);
        var hasEnd = SubtitleTime.TryParse(EndText, out var end);

        if (hasStart)
        {
            Start = start;
        }

        if (hasEnd)
        {
            End = end;
        }

        HasValidTimes = hasStart && hasEnd && End > Start;
        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(TimeRangeText));
        _dirty();
        _timesChanged(this);
    }
}

public sealed record SpeedOption(double Rate, string Label);

public sealed record AssSchemeOption(SubtitleColorScheme Scheme, string Display)
{
    public string PrimaryColor => Scheme.PrimaryColor;

    public string OutlineColor => Scheme.OutlineColor;

    public Avalonia.Media.IBrush PrimaryBrush => Avalonia.Media.Brush.Parse(Scheme.PrimaryColor);

    public Avalonia.Media.IBrush OutlineBrush => Avalonia.Media.Brush.Parse(Scheme.OutlineColor);
}

public sealed record AssAlignmentOption(SubtitleAlignment Value, string Code, string Display);

public sealed partial class SubtitleEditorViewModel : ViewModelBase, IDisposable
{
    private const double MaxZoom = 80;
    private const double DefaultCuePanelWidth = 460;
    private const double MinCuePanelWidth = 300;
    private const double MaxCuePanelWidth = 720;
    private const double DefaultTimelineHeight = 172;
    private const double MinTimelineHeight = 72;
    private const double MaxTimelineHeight = 320;
    private const double TimelineChromeHeight = 58;
    private const double SearchPanelOpenHeight = 48;
    private const double SplitterHeight = 12;
    private const int MaxUndoDepth = 60;

    private readonly IFileDialogService _files;
    private readonly IAppSettingsStore _settings;
    private readonly IThemeService _theme;
    private readonly ILocalizationService _localization;
    private readonly IEditionService _edition;
    private readonly IUpdateService _updates;
    private readonly ILinkLauncher _links;
    private readonly IMediaPlayback? _audio;
    private readonly List<SubtitleCueItemViewModel> _allCues = [];
    private readonly List<EditorSnapshot> _undoStack = [];
    private readonly List<EditorSnapshot> _redoStack = [];

    private string _filePath = string.Empty;
    private int _nextCueId = 1;
    private bool _suppressSelectSeek;
    private int _timelineDragId;
    private bool _scrubbing;
    private bool _suppressAudioPosition;
    private bool _resumeAfterScrub;
    private bool _suppressSettingsWrites;
    private EditorSnapshot? _pendingTextSnapshot;

    public SubtitleEditorViewModel(
        IFileDialogService files,
        IAppSettingsStore settings,
        IThemeService theme,
        IMediaPlaybackFactory mediaFactory,
        ILocalizationService localization,
        IEditionService edition,
        IUpdateService updates,
        ILinkLauncher links)
    {
        _files = files;
        _settings = settings;
        _theme = theme;
        _localization = localization;
        _edition = edition;
        _updates = updates;
        _links = links;

        Speeds =
        [
            new SpeedOption(0.5, "0.5×"), new SpeedOption(0.75, "0.75×"), new SpeedOption(1, "1×"),
            new SpeedOption(1.25, "1.25×"), new SpeedOption(1.5, "1.5×"), new SpeedOption(2, "2×")
        ];

        _selectedSpeed = Speeds[2];

        RefreshAssOptions();

        _suppressSettingsWrites = true;
        try
        {
            ApplyFromSettings(settings.Current);
        }
        finally
        {
            _suppressSettingsWrites = false;
        }

        settings.Changed += OnSettingsChanged;

        if (mediaFactory.IsSupported)
        {
            _audio = mediaFactory.Create();
            _audio.PositionChanged += OnAudioPositionChanged;
            _audio.PlaybackEnded += OnAudioPlaybackEnded;
            _audio.FrameChanged += OnMediaFrameChanged;
        }

        UpdateLayoutMetrics();
        UpdateDuration();
        TimelineViewSpan = Duration;
        RefreshVisibleCues();

        FileName = _localization.Get("App.Untitled");
        _localization.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>把设置实例回填到所有绑定字段；调用方负责置 _suppressSettingsWrites。</summary>
    private void ApplyFromSettings(AppSettings settings)
    {
        CuePanelWidth = Math.Clamp(settings.CuePanelWidth, MinCuePanelWidth, MaxCuePanelWidth);
        TimelineHeight = Math.Clamp(settings.TimelineHeight, MinTimelineHeight, MaxTimelineHeight);
        IsTimelineCollapsed = settings.TimelineCollapsed;
        IsSearchOpen = settings.SearchOpen;
        SnapEnabled = settings.SnapEnabled;
        PreserveLineBreaks = settings.PreserveLineBreaks;
        PlaybackSpeed = settings.PlaybackSpeed;
        SelectedSpeed = Speeds.FirstOrDefault(option => Math.Abs(option.Rate - PlaybackSpeed) < 0.001) ?? Speeds[2];

        var language = _localization.Options.FirstOrDefault(option => option.Code == settings.Language);
        SelectedLanguage = language ?? _localization.Options.First(option => option.Code == _localization.Language);

        ApplyAssStyle(settings.AssStyle);
    }

    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (value is null)
        {
            return;
        }

        _localization.Apply(value.Code);
        if (_suppressSettingsWrites)
        {
            return;
        }

        _settings.Current.Language = value.Code;
        _settings.Save();
    }

    public IReadOnlyList<string> AssFonts => _assFonts ??= AssStyleSettings.GetInstalledFonts();

    private IReadOnlyList<string>? _assFonts;

    public ObservableCollection<AssSchemeOption> AssSchemeOptions { get; } = [];

    public ObservableCollection<AssAlignmentOption> AssAlignmentOptions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewStyle))]
    private string _selectedAssFont = AssStyleSettings.DefaultFonts[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewStyle))]
    private int _assFontSize = SubtitleStyle.DefaultFontSize;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewStyle))]
    private bool _assBold;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewStyle))]
    private AssSchemeOption? _selectedAssScheme;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewStyle))]
    private double _assOutlineWidth = SubtitleStyle.DefaultOutlineWidth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewStyle))]
    private double _assShadow = SubtitleStyle.DefaultShadow;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewStyle))]
    private int _assMarginVertical = SubtitleStyle.DefaultMarginVertical;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewStyle))]
    private AssAlignmentOption? _selectedAssAlignment;

    /// <summary>画面区字幕预览样式：与 ASS 导出的样式同源（方案会覆盖主色/描边色/阴影）。</summary>
    public SubtitleStyle PreviewStyle
    {
        get
        {
            var style = new SubtitleStyle
            {
                FontName = SelectedAssFont,
                FontSize = AssFontSize,
                Bold = AssBold,
                OutlineWidth = AssOutlineWidth,
                Shadow = AssShadow,
                MarginVertical = AssMarginVertical,
                Alignment = SelectedAssAlignment?.Value ?? SubtitleAlignment.Bottom
            };

            return (SelectedAssScheme?.Scheme ?? SubtitleColorSchemes.Default).ApplyTo(style);
        }
    }

    partial void OnSelectedAssFontChanged(string value)
    {
        AssFontQuery = value;
        SaveAssStyle(style => style.FontName = value);
    }

    /// <summary>字体搜索框中的输入（仅用于过滤，不直接作为字体名）。</summary>
    [ObservableProperty]
    private string _assFontQuery = string.Empty;

    /// <summary>按输入过滤后的字体候选（字体搜索框的下拉列表）。</summary>
    public ObservableCollection<string> AssFontMatches { get; } = [];

    partial void OnAssFontQueryChanged(string value) => RefreshAssFontMatches();

    /// <summary>按当前输入刷新候选字体；空输入时列出全部字体。</summary>
    public void RefreshAssFontMatches()
    {
        AssFontMatches.Clear();
        var query = AssFontQuery?.Trim() ?? string.Empty;
        foreach (var font in AssFonts)
        {
            if (query.Length == 0 || font.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                AssFontMatches.Add(font);
            }
        }
    }

    /// <summary>列出全部字体（下拉按钮点开时用，忽略当前输入）。</summary>
    public void ShowAllAssFonts()
    {
        AssFontMatches.Clear();
        foreach (var font in AssFonts)
        {
            AssFontMatches.Add(font);
        }
    }

    partial void OnAssFontSizeChanged(int value) => SaveAssStyle(style => style.FontSize = value);

    partial void OnAssBoldChanged(bool value) => SaveAssStyle(style => style.Bold = value);

    partial void OnSelectedAssSchemeChanged(AssSchemeOption? value)
    {
        if (value is not null)
        {
            SaveAssStyle(style => style.ColorSchemeId = value.Scheme.Id);
        }
    }

    partial void OnAssOutlineWidthChanged(double value) => SaveAssStyle(style => style.OutlineWidth = value);

    partial void OnAssShadowChanged(double value) => SaveAssStyle(style => style.Shadow = value);

    partial void OnAssMarginVerticalChanged(int value) => SaveAssStyle(style => style.MarginVertical = value);

    partial void OnSelectedAssAlignmentChanged(AssAlignmentOption? value)
    {
        if (value is not null)
        {
            SaveAssStyle(style => style.Alignment = value.Code);
        }
    }

    private void SaveAssStyle(Action<AssStyleSettings> apply)
    {
        if (_suppressSettingsWrites)
        {
            return;
        }

        apply(_settings.Current.AssStyle);
        _settings.Save();
    }

    private void RefreshAssOptions()
    {
        var schemeId = SelectedAssScheme?.Scheme.Id ?? _settings.Current.AssStyle.ColorSchemeId;
        var alignmentCode = SelectedAssAlignment?.Code ?? _settings.Current.AssStyle.Alignment;

        var previous = _suppressSettingsWrites;
        _suppressSettingsWrites = true;
        try
        {
            AssSchemeOptions.Clear();
            foreach (var scheme in SubtitleColorSchemes.All)
            {
                AssSchemeOptions.Add(new AssSchemeOption(scheme, _localization.Get("Ass.Scheme." + scheme.Id)));
            }

            AssAlignmentOptions.Clear();
            AssAlignmentOptions.Add(new AssAlignmentOption(
                SubtitleAlignment.Bottom, nameof(SubtitleAlignment.Bottom), _localization.Get("Ass.Align.Bottom")));
            AssAlignmentOptions.Add(new AssAlignmentOption(
                SubtitleAlignment.Middle, nameof(SubtitleAlignment.Middle), _localization.Get("Ass.Align.Middle")));
            AssAlignmentOptions.Add(new AssAlignmentOption(
                SubtitleAlignment.Top, nameof(SubtitleAlignment.Top), _localization.Get("Ass.Align.Top")));

            SelectedAssScheme = AssSchemeOptions.FirstOrDefault(option => option.Scheme.Id == schemeId)
                                ?? AssSchemeOptions[0];
            SelectedAssAlignment = AssAlignmentOptions.FirstOrDefault(option => option.Code == alignmentCode)
                                   ?? AssAlignmentOptions[0];
        }
        finally
        {
            _suppressSettingsWrites = previous;
        }
    }

    private void ApplyAssStyle(AssStyleSettings ass)
    {
        var previous = _suppressSettingsWrites;
        _suppressSettingsWrites = true;
        try
        {
            SelectedAssFont = ResolveAssFont(ass.FontName);
            AssFontQuery = SelectedAssFont;
            AssFontSize = ass.FontSize;
            AssBold = ass.Bold;
            SelectedAssScheme = AssSchemeOptions.FirstOrDefault(option => option.Scheme.Id == ass.ColorSchemeId)
                                ?? AssSchemeOptions[0];
            AssOutlineWidth = ass.OutlineWidth;
            AssShadow = ass.Shadow;
            AssMarginVertical = ass.MarginVertical;
            SelectedAssAlignment = AssAlignmentOptions.FirstOrDefault(option => option.Code == ass.Alignment)
                                   ?? AssAlignmentOptions[0];
        }
        finally
        {
            _suppressSettingsWrites = previous;
        }
    }

    [RelayCommand]
    private void ResetAssStyle()
    {
        var defaults = new AssStyleSettings();
        ApplyAssStyle(defaults);
        _settings.Current.AssStyle = defaults;
        _settings.Save();
    }

    /// <summary>把保存的字体名匹配到系统已安装字体；找不到时回退到平台默认字体。</summary>
    private string ResolveAssFont(string? fontName)
    {
        if (!string.IsNullOrWhiteSpace(fontName))
        {
            foreach (var candidate in AssStyleSettings.GetFontAliases(fontName).Prepend(fontName))
            {
                var match = AssFonts.FirstOrDefault(name =>
                    string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    return match;
                }
            }
        }

        foreach (var fallback in new[] { SubtitleStyle.DefaultFontName, AssStyleSettings.GetSystemDefaultFontName() })
        {
            var match = AssFonts.FirstOrDefault(name =>
                string.Equals(name, fallback, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return AssFonts[0];
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        _suppressSettingsWrites = true;
        try
        {
            ApplyFromSettings(settings);
        }
        finally
        {
            _suppressSettingsWrites = false;
        }

        UpdateLayoutMetrics();
        _theme.Apply();
        OnPropertyChanged(nameof(IsDarkTheme));
        SettingsStatus = _localization.Get("Settings.ResetDone");
    }

    public ObservableCollection<SubtitleCueItemViewModel> Cues { get; } = [];

    public IReadOnlyList<SpeedOption> Speeds { get; }

    public IReadOnlyList<LanguageOption> LanguageOptions => _localization.Options;

    public string Language => _localization.Language;

    [ObservableProperty]
    private LanguageOption? _selectedLanguage;

    [ObservableProperty]
    private SpeedOption _selectedSpeed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private string _fileName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool _isDirty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAudioPlaceholderVisible))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    private bool _hasMedia;

    [ObservableProperty]
    private string _mediaName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAudioPlaceholderVisible))]
    private bool _isAudioLoaded;

    [ObservableProperty]
    private bool _isAudioLoading;

    [ObservableProperty]
    private bool _isDragOver;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    [NotifyPropertyChangedFor(nameof(CurrentSubtitleText))]
    private double _position;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    [NotifyPropertyChangedFor(nameof(ZoomText))]
    private double _duration = 20;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private double _playbackSpeed = 1;

    [ObservableProperty]
    private bool _snapEnabled = true;

    /// <summary>导入字幕时保留原文换行；关闭后多行字幕会合并为一行。</summary>
    [ObservableProperty]
    private bool _preserveLineBreaks = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimelineAreaHeight))]
    [NotifyPropertyChangedFor(nameof(TimelineSplitterHeight))]
    private bool _isTimelineCollapsed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimelineAreaHeight))]
    private double _timelineHeight = DefaultTimelineHeight;

    [ObservableProperty]
    private double _timelineAreaHeight;

    [ObservableProperty]
    private double _timelineSplitterHeight = SplitterHeight;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SearchPanelHeight))]
    private bool _isSearchOpen;

    [ObservableProperty]
    private double _searchPanelHeight;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SearchToggleTip))]
    private SubtitleCueItemViewModel? _selectedCue;

    [ObservableProperty]
    private double _cuePanelWidth = DefaultCuePanelWidth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomText))]
    private double _timelineViewStart;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomText))]
    private double _timelineViewSpan = 20;

    [ObservableProperty]
    private IReadOnlyList<TimelineCueSnapshot> _timelineCues = [];

    [ObservableProperty]
    private bool _isResetConfirmPending;

    [ObservableProperty]
    private string _settingsStatus = string.Empty;

    public string WindowTitle => $"{FileName}{(IsDirty ? " *" : string.Empty)} - SubCraft";

    /// <summary>可播放时长上限：已载入媒体时不超过媒体真实时长，避免 seek 越界导致播放异常。</summary>
    public double PlaybackDuration =>
        _audio is { IsLoaded: true } && _audio.Duration > TimeSpan.Zero
            ? Math.Min(Duration, _audio.Duration.TotalSeconds)
            : Duration;

    public string PositionText => $"{SubtitleTime.Format(Position)} / {SubtitleTime.Format(Duration)}";

    public string CurrentSubtitleText => string.Join(
        '\n',
        _allCues.Where(cue => Position >= cue.StartSeconds && Position < cue.EndSeconds)
            .Select(cue => cue.Text)
            .Where(text => !string.IsNullOrWhiteSpace(text)));

    public string ZoomText
    {
        get
        {
            var zoom = TimelineViewSpan > 0.0001 ? Duration / TimelineViewSpan : 1;
            return zoom >= 9.95
                ? string.Create(CultureInfo.InvariantCulture, $"{Math.Round(zoom)}×")
                : string.Create(CultureInfo.InvariantCulture, $"{zoom:0.0}×");
        }
    }

    /// <summary>缩放轴（0 全览，100 最大放大），对数映射到可见时间跨度。</summary>
    public double ZoomPercent
    {
        get
        {
            var spanMax = Math.Max(0.25, Duration);
            var spanMin = Math.Max(0.25, Duration / MaxZoom);
            if (spanMax <= spanMin)
            {
                return 0;
            }

            var span = Math.Clamp(TimelineViewSpan, spanMin, spanMax);
            var ratio = Math.Log(span / spanMax) / Math.Log(spanMin / spanMax);
            return Math.Clamp(ratio * 100, 0, 100);
        }
        set
        {
            var spanMax = Math.Max(0.25, Duration);
            var spanMin = Math.Max(0.25, Duration / MaxZoom);
            var ratio = Math.Clamp(value / 100, 0, 1);
            var span = spanMax * Math.Pow(spanMin / spanMax, ratio);
            SetZoom(span);
            OnPropertyChanged();
        }
    }

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasCues => _allCues.Count > 0;

    public bool ShowEmptyState => !HasMedia && _allCues.Count == 0;

    public string EmptyStateHint => _localization.Get(BuildFeatures.HasVideo ? "Empty.DropMedia" : "Empty.DropAudio");

    public Avalonia.Media.IImage? VideoFrame => _audio?.Frame;

    public int VideoFrameVersion { get; private set; }

    public bool IsVideoBackendAvailable => _audio?.SupportsVideo ?? false;


    public bool IsAudioPlaceholderVisible => HasMedia && !(_audio?.HasVideo ?? false);

    public bool HasAudio => IsAudioLoaded;

    public int TotalCueCount => _allCues.Count;

    public string CueCountText => string.IsNullOrEmpty(SearchQuery)
        ? TotalCueCount.ToString(CultureInfo.InvariantCulture)
        : $"{Cues.Count}/{TotalCueCount}";

    public string SearchToggleTip => _localization.Get(IsSearchOpen ? "Search.HideTip" : "Search.ShowTip");

    public bool IsDarkTheme
    {
        get => _theme.IsDark;
        set
        {
            if (value == _theme.IsDark)
            {
                return;
            }

            _theme.Toggle();
            OnPropertyChanged();
        }
    }

    public bool CanUndo => _undoStack.Count > 0;

    public bool CanRedo => _redoStack.Count > 0;

    [RelayCommand]
    private async Task OpenAsync()
    {
        var path = await _files.PickSubtitleAsync();
        if (path is not null)
        {
            await LoadAsync(path);
        }
    }

    [RelayCommand]
    private async Task OpenMediaAsync()
    {
        var path = await _files.PickMediaAsync();
        if (path is not null)
        {
            await LoadMediaAsync(path);
        }
    }

    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".mov", ".avi", ".webm",
        ".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg"
    };

    private static bool IsMediaFile(string path)
        => MediaExtensions.Contains(Path.GetExtension(path));

    /// <summary>拖入的文件里是否至少有一个可以载入（字幕或媒体）。</summary>
    public bool CanAcceptDrop(IReadOnlyList<string> paths)
        => paths.Any(path => SubtitleFormats.Supports(path) || IsMediaFile(path));

    /// <summary>处理拖入窗口的文件：字幕载入到列表，媒体载入到播放器。</summary>
    public async Task HandleDroppedFilesAsync(IReadOnlyList<string> paths)
    {
        var subtitle = paths.FirstOrDefault(path => SubtitleFormats.Supports(path));
        var media = paths.FirstOrDefault(IsMediaFile);

        if (subtitle is not null)
        {
            await LoadAsync(subtitle);
        }

        if (media is not null)
        {
            await LoadMediaAsync(media);
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (string.IsNullOrEmpty(_filePath))
        {
            await SaveAsAsync(SubtitleFormats.FromExtension(FileName).ToString());
            return;
        }

        await SaveToAsync(_filePath);
    }

    [RelayCommand]
    private async Task SaveAsAsync(string formatName)
    {
        var format = formatName switch
        {
            "Ass" => SubtitleFormat.Ass,
            "Vtt" => SubtitleFormat.Vtt,
            _ => SubtitleFormat.Srt
        };

        var baseName = string.IsNullOrWhiteSpace(FileName)
            ? "subtitle"
            : Path.GetFileNameWithoutExtension(FileName);
        var path = await _files.PickSaveSubtitleAsync(baseName, format);
        if (path is not null)
        {
            await SaveToAsync(path, format);
        }
    }

    [RelayCommand]
    private void AddCue()
    {
        PushUndo();
        var start = Math.Max(0, Position);
        var end = Math.Min(start + 2, Math.Max(start + 0.2, Duration));
        var cue = CreateCue(_nextCueId++, start, end, string.Empty);

        var index = _allCues.FindIndex(item => item.StartSeconds > start);
        _allCues.Insert(index < 0 ? _allCues.Count : index, cue);
        SetSelectedCue(cue);
        RefreshVisibleCues();
        UpdateDuration();
        MarkDirty();
    }

    [RelayCommand(CanExecute = nameof(CanDeleteSelectedCue))]
    private void DeleteSelectedCue()
    {
        if (SelectedCue is not null)
        {
            RemoveCue(SelectedCue);
        }
    }

    private bool CanDeleteSelectedCue() => SelectedCue is not null;

    [RelayCommand]
    private void TogglePlay()
    {
        if (IsPlaying)
        {
            Pause();
        }
        else
        {
            Play();
        }
    }

    [RelayCommand]
    private void ToggleTimeline()
    {
        IsTimelineCollapsed = !IsTimelineCollapsed;
        UpdateLayoutMetrics();
        _settings.Current.TimelineCollapsed = IsTimelineCollapsed;
        _settings.Save();
    }

    [RelayCommand]
    private void ToggleSearch()
    {
        IsSearchOpen = !IsSearchOpen;
    }

    [RelayCommand]
    private void ClearSearch()
    {
        SearchQuery = string.Empty;
    }

    [RelayCommand]
    private void ToggleSnap()
    {
        SnapEnabled = !SnapEnabled;
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        _theme.Toggle();
        OnPropertyChanged(nameof(IsDarkTheme));
    }

    public string AppVersionText => string.Format(_localization.Get("About.Version"), _edition.Current.Version);

    public string WebsiteUrl => _edition.Current.Website;

    public string GitHubUrl => _edition.Current.GitHub;

    public string GiteeUrl => _edition.Current.Gitee;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdateStatus))]
    private string _updateStatus = string.Empty;

    [ObservableProperty]
    private bool _isCheckingUpdate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate))]
    private string? _updateDownloadUrl;

    public bool HasUpdate => !string.IsNullOrWhiteSpace(UpdateDownloadUrl);

    public bool HasUpdateStatus => !string.IsNullOrWhiteSpace(UpdateStatus);

    [RelayCommand]
    private async Task CheckUpdateAsync()
    {
        if (IsCheckingUpdate)
        {
            return;
        }

        IsCheckingUpdate = true;
        UpdateStatus = _localization.Get("About.Checking");
        try
        {
            var result = await _updates.CheckAsync();
            if (!result.Succeeded)
            {
                UpdateStatus = _localization.Get("About.UpdateFailed");
                UpdateDownloadUrl = null;
            }
            else if (result.HasUpdate)
            {
                UpdateStatus = string.Format(_localization.Get("About.UpdateAvailable"), result.LatestVersion);
                UpdateDownloadUrl = result.DownloadUrl;
            }
            else
            {
                UpdateStatus = _localization.Get("About.UpToDate");
                UpdateDownloadUrl = null;
            }
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    [RelayCommand]
    private async Task OpenLinkAsync(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            await _links.OpenAsync(url);
        }
    }

    [RelayCommand]
    private async Task OpenDownloadAsync()
    {
        if (UpdateDownloadUrl is { } url)
        {
            await _links.OpenAsync(url);
        }
    }

    [RelayCommand]
    private void RequestResetSettings() => IsResetConfirmPending = true;

    [RelayCommand]
    private void CancelResetSettings() => IsResetConfirmPending = false;

    [RelayCommand]
    private void ResetSettings()
    {
        IsResetConfirmPending = false;
        _settings.Reset();
    }

    [RelayCommand]
    private void ZoomIn() => SetZoom(TimelineViewSpan / 1.6);

    [RelayCommand]
    private void ZoomOut() => SetZoom(TimelineViewSpan * 1.6);

    [RelayCommand]
    private void FitAll()
    {
        TimelineViewStart = 0;
        TimelineViewSpan = Duration;
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (_undoStack.Count == 0)
        {
            return;
        }

        _redoStack.Add(CaptureSnapshot());
        var snapshot = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        ApplySnapshot(snapshot);
        MarkDirty();
        NotifyHistoryChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        if (_redoStack.Count == 0)
        {
            return;
        }

        _undoStack.Add(CaptureSnapshot());
        var snapshot = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        ApplySnapshot(snapshot);
        MarkDirty();
        NotifyHistoryChanged();
    }

    public async Task LoadAsync(string path)
    {
        try
        {
            IsBusy = true;
            var cues = await SubtitleDocument.ReadAsync(path, PreserveLineBreaks);
            _allCues.Clear();
            _nextCueId = 1;
            foreach (var cue in cues)
            {
                _allCues.Add(CreateCue(_nextCueId++, cue.Start.TotalSeconds, cue.End.TotalSeconds, cue.Text));
            }

            _filePath = path;
            FileName = Path.GetFileName(path);
            IsDirty = false;
            SelectedCue = _allCues.FirstOrDefault();
            _undoStack.Clear();
            _redoStack.Clear();
            NotifyHistoryChanged();
            RefreshVisibleCues();
            UpdateDuration();
            Position = 0;
            FitAll();
            ErrorMessage = string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorMessage = string.Format(_localization.Get("Error.OpenSubtitle"), ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LoadMediaAsync(string path)
    {
        HasMedia = true;
        MediaName = Path.GetFileName(path);
        IsAudioLoaded = false;
        IsAudioLoading = true;
        try
        {
            if (_audio is not null)
            {
                IsAudioLoaded = await _audio.LoadAsync(path);
            }

            if (!IsAudioLoaded)
            {
                ErrorMessage = _localization.Get("Error.DecodeAudio");
            }
            else if (BuildFeatures.HasVideo && !IsVideoBackendAvailable)
            {
                ErrorMessage = _localization.Get("Error.NoVideoBackend");
            }
            else
            {
                ErrorMessage = string.Empty;
            }
        }
        finally
        {
            IsAudioLoading = false;
        }

        UpdateDuration();
        Position = 0;
        OnPropertyChanged(nameof(IsAudioPlaceholderVisible));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    public void Seek(double seconds)
    {
        _suppressAudioPosition = false;
        Position = Math.Clamp(seconds, 0, PlaybackDuration);
        _audio?.Seek(TimeSpan.FromSeconds(Position));
    }

    public void SelectCue(int id)
    {
        var cue = _allCues.FirstOrDefault(item => item.Id == id);
        if (cue is not null && Cues.Contains(cue))
        {
            SetSelectedCue(cue);
            Seek(cue.StartSeconds);
        }
    }

    public void AdjustCue(int id, int mode, double start, double end)
    {
        var cue = _allCues.FirstOrDefault(item => item.Id == id);
        if (cue is null)
        {
            return;
        }

        if (_timelineDragId != id)
        {
            PushUndo();
            _timelineDragId = id;
        }

        cue.SetTimes(start, end);
        RefreshTimelineCues();
        MarkDirty();
    }

    public void CommitTimelineEdit()
    {
        _timelineDragId = 0;
    }

    public void NudgeCue(int id, int mode, double delta)
    {
        var cue = _allCues.FirstOrDefault(item => item.Id == id);
        if (cue is null)
        {
            return;
        }

        PushUndo();
        var length = Math.Max(0.1, cue.EndSeconds - cue.StartSeconds);
        var start = cue.StartSeconds;
        var end = cue.EndSeconds;
        if (mode == 1)
        {
            start = Math.Clamp(start + delta, 0, end - 0.1);
        }
        else if (mode == 2)
        {
            end = Math.Max(start + 0.1, end + delta);
        }
        else
        {
            start = Math.Max(0, start + delta);
            end = start + length;
        }

        cue.SetTimes(start, end);
        SetSelectedCue(cue);
        RefreshTimelineCues();
        UpdateDuration();
        MarkDirty();
    }

    public void BeginScrub()
    {
        _resumeAfterScrub = IsPlaying;
        if (IsPlaying)
        {
            Pause();
        }

        _scrubbing = true;
    }

    public void EndScrub()
    {
        _scrubbing = false;
        if (_resumeAfterScrub)
        {
            _resumeAfterScrub = false;
            Play();
        }
    }

    public void SetZoom(double span)
    {
        var clamped = Math.Clamp(span, Math.Max(0.25, Duration / MaxZoom), Math.Max(0.25, Duration));
        TimelineViewSpan = clamped;
        var maxStart = Math.Max(0, Duration - clamped);
        TimelineViewStart = Math.Clamp(TimelineViewStart, 0, maxStart);
    }

    public void SetView(double start, double span)
    {
        var clamped = Math.Clamp(span, Math.Max(0.25, Duration / MaxZoom), Math.Max(0.25, Duration));
        TimelineViewStart = Math.Clamp(start, 0, Math.Max(0, Duration - clamped));
        TimelineViewSpan = clamped;
    }

    public void BeginTextEdit(SubtitleCueItemViewModel cue)
    {
        _pendingTextSnapshot = CaptureSnapshot();
    }

    public void EndTextEdit()
    {
        _pendingTextSnapshot = null;
    }

    public void Tick(double elapsedSeconds)
    {
        if (!IsPlaying)
        {
            return;
        }

        if (_audio is { IsLoaded: true })
        {
            if (!_scrubbing)
            {
                Position = _audio.Position.TotalSeconds;
            }

            if (!_audio.IsPlaying && Position >= PlaybackDuration - 0.05)
            {
                IsPlaying = false;
            }

            return;
        }

        Position = Math.Min(Duration, Position + elapsedSeconds * PlaybackSpeed);
        if (Position >= Duration)
        {
            IsPlaying = false;
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Language));
        OnPropertyChanged(nameof(AppVersionText));
        OnPropertyChanged(nameof(EmptyStateHint));
        OnPropertyChanged(nameof(SearchToggleTip));
        OnPropertyChanged(nameof(WindowTitle));

        if (string.IsNullOrEmpty(_filePath))
        {
            FileName = _localization.Get("App.Untitled");
        }

        RefreshAssOptions();
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        _localization.LanguageChanged -= OnLanguageChanged;
        if (_audio is not null)
        {
            _audio.PositionChanged -= OnAudioPositionChanged;
            _audio.PlaybackEnded -= OnAudioPlaybackEnded;
            _audio.FrameChanged -= OnMediaFrameChanged;
            _audio.Dispose();
        }
    }

    partial void OnSelectedSpeedChanged(SpeedOption value)
    {
        PlaybackSpeed = value?.Rate ?? 1;
    }

    partial void OnPlaybackSpeedChanged(double value)
    {
        if (_suppressSettingsWrites)
        {
            return;
        }

        _settings.Current.PlaybackSpeed = value;
        _settings.Save();
    }

    partial void OnSnapEnabledChanged(bool value)
    {
        if (_suppressSettingsWrites)
        {
            return;
        }

        _settings.Current.SnapEnabled = value;
        _settings.Save();
    }

    partial void OnPreserveLineBreaksChanged(bool value)
    {
        if (_suppressSettingsWrites)
        {
            return;
        }

        _settings.Current.PreserveLineBreaks = value;
        _settings.Save();
    }

    partial void OnIsSearchOpenChanged(bool value)
    {
        SearchPanelHeight = value ? SearchPanelOpenHeight : 0;
        if (!_suppressSettingsWrites)
        {
            _settings.Current.SearchOpen = value;
            _settings.Save();
        }

        if (!value && !string.IsNullOrEmpty(SearchQuery))
        {
            SearchQuery = string.Empty;
        }

        OnPropertyChanged(nameof(SearchToggleTip));
    }

    partial void OnSearchQueryChanged(string value) => RefreshVisibleCues();

    partial void OnSelectedCueChanged(SubtitleCueItemViewModel? value)
    {
        DeleteSelectedCueCommand.NotifyCanExecuteChanged();
        RefreshTimelineCues();
        if (value is not null && !_suppressSelectSeek)
        {
            Seek(value.StartSeconds);
        }
    }

    partial void OnCuePanelWidthChanged(double value)
    {
        if (_suppressSettingsWrites)
        {
            return;
        }

        _settings.Current.CuePanelWidth = value;
        _settings.Save();
    }

    partial void OnTimelineHeightChanged(double value)
    {
        UpdateLayoutMetrics();
        if (_suppressSettingsWrites)
        {
            return;
        }

        _settings.Current.TimelineHeight = value;
        _settings.Save();
    }

    partial void OnTimelineViewSpanChanged(double value)
    {
        var maxStart = Math.Max(0, Duration - value);
        if (TimelineViewStart > maxStart)
        {
            TimelineViewStart = maxStart;
        }

        OnPropertyChanged(nameof(ZoomText));
        OnPropertyChanged(nameof(ZoomPercent));
    }

    partial void OnHasMediaChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(IsAudioPlaceholderVisible));
    }

    private SubtitleCueItemViewModel CreateCue(int id, double start, double end, string text)
        => new(id, start, end, text, MarkDirty, SeekToCue, RemoveCue, OnCueTimesChanged, OnCueTextChanged);

    public void DeleteCue(int id)
    {
        if (_allCues.FirstOrDefault(cue => cue.Id == id) is { } cue)
        {
            RemoveCue(cue);
        }
    }

    private void SeekToCue(SubtitleCueItemViewModel cue)
    {
        Seek(cue.StartSeconds);
        if (!IsPlaying)
        {
            Play();
        }
    }

    private void RemoveCue(SubtitleCueItemViewModel cue)
    {
        if (!_allCues.Contains(cue))
        {
            return;
        }

        PushUndo();
        _allCues.Remove(cue);
        if (ReferenceEquals(SelectedCue, cue))
        {
            SetSelectedCue(_allCues.FirstOrDefault());
        }

        RefreshVisibleCues();
        UpdateDuration();
        MarkDirty();
    }

    private void OnCueTimesChanged(SubtitleCueItemViewModel cue)
    {
        RefreshTimelineCues();
        UpdateDuration();
        MarkDirty();
    }

    private void OnCueTextChanged(SubtitleCueItemViewModel cue)
    {
        if (_pendingTextSnapshot is { } snapshot)
        {
            PushSnapshot(snapshot);
            _pendingTextSnapshot = null;
        }

        MarkDirty();
        RefreshTimelineCues();
        OnPropertyChanged(nameof(CurrentSubtitleText));
    }

    private void MarkDirty()
    {
        IsDirty = true;
    }

    private void Play()
    {
        _suppressAudioPosition = false;
        if (Position >= PlaybackDuration - 0.01)
        {
            Position = 0;
            _audio?.Seek(TimeSpan.Zero);
            TimelineViewStart = 0;
        }

        if (_audio is { IsLoaded: true })
        {
            try
            {
                _audio.Play();
            }
            catch (InvalidOperationException)
            {
                ErrorMessage = _localization.Get("Error.AudioPlayback");
                return;
            }
        }

        IsPlaying = true;
    }

    private void Pause()
    {
        var position = Position;
        _suppressAudioPosition = true;
        if (_audio is { IsLoaded: true })
        {
            _audio.Pause();
            _audio.Seek(TimeSpan.FromSeconds(position));
        }
        else
        {
            _audio?.Pause();
        }

        IsPlaying = false;
        Position = Math.Clamp(position, 0, PlaybackDuration);
    }

    private void OnAudioPositionChanged(object? sender, TimeSpan position)
    {
        if (!_scrubbing && !_suppressAudioPosition)
        {
            Position = Math.Clamp(position.TotalSeconds, 0, PlaybackDuration);
        }
    }

    partial void OnPositionChanged(double value)
    {
        if (!IsPlaying)
        {
            return;
        }

        var active = _allCues.FirstOrDefault(cue => value >= cue.StartSeconds && value < cue.EndSeconds);
        if (!ReferenceEquals(active, SelectedCue))
        {
            SetSelectedCue(active);
        }
    }

    private void OnAudioPlaybackEnded(object? sender, EventArgs e)
    {
        IsPlaying = false;
    }

    private void OnMediaFrameChanged(object? sender, EventArgs e)
    {
        VideoFrameVersion++;
        OnPropertyChanged(nameof(VideoFrameVersion));
        OnPropertyChanged(nameof(VideoFrame));
        OnPropertyChanged(nameof(IsAudioPlaceholderVisible));
    }

    private async Task SaveToAsync(string path, SubtitleFormat? format = null)
    {
        try
        {
            var cues = _allCues
                .OrderBy(cue => cue.Start)
                .Select(cue => new SubtitleCue(cue.Start, cue.End, cue.Text))
                .ToArray();
            var actual = format ?? SubtitleFormats.FromExtension(path);
            var content = SubtitleDocument.Serialize(
                cues, actual, Path.GetFileNameWithoutExtension(path), _settings.Current.AssStyle.ToSubtitleStyle());
            await File.WriteAllTextAsync(path, content);
            _filePath = path;
            FileName = Path.GetFileName(path);
            IsDirty = false;
            ErrorMessage = string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorMessage = string.Format(_localization.Get("Error.SaveSubtitle"), ex.Message);
        }
    }

    private void RefreshVisibleCues()
    {
        var query = SearchQuery.Trim();
        var selectedId = SelectedCue?.Id;

        Cues.Clear();
        for (var i = 0; i < _allCues.Count; i++)
        {
            var cue = _allCues[i];
            cue.Index = i + 1;
            if (query.Length == 0 || Matches(cue, query))
            {
                Cues.Add(cue);
            }
        }

        if (selectedId is not null && Cues.All(cue => cue.Id != selectedId))
        {
            SetSelectedCue(null);
        }

        RefreshTimelineCues();
        OnPropertyChanged(nameof(HasCues));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(CueCountText));
        OnPropertyChanged(nameof(TotalCueCount));
        OnPropertyChanged(nameof(CurrentSubtitleText));
        DeleteSelectedCueCommand.NotifyCanExecuteChanged();
    }

    private static bool Matches(SubtitleCueItemViewModel cue, string query)
    {
        var haystack = $"{cue.Text} {SubtitleTime.Format(cue.Start)} {SubtitleTime.Format(cue.End)}";
        return haystack.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshTimelineCues()
    {
        TimelineCues = _allCues
            .Select(cue => new TimelineCueSnapshot(
                cue.Id, cue.StartSeconds, cue.EndSeconds, cue.Text,
                ReferenceEquals(SelectedCue, cue)))
            .ToArray();
        OnPropertyChanged(nameof(CurrentSubtitleText));
    }

    private void UpdateDuration()
    {
        var last = _allCues.Count == 0 ? 0 : _allCues.Max(cue => cue.EndSeconds);
        var media = _audio is { IsLoaded: true } ? _audio.Duration.TotalSeconds : 0;
        Duration = Math.Max(20, Math.Max(last + 3, media));
        if (TimelineViewSpan <= 0 || TimelineViewSpan > Duration)
        {
            TimelineViewStart = 0;
            TimelineViewSpan = Duration;
        }

        OnPropertyChanged(nameof(ZoomText));
        OnPropertyChanged(nameof(ZoomPercent));
        OnPropertyChanged(nameof(PlaybackDuration));
    }

    private void UpdateLayoutMetrics()
    {
        TimelineAreaHeight = IsTimelineCollapsed ? 0 : TimelineHeight + TimelineChromeHeight;
        TimelineSplitterHeight = IsTimelineCollapsed ? 0 : SplitterHeight;
        SearchPanelHeight = IsSearchOpen ? SearchPanelOpenHeight : 0;
    }

    private void SetSelectedCue(SubtitleCueItemViewModel? cue)
    {
        _suppressSelectSeek = true;
        try
        {
            SelectedCue = cue;
        }
        finally
        {
            _suppressSelectSeek = false;
        }
    }

    private EditorSnapshot CaptureSnapshot()
        => new(
            _allCues.Select(cue => new SnapshotCue(cue.Id, cue.StartSeconds, cue.EndSeconds, cue.Text)).ToList(),
            SelectedCue?.Id);

    private void PushUndo()
    {
        PushSnapshot(CaptureSnapshot());
    }

    private void PushSnapshot(EditorSnapshot snapshot)
    {
        _undoStack.Add(snapshot);
        if (_undoStack.Count > MaxUndoDepth)
        {
            _undoStack.RemoveAt(0);
        }

        _redoStack.Clear();
        _pendingTextSnapshot = null;
        NotifyHistoryChanged();
    }

    private void ApplySnapshot(EditorSnapshot snapshot)
    {
        _allCues.Clear();
        _nextCueId = 1;
        foreach (var item in snapshot.Cues)
        {
            _allCues.Add(CreateCue(item.Id, item.Start, item.End, item.Text));
            _nextCueId = Math.Max(_nextCueId, item.Id + 1);
        }

        var selected = snapshot.SelectedId is { } id
            ? _allCues.FirstOrDefault(cue => cue.Id == id)
            : null;
        SetSelectedCue(selected ?? _allCues.FirstOrDefault());
        RefreshVisibleCues();
        UpdateDuration();
        OnPropertyChanged(nameof(CurrentSubtitleText));
    }

    private void NotifyHistoryChanged()
    {
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    private sealed record SnapshotCue(int Id, double Start, double End, string Text);

    private sealed record EditorSnapshot(List<SnapshotCue> Cues, int? SelectedId);
}