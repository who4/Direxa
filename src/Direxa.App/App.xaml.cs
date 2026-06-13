using System;
using Direxa.App.Services;
using Direxa.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

namespace Direxa.App;

/// <summary>
/// Application entry point and composition root. Builds the DI container
/// (services + viewmodels) and shows the shell window.
/// </summary>
public partial class App : Application
{
    public IServiceProvider Services { get; }

    /// <summary>The active shell window — used by services needing its HWND and by pages.</summary>
    public static Window? MainWindowInstance { get; private set; }

    public App()
    {
        InitializeComponent();
        Services = ConfigureServices();
    }

    private static IServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        services.AddLogging(builder =>
        {
            builder.AddDebug();
            builder.SetMinimumLevel(LogLevel.Information);
        });

        // Core services (singletons: shared state / caches).
        services.AddSingleton<INetworkInterfaceService, NetworkInterfaceService>();
        services.AddSingleton<IInjectionService, InjectionService>();
        services.AddSingleton<IInstalledAppService, InstalledAppService>();
        services.AddSingleton<IActiveBindingService, ActiveBindingService>();
        services.AddSingleton<ISettingsService, SettingsService>();

        // File picker needs the live window handle; resolve it lazily.
        services.AddSingleton<IFilePickerService>(sp =>
            new FilePickerService(
                () =>
                {
                    var w = MainWindowInstance
                        ?? throw new InvalidOperationException("MainWindow not created yet.");
                    return WinRT.Interop.WindowNative.GetWindowHandle(w);
                },
                sp.GetRequiredService<ILogger<FilePickerService>>()));

        // ViewModels (transient: fresh per page instance).
        services.AddTransient<LaunchViewModel>();
        services.AddTransient<AdaptersViewModel>();
        services.AddTransient<ActiveBindingsViewModel>();

        return services.BuildServiceProvider();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var window = new MainWindow();
        MainWindowInstance = window;
        window.Activate();
    }
}
