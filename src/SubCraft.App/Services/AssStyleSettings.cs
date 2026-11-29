using Avalonia.Media;
using SubCraft.Core;

namespace SubCraft.Services;

/// <summary>ASS 导出样式（设置面板可调，画面区字幕按同一份样式预览）。</summary>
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

    /// <summary>Windows 常见字体的英文族名 ↔ 本地化族名，系统字体列表在中文环境返回后者。</summary>
    private static readonly Dictionary<string, string[]> FontAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft YaHei"] = ["微软雅黑"],
        ["SimHei"] = ["黑体"],
        ["SimSun"] = ["宋体"],
        ["NSimSun"] = ["新宋体"],
        ["FangSong"] = ["仿宋"],
        ["KaiTi"] = ["楷体"],
        ["DengXian"] = ["等线"],
        ["YouYuan"] = ["幼圆"],
        ["LiSu"] = ["隶书"]
    };

    /// <summary>返回字体名的本地化别名，用于把配置中的英文族名匹配到系统字体项。</summary>
    public static IReadOnlyList<string> GetFontAliases(string fontName) =>
        FontAliases.TryGetValue(fontName, out var aliases) ? aliases : [];

    /// <summary>枚举系统已安装字体；字体管理器不可用时回退到 <see cref="DefaultFonts"/>。</summary>
    public static IReadOnlyList<string> GetInstalledFonts()
    {
        try
        {
            var names = new List<string>();
            foreach (var family in FontManager.Current.SystemFonts)
            {
                if (!string.IsNullOrWhiteSpace(family.Name))
                {
                    names.Add(family.Name);
                }
            }

            if (names.Count > 0)
            {
                return names
                    .Distinct(StringComparer.CurrentCultureIgnoreCase)
                    .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray();
            }
        }
        catch
        {
            // 无头环境或字体管理器尚未初始化时忽略，使用内置候选。
        }

        return DefaultFonts;
    }

    /// <summary>系统默认字体族名；字体管理器不可用时返回平台默认字体名。</summary>
    public static string GetSystemDefaultFontName()
    {
        try
        {
            var name = FontManager.Current.DefaultFontFamily?.Name;
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
        }
        catch
        {
            // 字体管理器不可用时走平台默认值。
        }

        return SubtitleStyle.DefaultFontName;
    }
}