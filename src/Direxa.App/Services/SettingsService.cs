using System;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

namespace Direxa.App.Services;

public sealed class AppSettings
{
    public ElementTheme Theme { get; set; } = ElementTheme.Default;
    public string? LastAdapterId { get; set; }
}

public interface ISettingsService
{
    AppSettings Current { get; }
    void Save();
}

/// <summary>Tiny JSON-file settings store under %LOCALAPPDATA%\Direxa.</summary>
public sealed class SettingsService : ISettingsService
{
    private readonly ILogger<SettingsService> _logger;
    private readonly string _path;

    public AppSettings Current { get; private set; } = new();

    public SettingsService(ILogger<SettingsService> logger)
    {
        _logger = logger;
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Direxa");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "settings.json");
        Load();
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_path))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path)) ?? new();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load settings; using defaults.");
            Current = new();
        }
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(_path,
                JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save settings.");
        }
    }
}
