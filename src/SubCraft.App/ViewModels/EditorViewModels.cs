using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SubCraft.Core;
using SubCraft.Services;

namespace SubCraft.ViewModels;

public abstract class ViewModelBase : ObservableObject
{
}

/// <summary>支持差异同步的集合：只增删变化项，避免整批 Reset 让列表丢失滚动位置。</summary>
public sealed class RangeObservableCollection<T> : ObservableCollection<T>
    where T : notnull
{
    /// <summary>变化项超过该数量时逐条通知反而不如一次 Reset 划算（载入文件、清空工作区）。</summary>
    private const int ResetThreshold = 1024;

    public void SyncTo(IReadOnlyList<T> items)
    {
        var comparer = EqualityComparer<T>.Default;
        var oldCount = Items.Count;
        var newCount = items.Count;

        // 相同的头尾不用动，只需要处理中间那段差异。
        var prefix = 0;
        while (prefix < oldCount && prefix < newCount && comparer.Equals(Items[prefix], items[prefix]))
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < oldCount - prefix && suffix < newCount - prefix
               && comparer.Equals(Items[oldCount - 1 - suffix], items[newCount - 1 - suffix]))
        {
            suffix++;
        }

        var oldMiddleEnd = oldCount - suffix;
        var newMiddleEnd = newCount - suffix;
        if (prefix == oldMiddleEnd && prefix == newMiddleEnd)
        {
            return;
        }

        // 变化项过多（载入文件、清空工作区）时逐条通知不划算，直接整表替换。
        if (oldMiddleEnd - prefix + newMiddleEnd - prefix > ResetThreshold)
        {
            ReplaceAll(items);
            return;
        }

        // 拖动字幕穿过相邻项时中间段只是单项移位，一次移除 + 一次插入即可。
        if (MoveSingleItem(items, comparer, prefix, oldMiddleEnd, newMiddleEnd))
        {
            return;
        }

        SyncMiddle(items, comparer, prefix, oldMiddleEnd, newMiddleEnd);
    }

    /// <summary>中间段是否只是首项挪到末尾（或末尾挪到首位）；是则直接移动并返回 true。</summary>
    private bool MoveSingleItem(
        IReadOnlyList<T> items,
        IEqualityComparer<T> comparer,
        int prefix,
        int oldMiddleEnd,
        int newMiddleEnd)
    {
        var length = oldMiddleEnd - prefix;
        if (length < 2 || length != newMiddleEnd - prefix)
        {
            return false;
        }

        var moveFirstToEnd = comparer.Equals(Items[prefix], items[newMiddleEnd - 1]);
        var moveLastToStart = comparer.Equals(Items[oldMiddleEnd - 1], items[prefix]);
        if (!moveFirstToEnd && !moveLastToStart)
        {
            return false;
        }

        for (var i = 1; i < length; i++)
        {
            var shifted = moveFirstToEnd
                ? comparer.Equals(Items[prefix + i], items[prefix + i - 1])
                : comparer.Equals(Items[prefix + i - 1], items[prefix + i]);
            if (!shifted)
            {
                return false;
            }
        }

        if (moveFirstToEnd)
        {
            RemoveAt(prefix);
            Insert(newMiddleEnd - 1, items[newMiddleEnd - 1]);
        }
        else
        {
            RemoveAt(oldMiddleEnd - 1);
            Insert(prefix, items[prefix]);
        }

        return true;
    }

    /// <summary>只增删、移动中间段的差异项，保持列表滚动位置不变。</summary>
    private void SyncMiddle(
        IReadOnlyList<T> items,
        IEqualityComparer<T> comparer,
        int prefix,
        int oldMiddleEnd,
        int newMiddleEnd)
    {
        var keep = new HashSet<T>(comparer);
        for (var i = prefix; i < newMiddleEnd; i++)
        {
            keep.Add(items[i]);
        }

        // 倒序删除，索引不会因为前面的移除而错位。
        for (var i = oldMiddleEnd - 1; i >= prefix; i--)
        {
            if (!keep.Contains(Items[i]))
            {
                RemoveAt(i);
            }
        }

        // 按新列表顺序回填：缺的插入，位置不对的直接移动过去。
        var index = prefix;
        for (var i = prefix; i < newMiddleEnd; i++)
        {
            var item = items[i];
            if (index < Items.Count && comparer.Equals(Items[index], item))
            {
                index++;
                continue;
            }

            var existing = IndexOfAfter(index + 1, item, comparer);
            if (existing >= 0)
            {
                RemoveAt(existing);
            }

            Insert(index, item);
            index++;
        }
    }

    /// <summary>在已处理前缀之后查找同一项；重排时要把原位置上的项挪到目标位置。</summary>
    private int IndexOfAfter(int start, T item, IEqualityComparer<T> comparer)
    {
        for (var i = start; i < Items.Count; i++)
        {
            if (comparer.Equals(Items[i], item))
            {
                return i;
            }
        }

        return -1;
    }

    private void ReplaceAll(IReadOnlyList<T> items)
    {
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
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
    private bool _suppressTextCallback;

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

    /// <summary>撤销/重做时原地回填，不触发脏标记与单条时间轴更新（随后会整体重建）。</summary>
    internal void Restore(double startSeconds, double endSeconds, string text)
    {
        Start = TimeSpan.FromSeconds(Math.Max(0, startSeconds));
        End = TimeSpan.FromSeconds(Math.Max(Start.TotalSeconds + 0.1, endSeconds));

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

        HasValidTimes = End > Start;

        _suppressTextCallback = true;
        try
        {
            Text = text;
        }
        finally
        {
            _suppressTextCallback = false;
        }

        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(TimeRangeText));
    }

    partial void OnStartTextChanged(string value) => ParseTimes();

    partial void OnEndTextChanged(string value) => ParseTimes();

    partial void OnTextChanged(string value)
    {
        if (_suppressTextCallback)
        {
            return;
        }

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
    private static readonly Dictionary<string, Avalonia.Media.IBrush> BrushCache = new(StringComparer.OrdinalIgnoreCase);

    public string PrimaryColor => Scheme.PrimaryColor;

    public string OutlineColor => Scheme.OutlineColor;

    public Avalonia.Media.IBrush PrimaryBrush => GetBrush(Scheme.PrimaryColor);

    public Avalonia.Media.IBrush OutlineBrush => GetBrush(Scheme.OutlineColor);

    /// <summary>配色只有固定几种，画刷缓存后避免每次绑定都重新解析颜色。</summary>
    private static Avalonia.Media.IBrush GetBrush(string color)
    {
        if (!BrushCache.TryGetValue(color, out var brush))
        {
            brush = Avalonia.Media.Brush.Parse(color);
            BrushCache[color] = brush;
        }

        return brush;
    }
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
    /// <summary>拖动播放头时引擎 seek 的最小间隔：指针事件远密于解码速度，逐次 seek 会卡住 UI 线程。</summary>
    private const int ScrubSeekIntervalMilliseconds = 90;

    private readonly IFileDialogService _files;
    private readonly IAppSettingsStore _settings;
    private readonly IThemeService _theme;
    private readonly ILocalizationService _localization;
    private readonly IEditionService _edition;
    private readonly IUpdateService _updates;
    private readonly ILinkLauncher _links;
    private readonly IMediaPlaybackFactory _mediaFactory;
    private IMediaPlayback? _audio;
    private readonly List<SubtitleCueItemViewModel> _allCues = [];
    private readonly List<SubtitleCueItemViewModel> _visibleBuffer = [];
    private readonly Dictionary<int, SubtitleCueItemViewModel> _reuseBuffer = [];
    private readonly List<EditorSnapshot> _undoStack = [];
    private readonly List<EditorSnapshot> _redoStack = [];

    private static readonly string ZeroTimeText = SubtitleTime.Format(TimeSpan.Zero);

    private string _filePath = string.Empty;
    private int _nextCueId = 1;
    private bool _suppressSelectSeek;
    private int _timelineDragId;
    private bool _scrubbing;
    private bool _scrubSeekPending;
    private long _lastScrubSeekTick;
    private bool _suppressAudioPosition;
    private bool _resumeAfterScrub;
    private bool _suppressSettingsWrites;
    private EditorSnapshot? _pendingTextSnapshot;
    private string _positionText = ZeroTimeText + " / " + ZeroTimeText;
    private string _durationText = ZeroTimeText;
    private long _positionTextMilliseconds = -1;
    private long _durationTextMilliseconds = -1;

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
        _mediaFactory = mediaFactory;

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

        UpdateLayoutMetrics();
        UpdateDuration();
        TimelineViewSpan = Duration;
        RefreshVisibleCues();

        FileName = _localization.Get("App.Untitled");
        _localization.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>
    /// 首次载入媒体时才创建播放引擎：LibVLC 初始化要加载原生库并扫描插件，
    /// 放在启动路径上会白白拖慢开窗。
    /// </summary>
    private bool EnsureAudioPlayback()
    {
        if (_audio is not null)
        {
            return true;
        }

        if (!_mediaFactory.IsSupported)
        {
            return false;
        }

        _audio = _mediaFactory.Create();
        _audio.PositionChanged += OnAudioPositionChanged;
        _audio.PlaybackEnded += OnAudioPlaybackEnded;
        _audio.FrameChanged += OnMediaFrameChanged;
        return true;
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
    private bool _systemFontsResolved;
    private bool _suppressAssFontMatches;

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

    partial void OnAssFontQueryChanged(string value)
    {
        if (!_suppressAssFontMatches)
        {
            RefreshAssFontMatches();
        }
    }

    /// <summary>按当前输入刷新候选字体；空输入时列出全部字体。</summary>
    public void RefreshAssFontMatches()
    {
        EnsureSystemFontsResolved();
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
        EnsureSystemFontsResolved();
        AssFontMatches.Clear();
        foreach (var font in AssFonts)
        {
            AssFontMatches.Add(font);
        }
    }

    /// <summary>配置里的字体名直接用，不做系统字体校验。</summary>
    private static string NormalizeAssFont(string? fontName)
        => string.IsNullOrWhiteSpace(fontName) ? AssStyleSettings.DefaultFonts[0] : fontName;

    /// <summary>
    /// 第一次打开字体列表时才枚举系统字体（DirectWrite 枚举在启动路径上要几十到几百毫秒），
    /// 同时把配置里保存的族名纠正成系统实际注册的名字。
    /// </summary>
    private void EnsureSystemFontsResolved()
    {
        if (_systemFontsResolved)
        {
            return;
        }

        _systemFontsResolved = true;
        var previousWrites = _suppressSettingsWrites;
        var previousMatches = _suppressAssFontMatches;
        _suppressSettingsWrites = true;
        _suppressAssFontMatches = true;
        try
        {
            SelectedAssFont = ResolveAssFont(_settings.Current.AssStyle.FontName);
            AssFontQuery = SelectedAssFont;
        }
        finally
        {
            _suppressSettingsWrites = previousWrites;
            _suppressAssFontMatches = previousMatches;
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
        var previousMatches = _suppressAssFontMatches;
        _suppressSettingsWrites = true;
        _suppressAssFontMatches = true;
        try
        {
            SelectedAssFont = NormalizeAssFont(ass.FontName);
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
            _suppressAssFontMatches = previousMatches;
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

    public RangeObservableCollection<SubtitleCueItemViewModel> Cues { get; } = [];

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
    [NotifyPropertyChangedFor(nameof(CurrentSubtitleText))]
    private double _position;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomText))]
    private double _duration;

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
    private double _timelineViewSpan;

    [ObservableProperty]
    private IReadOnlyList<TimelineCueSnapshot> _timelineCues = [];

    [ObservableProperty]
    private int _timelineCuesRevision;

    private TimelineCueSnapshot[] _timelineSnapshotArray = [];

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

    public string PositionText => _positionText;

    public string CurrentSubtitleText
    {
        get
        {
            // 播放时每帧都会读取该属性，这里避免 LINQ + 临时集合带来的持续分配。
            StringBuilder? builder = null;
            foreach (var cue in _allCues)
            {
                if (Position < cue.StartSeconds || Position >= cue.EndSeconds || string.IsNullOrWhiteSpace(cue.Text))
                {
                    continue;
                }

                builder ??= new StringBuilder();
                if (builder.Length > 0)
                {
                    builder.Append('\n');
                }

                builder.Append(cue.Text);
            }

            return builder?.ToString() ?? string.Empty;
        }
    }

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

    public string EmptyStateHint => _localization.Get("Empty.DropMedia");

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

    /// <summary>清空字幕、媒体与编辑历史，回到刚启动时的空白工作区；界面偏好保持不变。</summary>
    [RelayCommand]
    private void ClearWorkspace()
    {
        if (IsPlaying)
        {
            Pause();
        }

        _allCues.Clear();
        _undoStack.Clear();
        _redoStack.Clear();
        _filePath = string.Empty;
        _nextCueId = 1;
        _pendingTextSnapshot = null;
        _scrubbing = false;
        _resumeAfterScrub = false;
        _suppressAudioPosition = false;

        _audio?.Dispose();
        _audio = null;

        FileName = _localization.Get("App.Untitled");
        HasMedia = false;
        MediaName = string.Empty;
        IsAudioLoaded = false;
        IsAudioLoading = false;
        IsBusy = false;
        IsDirty = false;
        IsDragOver = false;
        ErrorMessage = string.Empty;
        SearchQuery = string.Empty;
        Position = 0;
        SetSelectedCue(null);
        UpdateDuration();
        FitAll();
        RefreshVisibleCues();
        NotifyHistoryChanged();
        OnPropertyChanged(nameof(VideoFrame));
        OnPropertyChanged(nameof(VideoFrameVersion));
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

    public string WebsiteUrl => _edition.Current.OfficialWebsite;

    public string UsageDocsUrl => _edition.Current.UsageDocs;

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
            if (EnsureAudioPlayback() && _audio is { } audio)
            {
                IsAudioLoaded = await audio.LoadAsync(path);
            }

            if (!IsAudioLoaded)
            {
                // 视频后端不可用时失败在“加载 LibVLC”这一步，提示装 VLC 比“无法解码音频”更能指明原因。
                var reason = _audio?.BackendError;
                ErrorMessage = IsVideoBackendAvailable
                    ? _localization.Get("Error.DecodeAudio")
                    : string.IsNullOrWhiteSpace(reason)
                        ? _localization.Get("Error.NoVideoBackend")
                        : string.Format(_localization.Get("Error.NoVideoBackendDetail"), reason);
            }
            else if (!IsVideoBackendAvailable)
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
        FitAll();
        Position = 0;
        OnPropertyChanged(nameof(IsAudioPlaceholderVisible));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    public void Seek(double seconds)
    {
        _suppressAudioPosition = false;
        Position = Math.Clamp(seconds, 0, PlaybackDuration);

        if (_scrubbing)
        {
            _scrubSeekPending = true;

            // 纯音频拖动没有画面要跟随，等松手时一次性定位，拖动过程完全不做解码侧操作。
            if (_audio is not { IsLoaded: true, HasVideo: true })
            {
                return;
            }

            // 视频拖动按固定间隔刷新预览帧：界面位置每次都跟随指针，引擎 seek 不跟着指针频率走。
            var now = Environment.TickCount64;
            if (now - _lastScrubSeekTick < ScrubSeekIntervalMilliseconds)
            {
                return;
            }

            _lastScrubSeekTick = now;
            _scrubSeekPending = false;
        }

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
        if (MoveCueToTimeOrder(cue))
        {
            RefreshVisibleCues(timelineDirty: false);
        }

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
        if (MoveCueToTimeOrder(cue))
        {
            RefreshVisibleCues(timelineDirty: false);
        }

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
        _scrubSeekPending = false;
        // 第一次定位立即落到引擎，之后按间隔节流。
        _lastScrubSeekTick = Environment.TickCount64 - ScrubSeekIntervalMilliseconds;
    }

    public void EndScrub()
    {
        _scrubbing = false;
        if (_scrubSeekPending)
        {
            // 在被节流掉的最后一次位置，松手时补一次引擎定位。
            _scrubSeekPending = false;
            _audio?.Seek(TimeSpan.FromSeconds(Position));
        }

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

    partial void OnSearchQueryChanged(string value) => RefreshVisibleCues(timelineDirty: false);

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
        var index = _allCues.IndexOf(cue);
        _allCues.RemoveAt(index);
        if (ReferenceEquals(SelectedCue, cue))
        {
            // 删除后选中原位置的下一条，避免选中项被拉回列表首行导致滚动跳到顶部。
            SetSelectedCue(_allCues.Count == 0 ? null : _allCues[Math.Min(index, _allCues.Count - 1)]);
        }

        RefreshVisibleCues();
        UpdateDuration();
        MarkDirty();
    }

    private void OnCueTimesChanged(SubtitleCueItemViewModel cue)
    {
        UpdateTimelineCue(cue);
        UpdateDuration();
        MarkDirty();
    }

    /// <summary>把条目移到按起始时间排序的位置；返回是否真的发生了移动。</summary>
    private bool MoveCueToTimeOrder(SubtitleCueItemViewModel cue)
    {
        var current = _allCues.IndexOf(cue);
        if (current < 0)
        {
            return false;
        }

        // 只看前后邻居即可判断是否已经有序；时间不变时不做任何移动。
        var outOfOrder = (current > 0 && _allCues[current - 1].StartSeconds > cue.StartSeconds)
                         || (current + 1 < _allCues.Count && _allCues[current + 1].StartSeconds < cue.StartSeconds);
        if (!outOfOrder)
        {
            return false;
        }

        var target = _allCues.FindIndex(item => item.StartSeconds > cue.StartSeconds);
        if (target < 0)
        {
            target = _allCues.Count;
        }

        // 目标位置排在自身之后时，先移除自身会让索引前移一位。
        if (target > current)
        {
            target--;
        }

        _allCues.RemoveAt(current);
        _allCues.Insert(Math.Clamp(target, 0, _allCues.Count), cue);
        return true;
    }

    private void OnCueTextChanged(SubtitleCueItemViewModel cue)
    {
        if (_pendingTextSnapshot is { } snapshot)
        {
            PushSnapshot(snapshot);
            _pendingTextSnapshot = null;
        }

        MarkDirty();
        UpdateTimelineCue(cue);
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
        UpdatePositionText();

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

    partial void OnDurationChanged(double value) => UpdatePositionText();

    /// <summary>播放时位置持续刷新：时长文本只算一次，位置文本仅在显示的毫秒数变化时重建。</summary>
    private void UpdatePositionText()
    {
        var durationMilliseconds = Math.Max(0, (long)Math.Round(Duration * 1000, MidpointRounding.AwayFromZero));
        var durationChanged = durationMilliseconds != _durationTextMilliseconds;
        if (durationChanged)
        {
            _durationTextMilliseconds = durationMilliseconds;
            _durationText = SubtitleTime.Format(Duration);
        }

        var positionMilliseconds = Math.Max(0, (long)Math.Round(Position * 1000, MidpointRounding.AwayFromZero));
        if (!durationChanged && positionMilliseconds == _positionTextMilliseconds)
        {
            return;
        }

        _positionTextMilliseconds = positionMilliseconds;
        _positionText = string.Create(CultureInfo.InvariantCulture, $"{SubtitleTime.Format(Position)} / {_durationText}");
        OnPropertyChanged(nameof(PositionText));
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

    private void RefreshVisibleCues(bool timelineDirty = true)
    {
        var query = SearchQuery.Trim();
        var selectedId = SelectedCue?.Id;

        var visible = _visibleBuffer;
        visible.Clear();
        for (var i = 0; i < _allCues.Count; i++)
        {
            var cue = _allCues[i];
            cue.Index = i + 1;
            if (query.Length == 0 || Matches(cue, query))
            {
                visible.Add(cue);
            }
        }

        // 差异同步：搜索/删除后列表只增删变化项，滚动位置不会被打回顶部。
        Cues.SyncTo(visible);

        var selectionHidden = false;
        if (selectedId is { } id)
        {
            selectionHidden = true;
            foreach (var cue in visible)
            {
                if (cue.Id == id)
                {
                    selectionHidden = false;
                    break;
                }
            }

            if (selectionHidden)
            {
                SetSelectedCue(null);
            }
        }

        // 仅搜索过滤时字幕本身没变，时间轴无需重建快照。
        if (timelineDirty || selectionHidden)
        {
            RefreshTimelineCues();
        }
        OnPropertyChanged(nameof(HasCues));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(CueCountText));
        OnPropertyChanged(nameof(TotalCueCount));
        OnPropertyChanged(nameof(CurrentSubtitleText));
        DeleteSelectedCueCommand.NotifyCanExecuteChanged();
    }

    private static bool Matches(SubtitleCueItemViewModel cue, string query)
    {
        // 逐字段查找，避免每次输入都为整条字幕拼一个临时字符串。
        return cue.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
               || cue.StartText.Contains(query, StringComparison.OrdinalIgnoreCase)
               || cue.EndText.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshTimelineCues()
    {
        var snapshots = new TimelineCueSnapshot[_allCues.Count];
        for (var i = 0; i < _allCues.Count; i++)
        {
            var cue = _allCues[i];
            snapshots[i] = new TimelineCueSnapshot(
                cue.Id, cue.StartSeconds, cue.EndSeconds, cue.Text,
                ReferenceEquals(SelectedCue, cue));
        }

        _timelineSnapshotArray = snapshots;
        TimelineCues = snapshots;
        TimelineCuesRevision++;
        OnPropertyChanged(nameof(CurrentSubtitleText));
    }

    /// <summary>单条字幕的时间/文本变化只替换对应快照，不再整表重建。</summary>
    private void UpdateTimelineCue(SubtitleCueItemViewModel cue)
    {
        var snapshots = _timelineSnapshotArray;
        for (var i = 0; i < snapshots.Length; i++)
        {
            if (snapshots[i].Id != cue.Id)
            {
                continue;
            }

            snapshots[i] = new TimelineCueSnapshot(
                cue.Id, cue.StartSeconds, cue.EndSeconds, cue.Text,
                ReferenceEquals(SelectedCue, cue));
            TimelineCuesRevision++;
            OnPropertyChanged(nameof(CurrentSubtitleText));
            return;
        }

        // 快照里找不到（例如刚新增）时退回整表重建。
        RefreshTimelineCues();
    }

    private void UpdateDuration()
    {
        var previousDuration = Duration;
        var last = 0d;
        for (var i = 0; i < _allCues.Count; i++)
        {
            var end = _allCues[i].EndSeconds;
            if (end > last)
            {
                last = end;
            }
        }
        var media = _audio is { IsLoaded: true } ? _audio.Duration.TotalSeconds : 0;
        Duration = Math.Max(last, media);
        if (previousDuration <= 0 || TimelineViewSpan <= 0 || TimelineViewSpan > Duration)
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
        // 复用同 Id 的条目对象，撤销/重做后列表引用不变，滚动位置与已生成的容器都能保留。
        _reuseBuffer.Clear();
        foreach (var cue in _allCues)
        {
            _reuseBuffer[cue.Id] = cue;
        }

        _allCues.Clear();
        _nextCueId = 1;
        foreach (var item in snapshot.Cues)
        {
            if (_reuseBuffer.Remove(item.Id, out var cue))
            {
                cue.Restore(item.Start, item.End, item.Text);
            }
            else
            {
                cue = CreateCue(item.Id, item.Start, item.End, item.Text);
            }

            _allCues.Add(cue);
            _nextCueId = Math.Max(_nextCueId, item.Id + 1);
        }

        _reuseBuffer.Clear();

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