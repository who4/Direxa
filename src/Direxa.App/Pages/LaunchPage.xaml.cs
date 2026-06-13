using System;
using Direxa.App.Models;
using Direxa.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Direxa.App.Pages;

public sealed partial class LaunchPage : Page
{
    public LaunchViewModel ViewModel { get; }

    public LaunchPage()
    {
        InitializeComponent();
        ViewModel = ((App)Application.Current).Services.GetRequiredService<LaunchViewModel>();
        Loaded += async (_, _) => await ViewModel.InitializeAsync();
    }

    // Live-filter as the user types (ignore programmatic text changes).
    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            ViewModel.UpdateSuggestions(sender.Text);
    }

    private void OnSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is InstalledApp app)
            ViewModel.ChooseApp(app);
    }

    private void OnQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is InstalledApp chosen)
            ViewModel.ChooseApp(chosen);
        else if (ViewModel.Suggestions.Count > 0)
            ViewModel.ChooseApp(ViewModel.Suggestions[0]);
    }

    private async void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.BrowseCommand.ExecuteAsync(null);
        // Reflect the browsed filename in the search box.
        AppSearchBox.Text = ViewModel.AppQuery;
    }

    private async void OnTipsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Tips",
            CloseButtonText = "Got it",
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text =
                    "• Binding pins the app's source IP to the chosen adapter; if there's no route " +
                    "to a destination through that adapter, that connection won't succeed.\n\n" +
                    "• The app is started fresh and bound from launch — already-running apps aren't " +
                    "affected.\n\n" +
                    "• This build binds 64-bit apps. A 32-bit target is detected and reported rather " +
                    "than mis-injected.\n\n" +
                    "• Can't find an app in search? Use Browse .exe to point at it directly.",
            },
        };
        await dialog.ShowAsync();
    }
}
