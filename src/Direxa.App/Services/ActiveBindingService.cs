using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading;
using Direxa.App.Models;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;

namespace Direxa.App.Services;

/// <summary>
/// Tracks processes Direxa launched bound to an adapter, keeps their
/// running/exited status live, and can terminate them. Singleton: the Launch
/// page adds entries, the Active Bindings page observes the same collection.
/// </summary>
public interface IActiveBindingService
{
    ObservableCollection<ActiveBinding> Bindings { get; }
    void Track(ActiveBinding binding);
    bool Terminate(ActiveBinding binding);
}

public sealed class ActiveBindingService : IActiveBindingService, IDisposable
{
    private readonly ILogger<ActiveBindingService> _logger;
    private readonly Timer _poll;
    private DispatcherQueue? _ui;

    public ObservableCollection<ActiveBinding> Bindings { get; } = new();

    public ActiveBindingService(ILogger<ActiveBindingService> logger)
    {
        _logger = logger;
        // Poll process liveness every 2s. Lightweight: only checks running entries.
        _poll = new Timer(_ => PollOnce(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    public void Track(ActiveBinding binding)
    {
        // Captured from the UI thread (Launch happens there) so status updates can
        // be marshalled back later.
        _ui ??= DispatcherQueue.GetForCurrentThread();
        Bindings.Insert(0, binding);
        _logger.LogInformation("Tracking PID {Pid} ({App}).", binding.Pid, binding.AppName);
    }

    public bool Terminate(ActiveBinding binding)
    {
        try
        {
            using var p = Process.GetProcessById(binding.Pid);
            p.Kill(entireProcessTree: true);
            _logger.LogInformation("Terminated PID {Pid}.", binding.Pid);
            return true;
        }
        catch (ArgumentException)
        {
            // Already gone — reflect that.
            MarkExited(binding, null);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to terminate PID {Pid}.", binding.Pid);
            return false;
        }
    }

    private void PollOnce()
    {
        foreach (var b in Bindings)
        {
            if (!b.IsRunning) continue;
            try
            {
                using var p = Process.GetProcessById(b.Pid);
                if (p.HasExited) MarkExited(b, p.ExitCode);
            }
            catch (ArgumentException)
            {
                MarkExited(b, null); // process id no longer exists
            }
            catch (Exception ex)
            {
                _logger.LogTrace(ex, "Poll failed for PID {Pid}.", b.Pid);
            }
        }
    }

    private void MarkExited(ActiveBinding b, int? exitCode)
    {
        void Apply()
        {
            b.ExitCode = exitCode;
            b.IsRunning = false;
        }

        if (_ui is not null && !_ui.HasThreadAccess)
            _ui.TryEnqueue(Apply);
        else
            Apply();
    }

    public void Dispose() => _poll.Dispose();
}
