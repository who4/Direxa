using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Direxa.App.Models;

/// <summary>
/// A process that Direxa launched bound to an adapter. Observable so the
/// Active Bindings page reflects live status (running / exited) as it changes.
/// </summary>
public sealed partial class ActiveBinding : ObservableObject
{
    public required string AppName { get; init; }
    public required string ExePath { get; init; }
    public required string AdapterName { get; init; }
    public required string BoundIp { get; init; }
    public string? IconPath { get; init; }
    public required int Pid { get; init; }
    public DateTimeOffset StartedAt { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(CanTerminate))]
    private bool _isRunning = true;

    /// <summary>Exit code once the process has ended (null while running).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private int? _exitCode;

    public string StatusText => IsRunning
        ? $"Running · PID {Pid}"
        : ExitCode is { } c ? $"Exited (code {c})" : "Exited";

    public bool CanTerminate => IsRunning;

    public string Subtitle => $"{AdapterName} · {BoundIp}";
}
