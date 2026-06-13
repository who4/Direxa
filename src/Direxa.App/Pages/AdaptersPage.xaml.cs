using Direxa.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Direxa.App.Pages;

public sealed partial class AdaptersPage : Page
{
    public AdaptersViewModel ViewModel { get; }

    public AdaptersPage()
    {
        InitializeComponent();
        ViewModel = ((App)Application.Current).Services.GetRequiredService<AdaptersViewModel>();
        Loaded += (_, _) => ViewModel.Load();
    }
}
