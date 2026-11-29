using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace SubCraft.Services;

public interface ILinkLauncher
{
    Task<bool> OpenAsync(string url);
}

/// <summary>用系统默认浏览器打开链接。</summary>
public sealed class LinkLauncher : ILinkLauncher
{
    public async Task<bool> OpenAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var window = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        var launcher = window?.Launcher;
        return launcher is not null && await launcher.LaunchUriAsync(uri);
    }
}