using System.Globalization;
using Avalonia.Data.Converters;

namespace SubCraft.Services;

/// <summary>把本地化 key 转成当前语言文案；绑定源为 ViewModel 的 Language 属性，语言切换时重新求值。</summary>
public sealed class LocalizeConverter : IValueConverter
{
    private readonly ILocalizationService _localization;

    public LocalizeConverter(ILocalizationService localization) => _localization = localization;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => parameter is string key ? _localization.Get(key) : value;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}