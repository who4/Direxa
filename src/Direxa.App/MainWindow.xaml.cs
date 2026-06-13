using System;
using System.Collections.Generic;
using System.IO;
using Direxa.App.Pages;
using Direxa.App.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using WinRT.Interop;

namespace Direxa.App;

/// <summary>
/// Shell window: solid theme-aware background (reliable in light/dark, including
/// when elevated), a custom title bar with the app logo, and a NavigationView
/// that drives a Frame between the app's pages. Holds no business logic (MVVM).
/// </summary>
public sealed partial class MainWindow : Window
{
    private static readonly Dictionary<string, Type> s_pages = new()
    {
        ["launch"] = typeof(LaunchPage),
        ["adapters"] = typeof(AdaptersPage),
        ["active"] = typeof(ActiveBindingsPage),
        ["about"] = typeof(AboutPage),
    };

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        TrySetWindowIcon();

        // Apply the persisted theme immediately. The root uses a solid theme
        // background brush, so the window is correct in both themes (no white).
        var settings = ((App)Application.Current).Services.GetRequiredService<ISettingsService>();
        ApplyTheme(settings.Current.Theme);

        // Land on the Launch page.
        ContentFrame.Navigate(typeof(LaunchPage), null, new EntranceNavigationTransitionInfo());
    }

    /// <summary>Re-theme the whole UI (called from the About page).</summary>
    public void ApplyTheme(ElementTheme theme) => RootElement.RequestedTheme = theme;

    private void TrySetWindowIcon()
    {
        try
        {
            var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "Direxa.ico");
            if (!File.Exists(ico)) return;
            var hwnd = WindowNative.GetWindowHandle(this);
            var id = Win32Interop.GetWindowIdFromWindow(hwnd);
            AppWindow.GetFromWindowId(id).SetIcon(ico);
        }
        catch
        {
            // Non-fatal: a missing icon must not stop the app from launching.
        }
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item) return;
        if (item.Tag is not string tag || !s_pages.TryGetValue(tag, out var pageType)) return;
        if (ContentFrame.CurrentSourcePageType == pageType) return;

        ContentFrame.Navigate(pageType, null, new EntranceNavigationTransitionInfo());
    }
}
