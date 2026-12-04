using System.Text.Json;

namespace SubCraft.Services;

/// <summary>版本档信息（来自输出目录的 subcraft.json，自 subcraft.cn.json 或 subcraft.intl.json 复制）。</summary>
public sealed record EditionInfo(
    string Edition,
    string Name,
    string Version,
    string DefaultLanguage,
    string OfficialWebsite,
    string UsageDocs,
    string GitHub,
    string Gitee,
    string UpdateManifest)
{
    public static EditionInfo Load()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "subcraft.json");
            if (File.Exists(path))
            {
                var info = JsonSerializer.Deserialize<EditionInfo>(
                    File.ReadAllText(path),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (info is not null)
                {
                    return info;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
        }

        return new EditionInfo("cn", "SubCraft", "0.0.0", "zh-CN", string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);
    }
}

public interface IEditionService
{
    EditionInfo Current { get; }
}

public sealed class EditionService : IEditionService
{
    public EditionInfo Current { get; } = EditionInfo.Load();
}