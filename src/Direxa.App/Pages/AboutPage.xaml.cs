using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Direxa.App.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Direxa.App.Pages;

public sealed partial class AboutPage : Page
{
    private readonly ISettingsService _settings;
    private bool _initializing = true;

    public AboutPage()
    {
        InitializeComponent();
        _settings = ((App)Application.Current).Services.GetRequiredService<ISettingsService>();

        // Reflect persisted theme in the radio buttons without re-triggering save.
        ThemeChoice.SelectedIndex = _settings.Current.Theme switch
        {
            ElementTheme.Light => 1,
            ElementTheme.Dark => 2,
            _ => 0,
        };
        _initializing = false;

        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"Direxa · version {ver}";
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || ThemeChoice.SelectedItem is not RadioButton rb) return;

        var theme = (rb.Tag as string) switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

        _settings.Current.Theme = theme;
        _settings.Save();
        (App.MainWindowInstance as MainWindow)?.ApplyTheme(theme);
    }

    private void OnOpenLogFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            var temp = Path.GetTempPath();
            Process.Start(new ProcessStartInfo { FileName = temp, UseShellExecute = true });
        }
        catch
        {
            // Non-fatal: opening Explorer is a convenience only.
        }
    }
}
