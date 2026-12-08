using Avalonia;

namespace SubCraft;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // `subcraft --libvlc-probe [媒体文件]`：不开窗口，打印 LibVLC 定位与加载结果；
        // 带媒体文件时再实际解一段画面，便于排查“无法解码”。
        if (args.Length > 0 && args[0] == "--libvlc-probe")
        {
            Environment.ExitCode = Services.LibVlcProbe.Run(args.Length > 1 ? args[1] : null);
            return;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
