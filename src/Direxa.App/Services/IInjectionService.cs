using System;
using System.Net;
using Direxa.App.Models;

namespace Direxa.App.Services;

/// <summary>Outcome of a launch+inject operation.</summary>
public sealed record LaunchResult(bool Success, int ProcessId, string Message);

/// <summary>
/// Orchestrates launching a target executable bound to a chosen adapter:
/// creates the process suspended, injects the hook DLL, then resumes it.
/// </summary>
public interface IInjectionService
{
    /// <summary>
    /// Launch <paramref name="exePath"/> so that all of its outbound sockets
    /// egress via <paramref name="adapter"/>.
    /// </summary>
    /// <param name="exePath">Full path to the target .exe.</param>
    /// <param name="arguments">Command-line arguments (may be empty).</param>
    /// <param name="adapter">Adapter whose local IP the process is pinned to.</param>
    LaunchResult LaunchBound(string exePath, string arguments, NetworkAdapterInfo adapter);
}
