using SubCraft.Core;

namespace SubCraft.Services;

/// <summary>ASS 导出样式（设置面板可调，不提供预览）。</summary>
public sealed class AssStyleSettings
{
    public string ColorSchemeId { get; set; } = SubtitleColorSchemes.Default.Id;

    public string FontName { get; set; } = SubtitleStyle.DefaultFontName;

    public int FontSize { get; set; } = SubtitleStyle.DefaultFontSize;

    public bool Bold { get; set; }

    public double OutlineWidth { get; set; } = SubtitleStyle.DefaultOutlineWidth;

    public double Shadow { get; set; } = SubtitleStyle.DefaultShadow;

    public int MarginVertical { get; set; } = SubtitleStyle.DefaultMarginVertical;

    public string Alignment { get; set; } = nameof(SubtitleAlignment.Bottom);

    [System.Text.Json.Serialization.JsonIgnore]
    public SubtitleColorScheme Scheme =>
        SubtitleColorSchemes.All.FirstOrDefault(scheme => string.Equals(scheme.Id, ColorSchemeId, StringComparison.OrdinalIgnoreCase))
        ?? SubtitleColorSchemes.Default;

    public SubtitleStyle ToSubtitleStyle()
    {
        var style = new SubtitleStyle
        {
            FontName = string.IsNullOrWhiteSpace(FontName) ? SubtitleStyle.DefaultFontName : FontName,
            FontSize = FontSize,
            Bold = Bold,
            OutlineWidth = OutlineWidth,
            Shadow = Shadow,
            MarginVertical = MarginVertical,
            Alignment = Enum.TryParse<SubtitleAlignment>(Alignment, true, out var alignment)
                ? alignment
                : SubtitleAlignment.Bottom
        };

        return Scheme.ApplyTo(style);
    }

    public static IReadOnlyList<string> DefaultFonts { get; } =
    [
        SubtitleStyle.DefaultFontName,
        "Microsoft YaHei",
        "SimHei",
        "SimSun",
        "Segoe UI",
        "Arial",
        "PingFang SC",
        "Noto Sans CJK SC",
        "Source Han Sans CN"
    ];
}