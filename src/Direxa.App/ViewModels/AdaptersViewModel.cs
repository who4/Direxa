using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Direxa.App.Models;
using Direxa.App.Services;
using Microsoft.Extensions.Logging;

namespace Direxa.App.ViewModels;

/// <summary>Drives the Adapters page: detailed cards for each active interface.</summary>
public sealed partial class AdaptersViewModel : ObservableObject
{
    private readonly INetworkInterfaceService _network;
    private readonly ILogger<AdaptersViewModel> _logger;

    public AdaptersViewModel(INetworkInterfaceService network, ILogger<AdaptersViewModel> logger)
    {
        _network = network;
        _logger = logger;
    }

    public ObservableCollection<NetworkAdapterInfo> Adapters { get; } = new();

    [ObservableProperty] private bool _isEmpty;

    public void Load() => Refresh();

    [RelayCommand]
    private void Refresh()
    {
        try
        {
            Adapters.Clear();
            foreach (var a in _network.GetActiveAdapters())
                Adapters.Add(a);
            IsEmpty = Adapters.Count == 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Adapter refresh failed.");
            IsEmpty = true;
        }
    }
}
