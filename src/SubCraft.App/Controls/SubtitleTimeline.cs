using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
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

    public static readonly StyledProperty<IReadOnlyList<TimelineCueSnapshot>?> CuesProperty =
        AvaloniaProperty.Register<SubtitleTimeline, IReadOnlyList<TimelineCueSnapshot>?>(nameof(Cues));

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

    private TimelineCueSnapshot? _dragCue;
    private int _dragMode;
    private double _dragOriginX;
    private double _dragStart;
    private double _dragEnd;
    private bool _scrubbing;
    private bool _scrollDragging;
    private double _scrollOriginX;
    private int? _hoverCueId;
    private readonly Dictionary<string, (double Width, double Height, FormattedText Text)> _labelCache = [];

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
    }

    public IReadOnlyList<TimelineCueSnapshot>? Cues
    {
        get => GetValue(CuesProperty);
        set => SetValue(CuesProperty, value);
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
        else if (change.Property == CuesProperty || change.Property == PositionProperty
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

        // 铺满整幅背景：既补齐刻度带空白处的底色，也提供完整命中面，
        // 保证刻度轴任意 x（含 0:06-0:07 这类无刻度区间）都能点击定位。
        context.DrawRectangle(background, null, new Rect(Bounds.Size));

        context.DrawRectangle(trackBrush, new Pen(border, 1),
            new Rect(0, trackTop, width, trackHeight), 8, 8);

        DrawRuler(context, width, playheadBrush);
        DrawCues(context, width, trackTop, trackHeight, blockBrush, accentBrush);
        DrawScrollbar(context, width, scrollTrack, scrollThumb);
        DrawPlayhead(context, width, trackTop, trackBottom, playheadBrush);
    }

    private void DrawRuler(DrawingContext context, double width, IBrush playheadBrush)
    {
        var steps = new[] { 0.02, 0.05, 0.1, 0.2, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600 };
        var span = SpanSafe;
        var step = steps.FirstOrDefault(value => value >= span / 9);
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
            var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Typeface.Default, 10, ResolveBrush("TextMutedBrush", "#8A93A8"));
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
        foreach (var cue in cues)
        {
            var left = XFor(cue.Start, width);
            var right = XFor(cue.End, width);
            var rect = new Rect(left, top, Math.Max(2, right - left), height);
            var fill = cue.Selected ? accentBrush : blockBrush;
            context.DrawRectangle(fill, cue.Selected ? new Pen(Brushes.White, 1.4) : null, rect, 5, 5);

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
            _scrubbing = true;
            ScrubStarted?.Invoke(this, EventArgs.Empty);
            SeekRequested?.Invoke(this, TimeAt(point.X));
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
            _dragStart = cue.Start;
            _dragEnd = cue.End;
            Cursor = new Cursor(StandardCursorType.SizeWestEast);
            e.Handled = true;
            return;
        }

        _scrubbing = true;
        ScrubStarted?.Invoke(this, EventArgs.Empty);
        SeekRequested?.Invoke(this, TimeAt(point.X));
        e.Handled = true;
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
            SeekRequested?.Invoke(this, TimeAt(point.X));
            e.Handled = true;
            return;
        }

        if (_dragCue is not { } cue)
        {
            UpdateCursor(point);
            return;
        }

        var secondsDelta = (point.X - _dragOriginX) / width * SpanSafe;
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
        e.Handled = true;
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

        _dragCue = null;
        _scrubbing = false;
        _scrollDragging = false;
        e.Pointer.Capture(null);
        UpdateCursor(e.GetPosition(this));
        InvalidateVisual();
        _ = width;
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
            Cursor = IsOnEdge(point, hit, width)
                ? new Cursor(StandardCursorType.SizeWestEast)
                : new Cursor(StandardCursorType.Cross);
        }
        else
        {
            Cursor = point.Y < TrackTop
                ? new Cursor(StandardCursorType.Hand)
                : new Cursor(StandardCursorType.Cross);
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
            Cursor = new Cursor(StandardCursorType.Arrow);
        }
    }

    private TimelineCueSnapshot? HitCue(Point point, double width)
    {
        if (Cues is not { Count: > 0 } cues || point.Y < TrackTop)
        {
            return null;
        }

        foreach (var cue in cues.Reverse())
        {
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
        var targets = new List<double> { Position };
        foreach (var other in cues)
        {
            if (other.Id == cue.Id)
            {
                continue;
            }

            targets.Add(other.Start);
            targets.Add(other.End);
        }

        var snapStart = SnapWithShift(start, targets, tolerance);
        var snapEnd = SnapWithShift(end, targets, tolerance);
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

    private static (double Value, double Shift) SnapWithShift(double time, List<double> targets, double tolerance)
    {
        var best = time;
        var distance = tolerance;
        foreach (var target in targets)
        {
            var current = Math.Abs(target - time);
            if (current < distance)
            {
                distance = current;
                best = target;
            }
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

    private IBrush ResolveBrush(string key, string fallback)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush)
        {
            return brush;
        }

        return new SolidColorBrush(Color.Parse(fallback));
    }

    private void OnApplicationPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Application.RequestedThemeVariantProperty)
        {
            InvalidateVisual();
        }
    }
}