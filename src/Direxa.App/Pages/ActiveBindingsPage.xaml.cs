using System.Collections.Specialized;
using Direxa.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Direxa.App.Pages;

public sealed partial class ActiveBindingsPage : Page
{
    public ActiveBindingsViewModel ViewModel { get; }

    public ActiveBindingsPage()
    {
        InitializeComponent();
        ViewModel = ((App)Application.Current).Services.GetRequiredService<ActiveBindingsViewModel>();

        ViewModel.Bindings.CollectionChanged += OnBindingsChanged;
        Loaded += (_, _) => UpdateEmptyState();
        Unloaded += (_, _) => ViewModel.Bindings.CollectionChanged -= OnBindingsChanged;
    }

    private void OnBindingsChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateEmptyState();

    private void UpdateEmptyState()
        => EmptyState.Visibility = ViewModel.Bindings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
}
