using System.Text.Json.Serialization;

namespace SubCraft.Services;

/// <summary>
/// AOT 友好的 JSON 源生成上下文。
/// NativeAOT 默认禁用 System.Text.Json 的反射序列化，所有泛型（反）序列化都必须走源生成。
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    WriteIndented = true)]
[JsonSerializable(typeof(EditionInfo))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class AppJsonContext : JsonSerializerContext
{
}