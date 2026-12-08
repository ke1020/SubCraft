using System.Text.Json;

namespace SubCraft.Services;

/// <summary>版本档信息（嵌入资源 SubCraft.Resources.subcraft.json，构建时由 subcraft.cn.json 或 subcraft.intl.json 固化）。</summary>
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
            var json = EmbeddedConfig.ReadText("subcraft.json");
            if (json is not null)
            {
                var info = JsonSerializer.Deserialize<EditionInfo>(
                    json,
                    AppJsonContext.Default.EditionInfo);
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