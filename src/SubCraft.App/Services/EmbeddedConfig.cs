using System.IO;
using System.Reflection;

namespace SubCraft.Services;

/// <summary>
/// 读取随程序集一起编译的配置资源（subcraft.json、lang/*.json）。
/// 这些 JSON 以嵌入资源形式固化进 exe，发布目录不再有可被外部替换的文件。
/// </summary>
internal static class EmbeddedConfig
{
    private const string Prefix = "SubCraft.Resources.";

    /// <summary>按逻辑名读取嵌入资源文本；不存在时返回 null。</summary>
    public static string? ReadText(string name)
    {
        var assembly = typeof(EmbeddedConfig).Assembly;
        using var stream = assembly.GetManifestResourceStream(Prefix + name);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}