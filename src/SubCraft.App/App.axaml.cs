using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using SubCraft.Services;
using SubCraft.ViewModels;
using SubCraft.Views;

namespace SubCraft;

public partial class App : Application
{
    private ServiceProvider? _services;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IAppSettingsStore, JsonSettingsStore>();
            services.AddSingleton<IThemeService, ThemeService>();
            services.AddSingleton<ILocalizationService, LocalizationService>();
            services.AddSingleton<IEditionService, EditionService>();
            services.AddSingleton<IUpdateService, UpdateService>();
            services.AddSingleton<ILinkLauncher, LinkLauncher>();
            services.AddSingleton<IFileDialogService, FileDialogService>();
            services.AddSingleton<IMediaPlaybackFactory, MediaPlaybackFactory>();
            services.AddTransient<SubtitleEditorViewModel>();
            services.AddTransient<SubtitleEditorWindow>();

            _services = services.BuildServiceProvider();
            _services.GetRequiredService<IThemeService>().Apply();

            var settingsStore = _services.GetRequiredService<IAppSettingsStore>();
            var localization = _services.GetRequiredService<ILocalizationService>();
            localization.Initialize(settingsStore.Current.Language);

            if (Resources is ResourceDictionary resources)
            {
                resources["Loc"] = new LocalizeConverter(localization);
            }

            var viewModel = _services.GetRequiredService<SubtitleEditorViewModel>();
            var window = _services.GetRequiredService<SubtitleEditorWindow>();
            window.SettingsStore = settingsStore;
            window.DataContext = viewModel;
            desktop.MainWindow = window;
            desktop.Exit += (_, _) => _services?.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}