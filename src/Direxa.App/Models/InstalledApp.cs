namespace Direxa.App.Models;

/// <summary>
/// A discovered, launchable installed application. Discovered from Start Menu
/// shortcuts and the registry's App Paths; <see cref="IconPath"/> points at a PNG
/// extracted to the per-user temp cache (null if extraction failed).
/// </summary>
public sealed record InstalledApp
{
    public required string Name { get; init; }
    public required string ExePath { get; init; }
    public string? IconPath { get; init; }
    public string? Publisher { get; init; }

    /// <summary>Lower-cased haystack used for fast substring search.</summary>
    public string SearchKey => $"{Name} {System.IO.Path.GetFileName(ExePath)}".ToLowerInvariant();
}
