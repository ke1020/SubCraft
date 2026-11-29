using System.Text;
using SubCraft.Installer;

try
{
    Console.OutputEncoding = Encoding.UTF8;
}
catch (IOException)
{
}

return await Cli.RunAsync(args);

internal static class Cli
{
    public static async Task<int> RunAsync(string[] args)
    {
        var root = LibVlcCatalog.DefaultRoot;
        var force = false;
        var positional = new List<string>();

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--root" when index + 1 < args.Length:
                    root = Path.GetFullPath(args[++index]);
                    break;
                case "--force":
                    force = true;
                    break;
                case "-h" or "--help" or "help":
                    PrintHelp();
                    return 0;
                default:
                    positional.Add(args[index]);
                    break;
            }
        }

        var command = positional.Count > 0 ? positional[0].ToLowerInvariant() : "install";
        var targetArgument = positional.Count > 1 ? positional[1] : null;

        return command switch
        {
            "list" => PrintList(),
            "install" => await InstallAsync(targetArgument, root, force),
            "clean" => await CleanAsync(targetArgument, root),
            _ => Unknown(command)
        };
    }

    private static async Task<int> InstallAsync(string? targetArgument, string root, bool force)
    {
        var targets = ResolveTargets(targetArgument, out var error);
        if (targets is null)
        {
            Console.Error.WriteLine(error);
            return 1;
        }

        Console.WriteLine($"安装根目录：{root}");
        var installer = new LibVlcInstaller(Console.WriteLine);
        var failed = 0;

        foreach (var target in targets)
        {
            var result = await installer.InstallAsync(target, root, force);
            if (result.Outcome == InstallOutcome.Failed)
            {
                failed++;
            }
        }

        return failed == 0 ? 0 : 1;
    }

    private static async Task<int> CleanAsync(string? targetArgument, string root)
    {
        var targets = ResolveTargets(targetArgument, out var error);
        if (targets is null)
        {
            Console.Error.WriteLine(error);
            return 1;
        }

        var installer = new LibVlcInstaller(Console.WriteLine);
        foreach (var target in targets.Where(item => item.Kind == LibVlcInstallKind.NuGetPackage))
        {
            await installer.CleanAsync(target, root);
        }

        return 0;
    }

    private static IReadOnlyList<LibVlcTarget>? ResolveTargets(string? argument, out string? error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(argument) || argument.Equals("current", StringComparison.OrdinalIgnoreCase))
        {
            var rid = LibVlcCatalog.DetectRid();
            var current = rid is null ? null : LibVlcCatalog.Find(rid);
            if (current is null)
            {
                error = "无法识别当前平台，请显式指定 RID，例如：install win-x64";
                return null;
            }

            return [current];
        }

        if (argument.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return LibVlcCatalog.All;
        }

        var target = LibVlcCatalog.Find(argument);
        if (target is null)
        {
            error = $"未知 RID：{argument}。可用：{string.Join(", ", LibVlcCatalog.All.Select(item => item.Rid))}";
            return null;
        }

        return [target];
    }

    private static int PrintList()
    {
        var current = LibVlcCatalog.DetectRid();
        Console.WriteLine("可安装的 LibVLC 目标：");

        foreach (var target in LibVlcCatalog.All)
        {
            var kind = target.Kind == LibVlcInstallKind.NuGetPackage ? "NuGet" : "系统包";
            var version = target.Version.Length > 0 ? target.Version : "-";
            var source = target.PackageId.Length > 0 ? target.PackageId : target.Note;
            var marker = string.Equals(target.Rid, current, StringComparison.OrdinalIgnoreCase) ? "  ← 当前平台" : string.Empty;
            Console.WriteLine($"  - {target.Rid}  ({kind} {version})  {source}{marker}");
        }

        Console.WriteLine($"默认安装目录：{LibVlcCatalog.DefaultRoot}");
        return 0;
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"未知命令：{command}");
        PrintHelp();
        return 1;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            SubCraft.Installer —— 下载并安装 LibVLC 原生运行时（编辑器不引用这些二进制）

            用法：
              SubCraft.Installer list                  列出可用平台与版本
              SubCraft.Installer install [rid|all]     安装指定平台（默认当前平台）
              SubCraft.Installer clean [rid|all]       删除已安装的运行时

            选项：
              --root <目录>   指定安装根目录（默认 %LOCALAPPDATA%/SubCraft/runtime/libvlc）
              --force         忽略已有安装，强制重新下载并覆盖
              -h, --help      显示本帮助
            """);
    }
}