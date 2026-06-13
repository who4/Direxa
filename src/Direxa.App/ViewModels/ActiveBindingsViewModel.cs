using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Direxa.App.Models;
using Direxa.App.Services;

namespace Direxa.App.ViewModels;

/// <summary>Drives the Active Bindings page: live view of launched bound apps.</summary>
public sealed partial class ActiveBindingsViewModel : ObservableObject
{
    private readonly IActiveBindingService _service;

    public ActiveBindingsViewModel(IActiveBindingService service) => _service = service;

    public ObservableCollection<ActiveBinding> Bindings => _service.Bindings;

    [RelayCommand]
    private void Terminate(ActiveBinding? binding)
    {
        if (binding is not null) _service.Terminate(binding);
    }
}
