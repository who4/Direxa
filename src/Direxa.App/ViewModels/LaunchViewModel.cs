using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Direxa.App.Models;
using Direxa.App.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;

namespace Direxa.App.ViewModels;

/// <summary>
/// Drives the Launch page: pick an adapter, find an app (search installed apps
/// or browse for an .exe), then launch it bound to that adapter.
/// </summary>
public sealed partial class LaunchViewModel : ObservableObject
{
    private const int MaxSuggestions = 12;

    private readonly INetworkInterfaceService _network;
    private readonly IInstalledAppService _appService;
    private readonly IInjectionService _injection;
    private readonly IActiveBindingService _bindings;
    private readonly ISettingsService _settings;
    private readonly IFilePickerService _filePicker;
    private readonly ILogger<LaunchViewModel> _logger;

    private IReadOnlyList<InstalledApp> _allApps = Array.Empty<InstalledApp>();

    public LaunchViewModel(
        INetworkInterfaceService network,
        IInstalledAppService appService,
        IInjectionService injection,
        IActiveBindingService bindings,
        ISettingsService settings,
        IFilePickerService filePicker,
        ILogger<LaunchViewModel> logger)
    {
        _network = network;
        _appService = appService;
        _injection = injection;
        _bindings = bindings;
        _settings = settings;
        _filePicker = filePicker;
        _logger = logger;
    }

    public ObservableCollection<NetworkAdapterInfo> Adapters { get; } = new();
    public ObservableCollection<InstalledApp> Suggestions { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LaunchCommand))]
    private NetworkAdapterInfo? _selectedAdapter;

    [ObservableProperty]
    private string _appQuery = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LaunchCommand))]
    [NotifyPropertyChangedFor(nameof(EffectiveExePath))]
    [NotifyPropertyChangedFor(nameof(HasTarget))]
    [NotifyPropertyChangedFor(nameof(TargetDisplay))]
    private InstalledApp? _selectedApp;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LaunchCommand))]
    [NotifyPropertyChangedFor(nameof(EffectiveExePath))]
    [NotifyPropertyChangedFor(nameof(HasTarget))]
    [NotifyPropertyChangedFor(nameof(TargetDisplay))]
    private string? _manualExePath;

    [ObservableProperty]
    private string _arguments = string.Empty;

    [ObservableProperty]
    private bool _isLoadingApps;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LaunchCommand))]
    private bool _isBusy;

    // --- result InfoBar state ---
    [ObservableProperty] private bool _resultOpen;
    [ObservableProperty] private InfoBarSeverity _resultSeverity = InfoBarSeverity.Informational;
    [ObservableProperty] private string _resultTitle = string.Empty;
    [ObservableProperty] private string _resultMessage = string.Empty;

    /// <summary>The selected app wins; otherwise the manually-browsed path.</summary>
    public string? EffectiveExePath =>
        SelectedApp?.ExePath ?? (string.IsNullOrWhiteSpace(ManualExePath) ? null : ManualExePath);

    public bool HasTarget => EffectiveExePath is not null;

    public string TargetDisplay => EffectiveExePath is { } p
        ? $"{Path.GetFileName(p)}  ·  {p}"
        : "No application selected";

    // ----------------------------------------------------------------
    //  Lifecycle
    // ----------------------------------------------------------------
    public async Task InitializeAsync()
    {
        LoadAdapters();
        await LoadAppsAsync().ConfigureAwait(true);
    }

    private void LoadAdapters()
    {
        var prev = SelectedAdapter?.Id ?? _settings.Current.LastAdapterId;
        Adapters.Clear();
        foreach (var a in _network.GetActiveAdapters())
            Adapters.Add(a);

        SelectedAdapter = Adapters.Count == 0
            ? null
            : (prev is not null ? Adapters.FirstOrDefault(x => x.Id == prev) ?? Adapters[0] : Adapters[0]);
    }

    private async Task LoadAppsAsync(bool force = false)
    {
        IsLoadingApps = true;
        try
        {
            _allApps = await _appService.GetInstalledAppsAsync(force).ConfigureAwait(true);
            UpdateSuggestions(AppQuery);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load installed apps.");
        }
        finally
        {
            IsLoadingApps = false;
        }
    }

    // ----------------------------------------------------------------
    //  Search (driven from the page's AutoSuggestBox events)
    // ----------------------------------------------------------------
    public void UpdateSuggestions(string? query)
    {
        AppQuery = query ?? string.Empty;
        Suggestions.Clear();

        IEnumerable<InstalledApp> matches;
        if (string.IsNullOrWhiteSpace(query))
        {
            matches = _allApps.Take(MaxSuggestions);
        }
        else
        {
            var terms = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            matches = _allApps
                .Where(a => terms.All(t => a.SearchKey.Contains(t)))
                .OrderByDescending(a => a.Name.ToLowerInvariant().StartsWith(terms[0]))
                .Take(MaxSuggestions);
        }

        foreach (var m in matches) Suggestions.Add(m);
    }

    public void ChooseApp(InstalledApp app)
    {
        SelectedApp = app;
        ManualExePath = null;     // an explicit pick supersedes a browsed path
        AppQuery = app.Name;
    }

    partial void OnSelectedAdapterChanged(NetworkAdapterInfo? value)
    {
        if (value is not null)
        {
            _settings.Current.LastAdapterId = value.Id;
            _settings.Save();
        }
    }

    // ----------------------------------------------------------------
    //  Commands
    // ----------------------------------------------------------------
    [RelayCommand]
    private async Task RefreshAsync()
    {
        LoadAdapters();
        await LoadAppsAsync(force: true);
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        var path = await _filePicker.PickExecutableAsync();
        if (!string.IsNullOrEmpty(path))
        {
            SelectedApp = null;
            ManualExePath = path;
            AppQuery = Path.GetFileName(path);
        }
    }

    [RelayCommand(CanExecute = nameof(CanLaunch))]
    private async Task LaunchAsync()
    {
        var exe = EffectiveExePath;
        var adapter = SelectedAdapter;
        if (exe is null || adapter is null) return;

        IsBusy = true;
        ResultOpen = false;
        try
        {
            var result = await Task.Run(() => _injection.LaunchBound(exe, Arguments, adapter));

            if (result.Success)
            {
                var binding = new ActiveBinding
                {
                    AppName = SelectedApp?.Name ?? Path.GetFileNameWithoutExtension(exe),
                    ExePath = exe,
                    AdapterName = adapter.Name,
                    BoundIp = adapter.IPv4?.ToString() ?? adapter.IPv6?.ToString() ?? "—",
                    IconPath = SelectedApp?.IconPath,
                    Pid = result.ProcessId,
                    StartedAt = DateTimeOffset.Now,
                };
                _bindings.Track(binding);

                ShowResult(InfoBarSeverity.Success, "Launched",
                    $"{binding.AppName} is now running bound to {adapter.Name} ({binding.BoundIp}). " +
                    "See the Active Bindings page to manage it.");
            }
            else
            {
                ShowResult(InfoBarSeverity.Error, "Launch failed", result.Message);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "LaunchAsync failed.");
            ShowResult(InfoBarSeverity.Error, "Unexpected error", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanLaunch() => !IsBusy && SelectedAdapter is not null && HasTarget;

    private void ShowResult(InfoBarSeverity severity, string title, string message)
    {
        ResultSeverity = severity;
        ResultTitle = title;
        ResultMessage = message;
        ResultOpen = true;
    }
}
