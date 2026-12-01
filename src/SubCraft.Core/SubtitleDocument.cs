using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SubCraft.Core;

/// <summary>一条字幕：起止时间与文本。</summary>
public sealed record SubtitleCue(TimeSpan Start, TimeSpan End, string Text);

public enum SubtitleFormat
{
    Srt,
    Vtt,
    Ass
}

public static class SubtitleFormats
{
    public static SubtitleFormat FromExtension(string? path)
    {
        var extension = Path.GetExtension(path ?? string.Empty);
        return extension.Equals(".ass", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".ssa", StringComparison.OrdinalIgnoreCase)
            ? SubtitleFormat.Ass
            : extension.Equals(".vtt", StringComparison.OrdinalIgnoreCase)
                ? SubtitleFormat.Vtt
                : SubtitleFormat.Srt;
    }

    public static string Extension(SubtitleFormat format) => format switch
    {
        SubtitleFormat.Ass => ".ass",
        SubtitleFormat.Vtt => ".vtt",
        _ => ".srt"
    };

    public static bool Supports(string? path)
    {
        var extension = Path.GetExtension(path ?? string.Empty);
        return extension.Equals(".srt", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".vtt", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".ass", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".ssa", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".txt", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>时间文本的解析与格式化（hh:mm:ss.fff）。</summary>
public static class SubtitleTime
{
    private static readonly string[] Formats =
    [
        @"hh\:mm\:ss\.fff",
        @"h\:mm\:ss\.fff",
        @"hh\:mm\:ss\.ff",
        @"mm\:ss\.fff"
    ];

    public static string Format(TimeSpan value)
    {
        if (value < TimeSpan.Zero)
        {
            value = TimeSpan.Zero;
        }

        var milliseconds = (long)Math.Round(value.TotalMilliseconds, MidpointRounding.AwayFromZero);
        return TimeSpan.FromMilliseconds(milliseconds).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
    }

    public static string Format(double seconds)
        => FormatMilliseconds((long)Math.Round(Math.Max(0, seconds) * 1000, MidpointRounding.AwayFromZero));

    /// <summary>播放条每帧刷新位置文本，直接按毫秒拆字段拼字符串，省掉 TimeSpan 转换与格式解析。</summary>
    private static string FormatMilliseconds(long milliseconds)
    {
        var hours = milliseconds / 3_600_000 % 24;
        var minutes = milliseconds / 60_000 % 60;
        var seconds = milliseconds / 1_000 % 60;
        return string.Create(CultureInfo.InvariantCulture,
            $"{hours:00}:{minutes:00}:{seconds:00}.{milliseconds % 1_000:000}");
    }

    public static bool TryParse(string? text, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var normalized = text.Trim().Replace(',', '.');
        return TimeSpan.TryParseExact(normalized, Formats, CultureInfo.InvariantCulture, out value)
               || TimeSpan.TryParse(normalized, CultureInfo.InvariantCulture, out value);
    }

    internal static string FormatSrt(TimeSpan value)
    {
        var time = Clamp(value);
        return string.Create(CultureInfo.InvariantCulture,
            $"{time.Hours:00}:{time.Minutes:00}:{time.Seconds:00},{time.Milliseconds:000}");
    }

    internal static string FormatVtt(TimeSpan value)
    {
        var time = Clamp(value);
        return string.Create(CultureInfo.InvariantCulture,
            $"{time.Hours:00}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds:000}");
    }

    internal static string FormatAss(TimeSpan value)
    {
        var time = Clamp(value);
        var hours = (int)(time.TotalHours);
        return string.Create(CultureInfo.InvariantCulture,
            $"{hours}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds / 10:00}");
    }

    private static TimeSpan Clamp(TimeSpan value)
    {
        if (value <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        return TimeSpan.FromMilliseconds((long)Math.Round(value.TotalMilliseconds));
    }
}

public enum SubtitleAlignment
{
    Bottom = 2,
    Middle = 5,
    Top = 8
}

/// <summary>ASS 输出样式（默认值即 1080p 基准）。</summary>
public sealed record SubtitleStyle
{
    public static string DefaultFontName => OperatingSystem.IsWindows()
        ? "Microsoft YaHei"
        : OperatingSystem.IsMacOS()
            ? "PingFang SC"
            : "Noto Sans CJK SC";

    public const int DefaultFontSize = 54;
    public const string DefaultPrimaryColor = "#FFFFFF";
    public const string DefaultOutlineColor = "#000000";
    public const string DefaultBackColor = "#000000";
    public const int DefaultBackAlpha = 0x80;
    public const double DefaultShadow = 1;
    public const double DefaultOutlineWidth = 2.5;
    public const int DefaultMarginVertical = 48;

    public string? FontName { get; set; } = DefaultFontName;
    public int FontSize { get; set; } = DefaultFontSize;
    public bool Bold { get; set; }
    public string? PrimaryColor { get; set; } = DefaultPrimaryColor;
    public string? OutlineColor { get; set; } = DefaultOutlineColor;
    public string? BackColor { get; set; } = DefaultBackColor;
    public int BackAlpha { get; set; } = DefaultBackAlpha;
    public double Shadow { get; set; } = DefaultShadow;
    public double OutlineWidth { get; set; } = DefaultOutlineWidth;
    public int MarginVertical { get; set; } = DefaultMarginVertical;
    public SubtitleAlignment Alignment { get; set; } = SubtitleAlignment.Bottom;

    public SubtitleStyle Normalized() => new()
    {
        FontName = string.IsNullOrWhiteSpace(FontName) ? DefaultFontName : FontName.Trim(),
        FontSize = Math.Clamp(FontSize, 12, 200),
        Bold = Bold,
        PrimaryColor = NormalizeColor(PrimaryColor, DefaultPrimaryColor),
        OutlineColor = NormalizeColor(OutlineColor, DefaultOutlineColor),
        BackColor = NormalizeColor(BackColor, DefaultBackColor),
        BackAlpha = Math.Clamp(BackAlpha, 0, 255),
        Shadow = Math.Round(Math.Clamp(Shadow, 0, 20), 2),
        OutlineWidth = Math.Round(Math.Clamp(OutlineWidth, 0, 20), 2),
        MarginVertical = Math.Clamp(MarginVertical, 0, 540),
        Alignment = Enum.IsDefined(Alignment) ? Alignment : SubtitleAlignment.Bottom
    };

    public string ToAssStyleLine(string name = "Default")
    {
        var style = Normalized();
        var bold = style.Bold ? -1 : 0;
        return string.Create(CultureInfo.InvariantCulture,
            $"Style: {name},{style.FontName},{style.FontSize},{ToAssColor(style.PrimaryColor, DefaultPrimaryColor)}," +
            $"&H000000FF,{ToAssColor(style.OutlineColor, DefaultOutlineColor)}," +
            $"{ToAssColor(style.BackColor, DefaultBackColor, style.BackAlpha)}," +
            $"{bold},0,0,0,100,100,0,0,1,{style.OutlineWidth:0.##},{style.Shadow:0.##},{(int)style.Alignment},60,60," +
            $"{style.MarginVertical},1");
    }

    public static string ToAssColor(string? hex, string fallback, int alpha)
    {
        var opaque = ToAssColor(hex, fallback);
        var clamped = Math.Clamp(alpha, 0, 255);
        return string.Create(CultureInfo.InvariantCulture, $"&H{clamped:X2}{opaque[4..]}");
    }

    public static string ToAssColor(string? hex, string fallback = DefaultPrimaryColor)
    {
        var text = NormalizeColor(hex, fallback).TrimStart('#');
        var value = int.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var r = (value >> 16) & 0xFF;
        var g = (value >> 8) & 0xFF;
        var b = value & 0xFF;
        return string.Create(CultureInfo.InvariantCulture, $"&H00{b:X2}{g:X2}{r:X2}");
    }

    public static string NormalizeColor(string? hex, string fallback = DefaultPrimaryColor)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        var text = hex.Trim();
        if (text.StartsWith('#'))
        {
            text = text[1..];
        }

        return text.Length == 6
               && int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)
            ? "#" + text.ToUpperInvariant()
            : fallback;
    }
}

public sealed record SubtitleColorScheme
{
    public required string Id { get; init; }
    public required string PrimaryColor { get; init; }
    public required string OutlineColor { get; init; }
    public string BackColor { get; init; } = SubtitleStyle.DefaultBackColor;
    public int BackAlpha { get; init; } = SubtitleStyle.DefaultBackAlpha;
    public double Shadow { get; init; } = SubtitleStyle.DefaultShadow;

    public SubtitleStyle ApplyTo(SubtitleStyle style) => style with
    {
        PrimaryColor = PrimaryColor,
        OutlineColor = OutlineColor,
        BackColor = BackColor,
        BackAlpha = BackAlpha,
        Shadow = Shadow
    };
}

public static class SubtitleColorSchemes
{
    public static IReadOnlyList<SubtitleColorScheme> All { get; } =
    [
        new() { Id = "white-black", PrimaryColor = "#FFFFFF", OutlineColor = "#000000" },
        new() { Id = "white-black-flat", PrimaryColor = "#FFFFFF", OutlineColor = "#000000", Shadow = 0 },
        new() { Id = "yellow-black", PrimaryColor = "#FFFF00", OutlineColor = "#000000" },
        new() { Id = "yellow-red", PrimaryColor = "#FFFF00", OutlineColor = "#FF0000" },
        new() { Id = "white-red", PrimaryColor = "#FFFFFF", OutlineColor = "#FF0000" },
        new() { Id = "white-blue", PrimaryColor = "#FFFFFF", OutlineColor = "#0000FF" },
        new() { Id = "black-white", PrimaryColor = "#000000", OutlineColor = "#FFFFFF" },
        new() { Id = "green-black", PrimaryColor = "#00FF00", OutlineColor = "#000000" }
    ];

    public static SubtitleColorScheme Default { get; } = All[0];
}

/// <summary>SRT / VTT / ASS 的读取与导出。</summary>
public static class SubtitleDocument
{
    private const string SrtPattern =
        @"^\s*(?<sh>\d+):(?<sm>\d{1,2}):(?<ss>\d{1,2})[,.:](?<sf>\d{1,3})\s*-+>\s*" +
        @"(?<eh>\d+):(?<em>\d{1,2}):(?<es>\d{1,2})[,.:](?<ef>\d{1,3})";

    private static readonly Regex SrtTimecode = new(SrtPattern, RegexOptions.Compiled);
    private static readonly Regex AssOverrideTag = new(@"\{[^}]*\}", RegexOptions.Compiled);

    public static async Task<IReadOnlyList<SubtitleCue>> ReadAsync(string path, bool preserveLineBreaks = true,
        CancellationToken cancellationToken = default)
    {
        var content = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        return Parse(path, content, preserveLineBreaks);
    }

    public static IReadOnlyList<SubtitleCue> Parse(string path, string content, bool preserveLineBreaks = true)
    {
        if (string.IsNullOrEmpty(content))
        {
            return [];
        }

        content = content.TrimStart('\uFEFF');
        var extension = Path.GetExtension(path);
        return extension.Equals(".ass", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".ssa", StringComparison.OrdinalIgnoreCase)
            ? ParseAss(content, preserveLineBreaks)
            : ParseSrt(content, preserveLineBreaks);
    }

    public static string ToSrt(IReadOnlyList<SubtitleCue> cues)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < cues.Count; i++)
        {
            var cue = cues[i];
            builder.Append(i + 1).Append('\n');
            builder.Append(SubtitleTime.FormatSrt(cue.Start)).Append(" --> ")
                .Append(SubtitleTime.FormatSrt(cue.End)).Append('\n');
            builder.Append(cue.Text).Append("\n\n");
        }

        return builder.ToString();
    }

    public static string ToVtt(IReadOnlyList<SubtitleCue> cues)
    {
        var builder = new StringBuilder("WEBVTT\n\n");
        foreach (var cue in cues)
        {
            builder.Append(SubtitleTime.FormatVtt(cue.Start)).Append(" --> ")
                .Append(SubtitleTime.FormatVtt(cue.End)).Append('\n');
            builder.Append(cue.Text).Append("\n\n");
        }

        return builder.ToString();
    }

    public static string ToAss(IReadOnlyList<SubtitleCue> cues, string title = "SubCraft", SubtitleStyle? style = null)
    {
        var builder = new StringBuilder();
        builder.Append("[Script Info]\n");
        builder.Append("; Generated by SubCraft\n");
        builder.Append("Title: ").Append(title.Replace('\n', ' ')).Append('\n');
        builder.Append("ScriptType: v4.00+\n");
        builder.Append("WrapStyle: 0\n");
        builder.Append("PlayResX: 1920\n");
        builder.Append("PlayResY: 1080\n");
        builder.Append("ScaledBorderAndShadow: yes\n\n");
        builder.Append("[V4+ Styles]\n");
        builder.Append("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, "
                       + "BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, "
                       + "BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\n");
        builder.Append((style ?? new SubtitleStyle()).ToAssStyleLine()).Append("\n\n");
        builder.Append("[Events]\n");
        builder.Append("Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n");
        foreach (var cue in cues)
        {
            builder.Append("Dialogue: 0,").Append(SubtitleTime.FormatAss(cue.Start)).Append(',')
                .Append(SubtitleTime.FormatAss(cue.End)).Append(",Default,,0,0,0,,")
                .Append(EscapeAssText(cue.Text)).Append('\n');
        }

        return builder.ToString();
    }

    public static string Serialize(IReadOnlyList<SubtitleCue> cues, SubtitleFormat format, string title,
        SubtitleStyle? style = null) => format switch
    {
        SubtitleFormat.Ass => ToAss(cues, title, style),
        SubtitleFormat.Vtt => ToVtt(cues),
        _ => ToSrt(cues)
    };

    private static IReadOnlyList<SubtitleCue> ParseSrt(string content, bool preserveLineBreaks = true)
    {
        var lines = SplitLines(content);
        var cues = new List<SubtitleCue>();
        var cursor = 0;

        while (cursor < lines.Length)
        {
            var line = lines[cursor].Trim();
            if (line.Length == 0)
            {
                cursor++;
                continue;
            }

            Match match;
            if (SrtTimecode.Match(line) is { Success: true } inline)
            {
                match = inline;
                cursor++;
            }
            else if (IsIndexLine(line) && cursor + 1 < lines.Length
                                       && SrtTimecode.Match(lines[cursor + 1].Trim()) is { Success: true } next)
            {
                match = next;
                cursor += 2;
            }
            else
            {
                cursor++;
                continue;
            }

            var body = new StringBuilder();
            while (cursor < lines.Length)
            {
                var part = lines[cursor].Trim();
                if (part.Length == 0)
                {
                    cursor++;
                    break;
                }

                if (SrtTimecode.IsMatch(part) || (IsIndexLine(part) && cursor + 1 < lines.Length
                        && SrtTimecode.IsMatch(lines[cursor + 1].Trim())))
                {
                    break;
                }

                cursor++;
                if (body.Length > 0)
                {
                    body.Append(preserveLineBreaks ? '\n' : ' ');
                }

                body.Append(part);
            }

            AddCue(cues, ReadSrtTime(match), ReadSrtTime(match, end: true), body.ToString());
        }

        return cues;
    }

    private static IReadOnlyList<SubtitleCue> ParseAss(string content, bool preserveLineBreaks = true)
    {
        var lines = SplitLines(content);
        var cues = new List<SubtitleCue>();
        var inEvents = false;
        string[]? format = null;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith('['))
            {
                inEvents = line.StartsWith("[Events]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inEvents)
            {
                continue;
            }

            if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
            {
                format = line[7..].Split(',').Select(part => part.Trim()).ToArray();
                continue;
            }

            if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fields = SplitAssFields(line[9..].Trim());
            var startIndex = FieldIndex(format, "Start", 1);
            var endIndex = FieldIndex(format, "End", 2);
            var textIndex = FieldIndex(format, "Text", 9);
            if (startIndex >= fields.Length || endIndex >= fields.Length || textIndex >= fields.Length)
            {
                continue;
            }

            if (!TryParseAssTime(fields[startIndex], out var start)
                || !TryParseAssTime(fields[endIndex], out var end))
            {
                continue;
            }

            AddCue(cues, start, end, CleanAssText(fields[textIndex], preserveLineBreaks));
        }

        return cues;
    }

    private static string[] SplitAssFields(string payload)
    {
        var parts = payload.Split(',');
        if (parts.Length <= 10)
        {
            return parts;
        }

        return [.. parts[..9], string.Join(',', parts[9..])];
    }

    private static int FieldIndex(string[]? format, string name, int fallback)
    {
        if (format is null)
        {
            return fallback;
        }

        for (var i = 0; i < format.Length; i++)
        {
            if (format[i].Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return fallback;
    }

    private static string CleanAssText(string text, bool preserveLineBreaks = true)
    {
        var lineBreak = preserveLineBreaks ? "\n" : " ";
        text = AssOverrideTag.Replace(text, string.Empty);
        return text.Replace("\\N", lineBreak, StringComparison.Ordinal)
            .Replace("\\n", lineBreak, StringComparison.Ordinal)
            .Replace("\\h", " ", StringComparison.Ordinal)
            .Trim();
    }

    private static bool TryParseAssTime(string text, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        var parts = text.Trim().Split(':');
        if (parts.Length < 3)
        {
            return false;
        }

        if (!int.TryParse(parts[^3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
            || !int.TryParse(parts[^2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)
            || !double.TryParse(parts[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            || hours < 0 || minutes < 0 || seconds < 0)
        {
            return false;
        }

        value = TimeSpan.FromSeconds(hours * 3600d + minutes * 60d + seconds);
        return true;
    }

    private static bool IsIndexLine(string line)
        => int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);

    private static TimeSpan ReadSrtTime(Match match, bool end = false)
    {
        var prefix = end ? "e" : "s";
        var hours = int.Parse(match.Groups[prefix + "h"].Value, CultureInfo.InvariantCulture);
        var minutes = int.Parse(match.Groups[prefix + "m"].Value, CultureInfo.InvariantCulture);
        var seconds = int.Parse(match.Groups[prefix + "s"].Value, CultureInfo.InvariantCulture);
        var fraction = match.Groups[prefix + "f"].Value;
        var milliseconds = fraction.Length switch
        {
            1 => int.Parse(fraction, CultureInfo.InvariantCulture) * 100,
            2 => int.Parse(fraction, CultureInfo.InvariantCulture) * 10,
            _ => int.Parse(fraction[..3], CultureInfo.InvariantCulture)
        };
        return new TimeSpan(0, hours, minutes, seconds, milliseconds);
    }

    private static void AddCue(List<SubtitleCue> cues, TimeSpan start, TimeSpan end, string text)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        if (start < TimeSpan.Zero)
        {
            start = TimeSpan.Zero;
        }

        if (end <= start)
        {
            end = start + TimeSpan.FromMilliseconds(100);
        }

        cues.Add(new SubtitleCue(start, end, text));
    }

    private static string[] SplitLines(string content)
        => content.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

    private static string EscapeAssText(string text)
        => text.Replace("{", "\\{", StringComparison.Ordinal)
            .Replace("}", "\\}", StringComparison.Ordinal)
            .Replace("\r\n", "\\N", StringComparison.Ordinal)
            .Replace("\n", "\\N", StringComparison.Ordinal);
}