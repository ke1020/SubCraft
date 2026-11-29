using System.Text.Json;
using Avalonia;
using Avalonia.Controls;

namespace SubCraft.Services;

public sealed record LanguageOption(string Code, string DisplayName);

public interface ILocalizationService
{
    string Language { get; }

    IReadOnlyList<LanguageOption> Options { get; }

    event EventHandler? LanguageChanged;

    void Initialize(string? preferredLanguage);

    void Apply(string language);

    string Get(string key);
}

/// <summary>
/// 轻量本地化：语言表为 lang/*.json，运行时注入 ResourceDictionary，
/// XAML 用 DynamicResource 绑定，代码用 Get(key) 取文案。
/// </summary>
public sealed class LocalizationService : ILocalizationService
{
    private static readonly LanguageOption[] LanguageOptions =
    [
        new("zh-CN", "中文"),
        new("en-US", "English")
    ];

    private readonly Dictionary<string, Dictionary<string, string>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _appliedKeys = [];
    private Dictionary<string, string> _current = new(StringComparer.OrdinalIgnoreCase);

    public string Language { get; private set; } = "zh-CN";

    public IReadOnlyList<LanguageOption> Options => LanguageOptions;

    public event EventHandler? LanguageChanged;

    public void Initialize(string? preferredLanguage)
    {
        var language = !string.IsNullOrWhiteSpace(preferredLanguage)
            ? preferredLanguage!
            : ReadEditionLanguage() ?? "zh-CN";

        Apply(language);
    }

    public void Apply(string language)
    {
        var normalized = Normalize(language);
        var strings = Load(normalized);

        if (Application.Current is { } application && application.Resources is ResourceDictionary resources)
        {
            foreach (var key in _appliedKeys)
            {
                resources.Remove(key);
            }

            _appliedKeys.Clear();

            foreach (var (key, value) in strings)
            {
                resources[key] = value;
                _appliedKeys.Add(key);
            }
        }

        _current = strings;
        Language = normalized;
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    public string Get(string key)
        => _current.TryGetValue(key, out var value) ? value : key;

    private static string Normalize(string language)
        => language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-US" : "zh-CN";

    private static string? ReadEditionLanguage()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "subcraft.json");
            if (!File.Exists(path))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.TryGetProperty("defaultLanguage", out var value)
                ? value.GetString()
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    private Dictionary<string, string> Load(string language)
    {
        if (_cache.TryGetValue(language, out var cached))
        {
            return cached;
        }

        var directory = Path.Combine(AppContext.BaseDirectory, "lang");
        var path = Path.Combine(directory, language + ".json");
        if (!File.Exists(path))
        {
            path = Path.Combine(directory, "zh-CN.json");
        }

        Dictionary<string, string> strings = [];
        try
        {
            if (File.Exists(path))
            {
                strings = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))
                          ?? [];
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
        }

        _cache[language] = strings;
        return strings;
    }
}