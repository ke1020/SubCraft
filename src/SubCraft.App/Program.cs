using Avalonia;

namespace SubCraft;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // `subcraft --libvlc-probe`：不开窗口，只打印 LibVLC 定位与加载结果，便于排查“无法解码”。
        if (args.Length > 0 && args[0] == "--libvlc-probe")
        {
            Environment.ExitCode = Services.LibVlcProbe.Run();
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
