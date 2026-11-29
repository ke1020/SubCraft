using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using SubCraft.Core;

namespace SubCraft.Controls;

/// <summary>
/// 视频画面层 + 字幕预览层。直接持有可变的 WriteableBitmap，并在帧版本变化时强制重绘，
/// 避免 Avalonia 的 Image 控件因 Source 引用不变而不刷新画面。
/// 字幕按 ASS 导出样式绘制：1920×1080 脚本坐标（PlayResY=1080、左右边距 60）等比换算到实际画面，
/// 含字体/字号/加粗、主色填充、描边、阴影（BackColour + 透明度）以及上中下三种对齐。
/// </summary>
public sealed class VideoSurface : Control
{
    /// <summary>与 ASS 导出的 PlayResY 保持一致，用于把脚本单位换算成像素。</summary>
    private const double ScriptHeight = 1080;

    /// <summary>与 ASS 导出的 MarginL/MarginR（各 60）一致。</summary>
    private const double ScriptMarginHorizontal = 60;

    public static readonly StyledProperty<IImage?> FrameProperty =
        AvaloniaProperty.Register<VideoSurface, IImage?>(nameof(Frame));

    public static readonly StyledProperty<int> FrameVersionProperty =
        AvaloniaProperty.Register<VideoSurface, int>(nameof(FrameVersion));

    public static readonly StyledProperty<string?> SubtitleTextProperty =
        AvaloniaProperty.Register<VideoSurface, string?>(nameof(SubtitleText));

    public static readonly StyledProperty<SubtitleStyle?> AssStyleProperty =
        AvaloniaProperty.Register<VideoSurface, SubtitleStyle?>(nameof(AssStyle));

    static VideoSurface()
    {
        AffectsRender<VideoSurface>(FrameProperty, FrameVersionProperty, SubtitleTextProperty, AssStyleProperty);
    }

    private string? _cachedText;
    private SubtitleStyle? _cachedStyle;
    private double _cachedFontSize;
    private double _cachedMaxWidth;
    private FormattedText? _cachedFormatted;
    private Geometry? _cachedGeometry;

    public IImage? Frame
    {
        get => GetValue(FrameProperty);
        set => SetValue(FrameProperty, value);
    }

    public int FrameVersion
    {
        get => GetValue(FrameVersionProperty);
        set => SetValue(FrameVersionProperty, value);
    }

    /// <summary>当前时间点显示的字幕文本（多行用换行分隔）。</summary>
    public string? SubtitleText
    {
        get => GetValue(SubtitleTextProperty);
        set => SetValue(SubtitleTextProperty, value);
    }

    /// <summary>字幕预览样式，语义与 ASS 导出样式一致。</summary>
    public SubtitleStyle? AssStyle
    {
        get => GetValue(AssStyleProperty);
        set => SetValue(AssStyleProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var area = new Rect(Bounds.Size);
        if (Frame is { } frame)
        {
            var source = frame.Size;
            if (source.Width > 0 && source.Height > 0)
            {
                var scale = Math.Min(Bounds.Width / source.Width, Bounds.Height / source.Height);
                var width = source.Width * scale;
                var height = source.Height * scale;
                area = new Rect((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height);
                context.DrawImage(frame, new Rect(source), area);
            }
        }

        DrawSubtitle(context, area);
    }

    private void DrawSubtitle(DrawingContext context, Rect area)
    {
        if (AssStyle is not { } style || string.IsNullOrWhiteSpace(SubtitleText)
            || area.Width <= 1 || area.Height <= 1)
        {
            return;
        }

        var scale = area.Height / ScriptHeight;
        if (scale <= 0)
        {
            return;
        }

        var fill = new SolidColorBrush(ParseColor(style.PrimaryColor, SubtitleStyle.DefaultPrimaryColor));
        var sideMargin = ScriptMarginHorizontal * scale;
        var fontSize = Math.Max(1, style.FontSize * scale);
        var maxWidth = Math.Max(1, area.Width - sideMargin * 2);
        var text = SubtitleText.Replace("\r\n", "\n");

        var formatted = GetTextLayout(style, text, fontSize, maxWidth, fill);
        if (formatted.Width <= 0 || formatted.Height <= 0)
        {
            return;
        }

        var geometry = GetGeometry(style, text, fontSize, maxWidth, fill);
        if (geometry is null)
        {
            return;
        }

        var margin = Math.Max(0, style.MarginVertical) * scale;
        var top = style.Alignment switch
        {
            SubtitleAlignment.Top => area.Top + margin,
            SubtitleAlignment.Middle => area.Center.Y - formatted.Height / 2,
            _ => area.Bottom - margin - formatted.Height
        };

        // 极窄画面或超长文本时避免整体溢出画面
        top = Math.Clamp(top, area.Top, Math.Max(area.Top, area.Bottom - formatted.Height));

        using var placement = context.PushTransform(
            Matrix.CreateTranslation(area.Left + sideMargin, top));

        var shadowOffset = Math.Max(0, style.Shadow) * scale;
        if (shadowOffset > 0.01)
        {
            var shadowColor = WithAlpha(ParseColor(style.BackColor, SubtitleStyle.DefaultBackColor), style.BackAlpha);
            using (context.PushTransform(Matrix.CreateTranslation(shadowOffset, shadowOffset)))
            {
                context.DrawGeometry(new SolidColorBrush(shadowColor), null, geometry);
            }
        }

        var outlineWidth = Math.Max(0, style.OutlineWidth) * scale;
        if (outlineWidth > 0.01)
        {
            var outlinePen = new Pen(
                new SolidColorBrush(ParseColor(style.OutlineColor, SubtitleStyle.DefaultOutlineColor)),
                outlineWidth)
            {
                LineJoin = PenLineJoin.Round,
                LineCap = PenLineCap.Round
            };
            context.DrawGeometry(null, outlinePen, geometry);
        }

        context.DrawGeometry(fill, null, geometry);
    }

    /// <summary>
    /// 文本布局与字形几何按（文本、样式、字号、可用宽度）缓存：
    /// 播放时每帧都会重绘，逐帧重建 FormattedText/Geometry 会明显拖慢渲染。
    /// </summary>
    private FormattedText GetTextLayout(SubtitleStyle style, string text, double fontSize, double maxWidth, IBrush fill)
    {
        var typeface = new Typeface(
            new FontFamily(string.IsNullOrWhiteSpace(style.FontName) ? SubtitleStyle.DefaultFontName : style.FontName),
            FontStyle.Normal,
            style.Bold ? FontWeight.Bold : FontWeight.Normal);

        if (_cachedFormatted is not null && IsCacheValid(style, text, fontSize, maxWidth))
        {
            return _cachedFormatted;
        }

        ResetCache();
        _cachedText = text;
        _cachedStyle = style;
        _cachedFontSize = fontSize;
        _cachedMaxWidth = maxWidth;
        _cachedFormatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, fontSize, fill)
        {
            TextAlignment = TextAlignment.Center,
            MaxTextWidth = maxWidth
        };

        return _cachedFormatted;
    }

    private Geometry? GetGeometry(SubtitleStyle style, string text, double fontSize, double maxWidth, IBrush fill)
    {
        var formatted = GetTextLayout(style, text, fontSize, maxWidth, fill);
        if (_cachedGeometry is not null)
        {
            return _cachedGeometry;
        }

        _cachedGeometry = formatted.BuildGeometry(new Point(0, 0));
        return _cachedGeometry;
    }

    private bool IsCacheValid(SubtitleStyle style, string text, double fontSize, double maxWidth)
        => _cachedStyle == style
           && string.Equals(_cachedText, text, StringComparison.Ordinal)
           && _cachedFontSize.Equals(fontSize)
           && _cachedMaxWidth.Equals(maxWidth);

    private void ResetCache()
    {
        _cachedText = null;
        _cachedStyle = null;
        _cachedFormatted = null;
        _cachedGeometry = null;
    }

    private static Color ParseColor(string? hex, string fallback)
        => Color.TryParse(SubtitleStyle.NormalizeColor(hex, fallback), out var color) ? color : Colors.White;

    private static Color WithAlpha(Color color, int alpha)
        => Color.FromArgb((byte)Math.Clamp(alpha, 0, 255), color.R, color.G, color.B);
}
