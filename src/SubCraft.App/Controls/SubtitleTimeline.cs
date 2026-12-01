using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SubCraft.Core;

namespace SubCraft.Controls;

public readonly record struct TimelineCueAdjustment(int Id, int Mode, double Start, double End);

public readonly record struct TimelineCueNudge(int Id, int Mode, double DeltaSeconds);

/// <summary>字幕时间轴：刻度尺 + 字幕块 + 播放头 + 滚动条。</summary>
public sealed class SubtitleTimeline : Control
{
    private const double RulerHeight = 18;
    private const double RulerGap = 6;
    private const double ScrollbarHeight = 8;
    private const double ScrollbarGap = 4;
    private const double SnapPixels = 7;
    private const double MinVisibleSpan = 0.25;
    private const double EdgeScrollZone = 28;
    private const double EdgeScrollSpeed = 0.008;

    public static readonly StyledProperty<IReadOnlyList<TimelineCueSnapshot>?> CuesProperty =
        AvaloniaProperty.Register<SubtitleTimeline, IReadOnlyList<TimelineCueSnapshot>?>(nameof(Cues));

    /// <summary>字幕快照内容原地修改时用版本号触发重绘，避免整表重建。</summary>
    public static readonly StyledProperty<int> CuesRevisionProperty =
        AvaloniaProperty.Register<SubtitleTimeline, int>(nameof(CuesRevision));

    public static readonly StyledProperty<double> DurationProperty =
        AvaloniaProperty.Register<SubtitleTimeline, double>(nameof(Duration), 20);

    public static readonly StyledProperty<double> PositionProperty =
        AvaloniaProperty.Register<SubtitleTimeline, double>(nameof(Position));

    public static readonly StyledProperty<double> ViewStartProperty =
        AvaloniaProperty.Register<SubtitleTimeline, double>(nameof(ViewStart));

    public static readonly StyledProperty<double> ViewSpanProperty =
        AvaloniaProperty.Register<SubtitleTimeline, double>(nameof(ViewSpan), 20);

    public static readonly StyledProperty<bool> SnapEnabledProperty =
        AvaloniaProperty.Register<SubtitleTimeline, bool>(nameof(SnapEnabled), true);

    public static readonly StyledProperty<bool> IsPlayingProperty =
        AvaloniaProperty.Register<SubtitleTimeline, bool>(nameof(IsPlaying));

    public static readonly StyledProperty<double> HoverFadeProperty =
        AvaloniaProperty.Register<SubtitleTimeline, double>(nameof(HoverFade));

    private static readonly IBrush HandleBrush = new SolidColorBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF));
    private static readonly IBrush HandleSoftBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
    private static readonly IPen SelectedCuePen = new Pen(Brushes.White, 1.4);

    private TimelineCueSnapshot? _dragCue;
    private int _dragMode;
    private double _dragOriginX;
    private double _dragPointerX;
    private double _dragViewStart;
    private double _dragStart;
    private double _dragEnd;
    private bool _scrubbing;
    private double _scrubX;
    private readonly DispatcherTimer _edgeScrollTimer;
    private bool _scrollDragging;
    private double _scrollOriginX;
    private int? _hoverCueId;
    private static readonly double[] RulerSteps =
        [0.02, 0.05, 0.1, 0.2, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600];

    private readonly Dictionary<string, (double Width, double Height, FormattedText Text)> _labelCache = [];
    private readonly Dictionary<string, FormattedText> _tickCache = [];
    private readonly Dictionary<(string Key, ThemeVariant Variant), IBrush> _brushCache = [];
    private readonly Cursor _crossCursor = new(StandardCursorType.Cross);
    private readonly Cursor _resizeCursor = new(StandardCursorType.SizeWestEast);
    private readonly Cursor _arrowCursor = new(StandardCursorType.Arrow);
    private Cursor? _handCursor;
    private Cursor? _grabbingCursor;
    private TopLevel? _cursorTopLevel;

    public SubtitleTimeline()
    {
        ClipToBounds = true;
        Focusable = true;
        Transitions = new Avalonia.Animation.Transitions
        {
            new Avalonia.Animation.DoubleTransition
            {
                Property = HoverFadeProperty,
                Duration = TimeSpan.FromMilliseconds(140)
            }
        };

        if (Application.Current is { } app)
        {
            app.PropertyChanged += OnApplicationPropertyChanged;
        }

        _edgeScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _edgeScrollTimer.Tick += OnEdgeScrollTick;
    }

    public IReadOnlyList<TimelineCueSnapshot>? Cues
    {
        get => GetValue(CuesProperty);
        set => SetValue(CuesProperty, value);
    }

    public int CuesRevision
    {
        get => GetValue(CuesRevisionProperty);
        set => SetValue(CuesRevisionProperty, value);
    }

    public double Duration
    {
        get => GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public double Position
    {
        get => GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    public double ViewStart
    {
        get => GetValue(ViewStartProperty);
        set => SetValue(ViewStartProperty, value);
    }

    public double ViewSpan
    {
        get => GetValue(ViewSpanProperty);
        set => SetValue(ViewSpanProperty, value);
    }

    public bool SnapEnabled
    {
        get => GetValue(SnapEnabledProperty);
        set => SetValue(SnapEnabledProperty, value);
    }

    public bool IsPlaying
    {
        get => GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public double HoverFade
    {
        get => GetValue(HoverFadeProperty);
        set => SetValue(HoverFadeProperty, value);
    }

    public event EventHandler<double>? SeekRequested;

    public event EventHandler<int>? CueSelected;

    public event EventHandler<TimelineCueAdjustment>? CueAdjusted;

    public event EventHandler<int>? CueDragCompleted;

    public event EventHandler<int>? CueDeleteRequested;

    public event EventHandler<TimelineCueNudge>? CueNudgeRequested;

    public event EventHandler? UndoRequested;

    public event EventHandler? RedoRequested;

    public event EventHandler? ScrubStarted;

    public event EventHandler? ScrubCompleted;

    private double TrackTop => RulerHeight + RulerGap;

    private double TrackBottom => Math.Max(TrackTop + 20, Bounds.Height - ScrollbarHeight - ScrollbarGap);

    private double WidthSafe => Math.Max(1, Bounds.Width);

    private double SpanSafe => Math.Max(MinVisibleSpan, ViewSpan);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == DurationProperty)
        {
            ClampView();
            InvalidateVisual();
        }
        else if (change.Property == ViewStartProperty || change.Property == ViewSpanProperty)
        {
            ClampView();
            InvalidateVisual();
        }
        else if (change.Property == HoverFadeProperty)
        {
            InvalidateVisual();
        }
        else if (change.Property == CuesProperty || change.Property == CuesRevisionProperty || change.Property == PositionProperty
                 || change.Property == SnapEnabledProperty || change.Property == IsPlayingProperty)
        {
            if (change.Property == PositionProperty && IsPlaying)
            {
                var start = ViewStart;
                var span = SpanSafe;
                if (Position < start || Position > start + span * 0.92)
                {
                    SetCurrentValue(ViewStartProperty, Math.Max(0, Position - span * 0.15));
                }
            }

            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var width = WidthSafe;
        var trackTop = TrackTop;
        var trackBottom = TrackBottom;
        var trackHeight = Math.Max(1, trackBottom - trackTop);
        var border = ResolveBrush("StrokeBrush", "#242A38");
        var trackBrush = ResolveBrush("TrackBrush", "#171B25");
        var blockBrush = ResolveBrush("BlockBrush", "#6D8BFF");
        var accentBrush = ResolveBrush("AccentBrush", "#6D8BFF");
        var scrollTrack = ResolveBrush("ScrollTrackBrush", "#1E2330");
        var scrollThumb = ResolveBrush("ScrollThumbBrush", "#39415A");
        var playheadBrush = ResolveBrush("PlayheadBrush", "#FF5C7A");
        var background = ResolveBrush("BgPanelBrush", "#12151D");
        var textBrush = ResolveBrush("TextMutedBrush", "#8A93A8");

        // 铺满整幅背景：既补齐刻度带空白处的底色，也提供完整命中面，
        // 保证刻度轴任意 x（含 0:06-0:07 这类无刻度区间）都能点击定位。
        context.DrawRectangle(background, null, new Rect(Bounds.Size));

        context.DrawRectangle(trackBrush, new Pen(border, 1),
            new Rect(0, trackTop, width, trackHeight), 8, 8);

        DrawRuler(context, width, playheadBrush, textBrush);
        DrawCues(context, width, trackTop, trackHeight, blockBrush, accentBrush);
        DrawScrollbar(context, width, scrollTrack, scrollThumb);
        DrawPlayhead(context, width, trackTop, trackBottom, playheadBrush);
    }

    private void DrawRuler(DrawingContext context, double width, IBrush playheadBrush, IBrush textBrush)
    {
        var span = SpanSafe;
        var step = RulerSteps.FirstOrDefault(value => value >= span / 9);
        if (step <= 0)
        {
            step = 900;
        }

        var start = ViewStart;
        var end = start + span;
        var firstIndex = (int)Math.Ceiling(start / step - 1e-9);
        for (var i = firstIndex; ; i++)
        {
            var time = i * step;
            if (time > end + 1e-9)
            {
                break;
            }

            var x = XFor(time, width);
            context.DrawRectangle(playheadBrush, null, new Rect(x, RulerHeight - 4, 1, 4));
            var label = FormatTick(time, step);
            if (!_tickCache.TryGetValue(label, out var text))
            {
                text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    Typeface.Default, 10, textBrush);
                if (_tickCache.Count > 256)
                {
                    _tickCache.Clear();
                }

                _tickCache[label] = text;
            }

            context.DrawText(text, new Point(x - text.Width / 2, 2));
        }
    }

    private void DrawCues(DrawingContext context, double width, double trackTop, double trackHeight,
        IBrush blockBrush, IBrush accentBrush)
    {
        if (Cues is not { Count: > 0 } cues)
        {
            return;
        }

        var top = trackTop + 6;
        var height = Math.Max(8, trackHeight - 12);
        var viewStart = ViewStart;
        var viewEnd = viewStart + SpanSafe;
        foreach (var cue in cues)
        {
            // 视野外的字幕块不必参与绘制，长字幕文件缩放后能明显减少每帧开销。
            if (cue.End < viewStart || cue.Start > viewEnd)
            {
                continue;
            }

            var left = XFor(cue.Start, width);
            var right = XFor(cue.End, width);
            var rect = new Rect(left, top, Math.Max(2, right - left), height);
            var fill = cue.Selected ? accentBrush : blockBrush;
            context.DrawRectangle(fill, cue.Selected ? SelectedCuePen : null, rect, 5, 5);

            var hovered = _hoverCueId == cue.Id;
            if (cue.Selected && rect.Width >= 14)
            {
                DrawHandles(context, rect, HandleBrush, true);
            }
            else if (hovered && HoverFade > 0.01 && rect.Width >= 14)
            {
                using (context.PushOpacity(HoverFade))
                {
                    DrawHandles(context, rect, HandleSoftBrush, false);
                }
            }

            if (rect.Width < 14)
            {
                continue;
            }

            var maxWidth = Math.Max(0, rect.Width - 18);
            var maxHeight = Math.Max(0, rect.Height - 2);

            if (!_labelCache.TryGetValue(cue.Text, out var cached)
                || Math.Abs(cached.Width - maxWidth) > 0.5
                || Math.Abs(cached.Height - maxHeight) > 0.5)
            {
                var label = cue.Text.Replace('\n', ' ').Trim();
                if (label.Length > 34)
                {
                    label = label[..34] + "…";
                }

                var formatted = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    Typeface.Default, 10.5, Brushes.White)
                {
                    MaxTextWidth = maxWidth,
                    MaxTextHeight = maxHeight,
                    Trimming = TextTrimming.CharacterEllipsis
                };

                if (_labelCache.Count > 400)
                {
                    _labelCache.Clear();
                }

                cached = (maxWidth, maxHeight, formatted);
                _labelCache[cue.Text] = cached;
            }

            context.DrawText(cached.Text, new Point(rect.X + 9, rect.Y + 3));
        }
    }

    /// <summary>绘制块左右两侧的竖向手柄（中间一条实心竖线）。</summary>
    private static void DrawHandles(DrawingContext context, Rect rect, IBrush brush, bool emphasized)
    {
        var barHeight = rect.Height * (emphasized ? 0.54 : 0.42);
        var top = rect.Y + (rect.Height - barHeight) / 2;
        var barWidth = emphasized ? 2.5 : 2;

        context.DrawRectangle(brush, null,
            new RoundedRect(new Rect(rect.X + 3.5, top, barWidth, barHeight), barWidth / 2));
        context.DrawRectangle(brush, null,
            new RoundedRect(new Rect(rect.Right - 3.5 - barWidth, top, barWidth, barHeight), barWidth / 2));
    }

    private void DrawScrollbar(DrawingContext context, double width, IBrush trackBrush, IBrush thumbBrush)
    {
        var y = Bounds.Height - ScrollbarHeight;
        context.DrawRectangle(trackBrush, null, new Rect(0, y, width, ScrollbarHeight), 4, 4);
        var (x, thumbWidth) = ScrollThumb(width);
        context.DrawRectangle(thumbBrush, null, new Rect(x, y, thumbWidth, ScrollbarHeight), 4, 4);
    }

    private void DrawPlayhead(DrawingContext context, double width, double trackTop, double trackBottom, IBrush brush)
    {
        var x = XFor(Position, width);
        context.DrawRectangle(brush, null, new Rect(x - 1, trackTop, 2, Math.Max(1, trackBottom - trackTop)));

        var triangle = new StreamGeometry();
        using (var geometry = triangle.Open())
        {
            geometry.BeginFigure(new Point(x - 5, trackTop - 6), true);
            geometry.LineTo(new Point(x + 5, trackTop - 6));
            geometry.LineTo(new Point(x, trackTop));
            geometry.EndFigure(true);
        }

        context.DrawGeometry(brush, null, triangle);

        var grip = new Rect(x - 9, 3, 18, 15);
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(48, 255, 92, 122)),
            new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 92, 122)), 1), grip, 4, 4);
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(200, 255, 92, 122)), null,
            new Rect(x - 5, 15, 10, 2), 1, 1);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetPosition(this);
        var properties = e.GetCurrentPoint(this).Properties;
        if (!properties.IsLeftButtonPressed)
        {
            return;
        }

        Focus();
        e.Pointer.Capture(this);
        var width = WidthSafe;

        if (point.Y >= Bounds.Height - ScrollbarHeight)
        {
            _scrollDragging = true;
            _scrollOriginX = point.X;
            return;
        }

        // 刻度轴任意位置点击都可定位（不依赖刻度数字所在位置）。
        if (point.Y < TrackTop)
        {
            BeginScrub(point.X);
            e.Handled = true;
            return;
        }

        var cue = HitCue(point, width);
        if (cue is not null)
        {
            CueSelected?.Invoke(this, cue.Id);
            var cueLeft = XFor(cue.Start, width);
            var cueRight = XFor(cue.End, width);
            var edge = Math.Min(9, Math.Max(4, (cueRight - cueLeft) / 3));
            if (point.X - cueLeft <= edge)
            {
                _dragMode = 1;
            }
            else if (cueRight - point.X <= edge)
            {
                _dragMode = 2;
            }
            else
            {
                _dragMode = 0;
            }

            _dragCue = cue;
            _dragOriginX = point.X;
            _dragPointerX = point.X;
            _dragViewStart = ViewStart;
            _dragStart = cue.Start;
            _dragEnd = cue.End;
            Cursor = _dragMode == 0 ? GrabbingCursor : _resizeCursor;
            // 拖到可视范围边缘时按帧滚动视图，方便把字幕拖到当前视野之外。
            _edgeScrollTimer.Start();
            e.Handled = true;
            return;
        }

        BeginScrub(point.X);
        e.Handled = true;
    }

    private void BeginScrub(double x)
    {
        _scrubbing = true;
        _scrubX = x;
        Cursor = GrabbingCursor;
        ScrubStarted?.Invoke(this, EventArgs.Empty);
        SeekRequested?.Invoke(this, TimeAt(x));
        _edgeScrollTimer.Start();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        var width = WidthSafe;

        if (_scrollDragging)
        {
            var delta = (point.X - _scrollOriginX) / width * Math.Max(0.1, Duration);
            _scrollOriginX = point.X;
            ViewStart = Math.Clamp(ViewStart + delta, 0, Math.Max(0, Duration - SpanSafe));
            e.Handled = true;
            return;
        }

        if (_scrubbing)
        {
            _scrubX = point.X;
            SeekRequested?.Invoke(this, TimeAt(point.X));
            e.Handled = true;
            return;
        }

        if (_dragCue is null)
        {
            UpdateCursor(point);
            return;
        }

        _dragPointerX = point.X;
        ApplyCueDrag(point.X);
        e.Handled = true;
    }

    /// <summary>按当前指针位置把拖动量写回字幕时间；视图滚动后仍保持指针与字幕的相对关系。</summary>
    private void ApplyCueDrag(double x)
    {
        if (_dragCue is not { } cue)
        {
            return;
        }

        var width = WidthSafe;
        var secondsDelta = (x - _dragOriginX) / width * SpanSafe + (ViewStart - _dragViewStart);
        var start = _dragStart;
        var end = _dragEnd;
        var length = _dragEnd - _dragStart;
        switch (_dragMode)
        {
            case 1:
                start = Math.Max(0, Math.Min(_dragStart + secondsDelta, end - 0.1));
                break;
            case 2:
                end = Math.Max(start + 0.1, _dragEnd + secondsDelta);
                break;
            default:
                start = Math.Max(0, _dragStart + secondsDelta);
                end = start + length;
                break;
        }

        if (SnapEnabled)
        {
            (start, end) = SnapTimes(cue, _dragMode, start, end);
        }

        CueAdjusted?.Invoke(this, new TimelineCueAdjustment(cue.Id, _dragMode, start, end));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var width = WidthSafe;
        if (_dragCue is { } cue)
        {
            CueDragCompleted?.Invoke(this, cue.Id);
        }

        if (_scrubbing)
        {
            ScrubCompleted?.Invoke(this, EventArgs.Empty);
        }

        _edgeScrollTimer.Stop();

        _dragCue = null;
        _scrubbing = false;
        _scrollDragging = false;
        e.Pointer.Capture(null);
        UpdateCursor(e.GetPosition(this));
        InvalidateVisual();
        _ = width;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _edgeScrollTimer.Stop();

        if (_dragCue is { } cue)
        {
            CueDragCompleted?.Invoke(this, cue.Id);
        }

        if (_scrubbing)
        {
            _scrubbing = false;
            ScrubCompleted?.Invoke(this, EventArgs.Empty);
        }

        _dragCue = null;
        _scrollDragging = false;
    }

    /// <summary>拖动播放头或字幕块到可视范围边缘时，按帧滚动视图并让拖动目标跟随边缘。</summary>
    private void OnEdgeScrollTick(object? sender, EventArgs e)
    {
        var draggingCue = _dragCue is not null;
        if (!_scrubbing && !draggingCue)
        {
            _edgeScrollTimer.Stop();
            return;
        }

        var width = WidthSafe;
        var pointerX = _scrubbing ? _scrubX : _dragPointerX;
        var direction = pointerX < EdgeScrollZone ? -1 : pointerX > width - EdgeScrollZone ? 1 : 0;
        if (direction == 0)
        {
            return;
        }

        var maxStart = Math.Max(0, Duration - SpanSafe);
        if (maxStart <= 0)
        {
            return;
        }

        var target = Math.Clamp(ViewStart + direction * SpanSafe * EdgeScrollSpeed, 0, maxStart);
        if (Math.Abs(target - ViewStart) < 1e-6)
        {
            return;
        }

        ViewStart = target;
        if (_scrubbing)
        {
            SeekRequested?.Invoke(this, TimeAt(Math.Clamp(pointerX, 0, width)));
        }
        else
        {
            // 指针停在边缘不动时，视图持续滚动，字幕要跟着指针一起被推向边缘外。
            ApplyCueDrag(pointerX);
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var width = WidthSafe;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            var delta = (Math.Abs(e.Delta.Y) > 0.001 ? e.Delta.Y : e.Delta.X) * SpanSafe * 0.12;
            ViewStart = Math.Clamp(ViewStart + delta, 0, Math.Max(0, Duration - SpanSafe));
        }
        else
        {
            var anchor = TimeAt(e.GetPosition(this).X);
            var factor = Math.Pow(1.2, -e.Delta.Y);
            var span = Math.Clamp(SpanSafe * factor, Math.Max(MinVisibleSpan, Duration / 80), Math.Max(MinVisibleSpan, Duration));
            var ratio = (anchor - ViewStart) / Math.Max(0.001, SpanSafe);
            ViewSpan = span;
            ViewStart = Math.Clamp(anchor - ratio * span, 0, Math.Max(0, Duration - span));
        }

        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        if (control && !alt && e.Key is Key.Z or Key.Y)
        {
            if (e.Key == Key.Y || shift)
            {
                RedoRequested?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                UndoRequested?.Invoke(this, EventArgs.Empty);
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete && Cues is { Count: > 0 } deletable)
        {
            var target = deletable.FirstOrDefault(cue => cue.Selected);
            if (target is not null)
            {
                CueDeleteRequested?.Invoke(this, target.Id);
                e.Handled = true;
            }

            return;
        }

        if (e.Key is not (Key.Left or Key.Right) || Cues is not { Count: > 0 } cues)
        {
            return;
        }

        var selected = cues.FirstOrDefault(cue => cue.Selected);
        if (selected is null)
        {
            return;
        }

        var direction = e.Key == Key.Right ? 1 : -1;
        int mode;
        double delta;
        if (alt)
        {
            mode = control ? 2 : 1;
            delta = direction * (1 / 25d);
        }
        else if (control)
        {
            mode = 0;
            delta = direction * (1 / 25d);
        }
        else if (shift)
        {
            mode = 0;
            delta = direction * (10 / 25d);
        }
        else
        {
            return;
        }

        CueNudgeRequested?.Invoke(this, new TimelineCueNudge(selected.Id, mode, delta));
        e.Handled = true;
    }

    private void UpdateCursor(Point point)
    {
        var width = WidthSafe;
        var onScrollbar = point.Y >= Bounds.Height - ScrollbarHeight;
        var hit = !onScrollbar && point.Y >= TrackTop ? HitCue(point, width) : null;
        SetHoverCue(hit?.Id);

        if (hit is not null)
        {
            Cursor = IsOnEdge(point, hit, width) ? _resizeCursor : HandCursor;
        }
        else
        {
            Cursor = point.Y < TrackTop ? HandCursor : _crossCursor;
        }
    }

    private void SetHoverCue(int? id)
    {
        if (id is not null)
        {
            _hoverCueId = id;
            HoverFade = 1;
            InvalidateVisual();
            return;
        }

        if (_hoverCueId is not null)
        {
            HoverFade = 0;
        }
    }

    private bool IsOnEdge(Point point, TimelineCueSnapshot cue, double width)
    {
        var left = XFor(cue.Start, width);
        var right = XFor(cue.End, width);
        var edge = Math.Min(9, Math.Max(4, (right - left) / 3));
        return point.X - left <= edge || right - point.X <= edge;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);

        if (_dragCue is null && !_scrubbing && !_scrollDragging)
        {
            SetHoverCue(null);
            Cursor = _arrowCursor;
        }
    }

    private TimelineCueSnapshot? HitCue(Point point, double width)
    {
        if (Cues is not { Count: > 0 } cues || point.Y < TrackTop)
        {
            return null;
        }

        for (var i = cues.Count - 1; i >= 0; i--)
        {
            var cue = cues[i];
            var left = XFor(cue.Start, width);
            var right = XFor(cue.End, width);
            if (point.X >= left && point.X <= right)
            {
                return cue;
            }
        }

        return null;
    }

    private (double Start, double End) SnapTimes(TimelineCueSnapshot cue, int mode, double start, double end)
    {
        if (Cues is not { Count: > 0 } cues)
        {
            return (start, end);
        }

        var tolerance = SnapPixels / WidthSafe * SpanSafe;
        var snapStart = FindSnap(start, tolerance, cue, cues);
        var snapEnd = FindSnap(end, tolerance, cue, cues);
        switch (mode)
        {
            case 1:
                start = snapStart.Value;
                break;
            case 2:
                end = snapEnd.Value;
                break;
            default:
                if (Math.Abs(snapStart.Shift) > 0 && (Math.Abs(snapEnd.Shift) <= 0
                                                       || Math.Abs(snapStart.Shift) <= Math.Abs(snapEnd.Shift)))
                {
                    end = snapStart.Value + (end - start);
                    start = snapStart.Value;
                }
                else if (Math.Abs(snapEnd.Shift) > 0)
                {
                    start = snapEnd.Value - (end - start);
                    end = snapEnd.Value;
                }

                break;
        }

        if (start < 0)
        {
            end -= start;
            start = 0;
        }

        return (start, Math.Max(start + 0.1, end));
    }

    /// <summary>在相邻字幕边界与播放头中找最近的吸附点；直接遍历，避免每次拖动都建临时目标列表。</summary>
    private (double Value, double Shift) FindSnap(double time, double tolerance, TimelineCueSnapshot cue,
        IReadOnlyList<TimelineCueSnapshot> cues)
    {
        var best = time;
        var distance = tolerance;

        void Consider(double target)
        {
            var current = Math.Abs(target - time);
            if (current < distance)
            {
                distance = current;
                best = target;
            }
        }

        Consider(Position);
        foreach (var other in cues)
        {
            if (other.Id == cue.Id)
            {
                continue;
            }

            Consider(other.Start);
            Consider(other.End);
        }

        return (best, best - time);
    }

    private void ClampView()
    {
        var duration = Math.Max(0.1, Duration);
        var minSpan = Math.Max(MinVisibleSpan, duration / 80);
        var span = Math.Clamp(SpanSafe, minSpan, duration);
        if (Math.Abs(span - ViewSpan) > 1e-6)
        {
            SetCurrentValue(ViewSpanProperty, span);
        }

        var start = Math.Clamp(ViewStart, 0, Math.Max(0, duration - span));
        if (Math.Abs(start - ViewStart) > 1e-6)
        {
            SetCurrentValue(ViewStartProperty, start);
        }
    }

    private double TimeAt(double x) => ViewStart + x / WidthSafe * SpanSafe;

    private double XFor(double time, double width = 0)
    {
        var actualWidth = width > 0 ? width : WidthSafe;
        return (time - ViewStart) / SpanSafe * actualWidth;
    }

    private (double X, double Width) ScrollThumb(double width)
    {
        var duration = Math.Max(0.1, Duration);
        var span = Math.Clamp(SpanSafe, MinVisibleSpan, duration);
        var thumbWidth = Math.Min(width, Math.Max(16, width * span / duration));
        var x = Math.Clamp(width * ViewStart / duration, 0, Math.Max(0, width - thumbWidth));
        return (x, thumbWidth);
    }

    private static string FormatTick(double time, double step)
    {
        time = Math.Max(0, time);
        var minutes = (int)(time / 60);
        var seconds = time - minutes * 60;
        return step < 1
            ? string.Create(CultureInfo.InvariantCulture, $"{minutes}:{seconds:00.0}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{(int)seconds:00}");
    }

    /// <summary>悬停光标：取自 Assets/icons/hand-left.svg；绘制失败时回退为系统手形光标。</summary>
    private Cursor HandCursor => _handCursor ??= CreateHandCursor();

    /// <summary>抓取光标：取自 Assets/icons/hand-grab.svg；绘制失败时回退为系统手形光标。</summary>
    private Cursor GrabbingCursor => _grabbingCursor ??= CreateGrabbingCursor();

    private const double CursorBoxSize = 18;
    private const double HandCursorBoxSize = CursorBoxSize + 2;
    private const double CursorPadding = 2;
    private const double CursorOutlineWidth = 0.5;

    private const string HandCursorPath =
        "M902.351206 330.198725c-30.71616-22.3972-69.879265-6.3992-81.077865 28.796401l-53.113361 130.991626c-5.631296 12.7984-16.829896 19.1976-28.028496 19.1976-19.581552 0-33.595801-19.1976-27.964505-41.594801l47.546057-262.111236c5.567304-35.195601-11.1986-67.191601-41.978753-76.726409-30.71616-6.3992-58.744657 12.7984-67.127609 47.994001l-53.113361 242.913636c-2.815648 15.998-14.014248 25.5968-28.028496 25.5968h-2.751656c-16.829896 0-30.780152-15.998-30.780153-35.195601V131.951506c0-31.996-19.581552-60.792401-44.7944-67.191601-36.347457-6.3992-67.127609 25.5968-67.127609 63.992001v284.508436c0 19.1976-13.950256 35.195601-30.716161 35.195601H390.415198c-14.014248 0-25.212848-9.5988-27.964504-25.5968l-50.361705-242.977628c-8.382952-38.395201-44.794401-60.728409-75.510561-44.794401-28.028496 9.5988-39.227097 44.794401-33.595801 76.790401l69.943257 361.234846c5.567304 25.5968-19.581552 47.994001-41.978752 35.195601L119.089114 525.182352c-22.3972-15.998-50.361705-12.7984-69.943257 9.5988-22.3972 25.5968-22.3972 67.191601 0 92.72441l288.15598 332.502437c33.595801 41.594801 83.957505 63.928009 137.070866 63.928009h117.489314c81.141857 0 131.503562-63.992001 165.099363-153.452818l165.03537-457.222848c11.134608-28.7964 2.751656-63.928009-19.581552-83.125609z";

    private const string GrabbingCursorPath =
        "M354.986667 379.221333c0-33.962667 28.672-61.44 64.170666-61.44 15.815111 0 30.492444 5.461333 41.642667 14.677334C467.399111 304.355556 493.511111 284.444444 523.491556 284.444444c30.72 0 56.32 20.536889 62.748444 48.014223a65.991111 65.991111 0 0 1 41.642667-14.677334c35.498667 0 64.227556 27.477333 64.227555 61.44v20.138667c11.377778-8.817778 25.429333-13.653333 40.106667-13.425778 35.498667 0 64 27.477333 64.227555 61.44v4.152889c0 100.010667-17.066667 185.173333-49.095111 246.784-13.653333 25.998222-29.809778 47.616-48.014222 63.544889-26.282667 23.04-56.092444 34.588444-88.746667 34.588444H434.631111a79.872 79.872 0 0 1-19.456-4.608 159.857778 159.857778 0 0 1-33.962667-18.887111 255.374222 255.374222 0 0 1-46.08-44.032 482.474667 482.474667 0 0 1-54.328888-83.854222C245.76 577.763556 228.465778 525.141333 227.555556 484.238222c-0.853333-51.541333 25.031111-76.288 46.933333-88.234666a90.453333 90.453333 0 0 1 28.501333-8.419556c13.824-2.275556 26.510222-2.275556 37.717334-0.170667 0 0 12.288 6.883556 14.222222-8.192z";

    private static readonly IBrush CursorFillBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
    private static readonly IBrush CursorOutlineBrush = new SolidColorBrush(Color.FromArgb(0xE6, 0x1B, 0x1F, 0x27));

    private Cursor CreateHandCursor()
    {
        var scaling = GetCursorScaling();
        return CreateIconCursor(HandCursorPath, HandCursorBoxSize, scaling, new PixelPoint(
            (int)Math.Round(HandCursorBoxSize / 2 * scaling),
            (int)Math.Round(HandCursorBoxSize / 2 * scaling)));
    }

    private Cursor CreateGrabbingCursor()
    {
        var scaling = GetCursorScaling();
        return CreateIconCursor(GrabbingCursorPath, CursorBoxSize, scaling, new PixelPoint(
            (int)Math.Round(CursorBoxSize / 2 * scaling),
            (int)Math.Round(CursorBoxSize / 2 * scaling)));
    }

    private double GetCursorScaling()
    {
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        return scaling > 0 ? scaling : 1;
    }

    private static Cursor CreateIconCursor(string path, double boxSize, double scaling, PixelPoint hotSpot)
    {
        try
        {
            var geometry = Geometry.Parse(path);
            if (geometry is PathGeometry pathGeometry)
            {
                pathGeometry.FillRule = FillRule.NonZero;
            }

            var bounds = geometry.Bounds;
            var inner = boxSize - CursorPadding * 2;
            var scale = Math.Min(inner / bounds.Width, inner / bounds.Height);
            var offsetX = (boxSize - bounds.Width * scale) / 2 - bounds.X * scale;
            var offsetY = (boxSize - bounds.Height * scale) / 2 - bounds.Y * scale;
            var pixel = Math.Max(8, (int)Math.Round(boxSize * scaling));

            var bitmap = new RenderTargetBitmap(new PixelSize(pixel, pixel), new Vector(96 * scaling, 96 * scaling));
            using (var context = bitmap.CreateDrawingContext())
            using (context.PushTransform(
                       Matrix.CreateScale(scale, scale) *
                       Matrix.CreateTranslation(offsetX, offsetY)))
            {
                context.DrawGeometry(CursorFillBrush, new Pen(CursorOutlineBrush, CursorOutlineWidth / scale), geometry);
            }

            return new Cursor(bitmap, hotSpot);
        }
        catch
        {
            return new Cursor(StandardCursorType.Hand);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _cursorTopLevel = TopLevel.GetTopLevel(this);
        if (_cursorTopLevel is not null)
        {
            _cursorTopLevel.ScalingChanged += OnScalingChanged;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _edgeScrollTimer.Stop();

        if (_cursorTopLevel is not null)
        {
            _cursorTopLevel.ScalingChanged -= OnScalingChanged;
            _cursorTopLevel = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void OnScalingChanged(object? sender, EventArgs e)
    {
        _handCursor = null;
        _grabbingCursor = null;
    }

    /// <summary>主题画刷按主题变体缓存，避免每帧（尤其刻度标签）重复做资源查找。</summary>
    private IBrush ResolveBrush(string key, string fallback)
    {
        var cacheKey = (key, ActualThemeVariant);
        if (_brushCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var brush = this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush found
            ? found
            : new SolidColorBrush(Color.Parse(fallback));
        _brushCache[cacheKey] = brush;
        return brush;
    }

    private void OnApplicationPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Application.RequestedThemeVariantProperty)
        {
            // 刻度标签缓存里存有按主题解析的 FormattedText，切主题时需要重建。
            _tickCache.Clear();
            InvalidateVisual();
        }
    }
}