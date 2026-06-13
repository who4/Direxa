using System;
using System.Collections.Generic;
using System.Drawing;            // System.Drawing.Common (Windows-only)
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Direxa.App.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Direxa.App.Services;

public interface IInstalledAppService
{
    /// <summary>Enumerate launchable installed apps (cached after first call).</summary>
    Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(bool forceRefresh = false);
}

/// <summary>
/// Discovers installed applications by combining:
///   1. Start Menu shortcuts (.lnk) for both all-users and current-user — this is
///      the list a human recognises ("what's in my Start menu").
///   2. The registry's "App Paths" key — catches CLI/registered apps without a
///      Start Menu tile.
/// Each app's icon is extracted once to a PNG in the temp cache so the UI can
/// show it cheaply via a file URI (no async-in-converter gymnastics).
/// </summary>
public sealed class InstalledAppService : IInstalledAppService
{
    private readonly ILogger<InstalledAppService> _logger;
    private readonly string _iconCacheDir;
    private IReadOnlyList<InstalledApp>? _cache;

    public InstalledAppService(ILogger<InstalledAppService> logger)
    {
        _logger = logger;
        _iconCacheDir = Path.Combine(Path.GetTempPath(), "Direxa", "icons");
        Directory.CreateDirectory(_iconCacheDir);
    }

    public async Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(bool forceRefresh = false)
    {
        if (_cache is not null && !forceRefresh) return _cache;

        // Enumeration touches disk + registry + COM (.lnk resolution); keep it off
        // the UI thread.
        var apps = await Task.Run(Discover).ConfigureAwait(false);
        _cache = apps;
        return apps;
    }

    private IReadOnlyList<InstalledApp> Discover()
    {
        // exePath (lower) -> app, so duplicates across sources collapse.
        var byPath = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, exe, publisher) in EnumerateStartMenu().Concat(EnumerateAppPaths()))
        {
            if (string.IsNullOrWhiteSpace(exe)) continue;
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            if (!File.Exists(exe)) continue;
            if (IsNoise(exe, name)) continue;

            if (!byPath.ContainsKey(exe))
            {
                byPath[exe] = new InstalledApp
                {
                    Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(exe) : name,
                    ExePath = exe,
                    Publisher = publisher,
                    IconPath = TryExtractIcon(exe),
                };
            }
        }

        var list = byPath.Values
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        _logger.LogInformation("Discovered {Count} installed applications.", list.Count);
        return list;
    }

    // --- Source 1: Start Menu .lnk shortcuts -------------------------------
    private IEnumerable<(string name, string exe, string? publisher)> EnumerateStartMenu()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        };

        // WScript.Shell resolves a shortcut's target without hand-rolling IShellLink.
        dynamic? shell = null;
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t is not null) shell = Activator.CreateInstance(t);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WScript.Shell unavailable; skipping Start Menu scan.");
        }
        if (shell is null) yield break;

        foreach (var root in roots.Distinct())
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;

            IEnumerable<string> links;
            try
            {
                links = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to scan Start Menu root '{Root}'.", root);
                continue;
            }

            foreach (var lnk in links)
            {
                string? target = null;
                string name = Path.GetFileNameWithoutExtension(lnk);
                try
                {
                    dynamic sc = shell.CreateShortcut(lnk);
                    target = (string?)sc.TargetPath;
                }
                catch (Exception ex)
                {
                    _logger.LogTrace(ex, "Could not resolve shortcut '{Lnk}'.", lnk);
                }
                if (!string.IsNullOrWhiteSpace(target))
                    yield return (name, target!, null);
            }
        }
    }

    // --- Source 2: registry App Paths --------------------------------------
    private IEnumerable<(string name, string exe, string? publisher)> EnumerateAppPaths()
    {
        const string sub = @"Software\Microsoft\Windows\CurrentVersion\App Paths";
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            RegistryKey? root = null;
            try { root = hive.OpenSubKey(sub); }
            catch (Exception ex) { _logger.LogTrace(ex, "Open App Paths failed."); }
            if (root is null) continue;

            using (root)
            {
                foreach (var keyName in SafeSubKeyNames(root))
                {
                    if (!keyName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;

                    string? path = null;
                    try
                    {
                        using var k = root.OpenSubKey(keyName);
                        var raw = k?.GetValue(null) as string;          // (Default)
                        if (!string.IsNullOrWhiteSpace(raw))
                            path = Environment.ExpandEnvironmentVariables(raw.Trim('"'));
                    }
                    catch (Exception ex) { _logger.LogTrace(ex, "App Paths entry '{Key}' failed.", keyName); }

                    if (path is not null)
                        yield return (Path.GetFileNameWithoutExtension(keyName), path, null);
                }
            }
        }
    }

    private string[] SafeSubKeyNames(RegistryKey key)
    {
        try { return key.GetSubKeyNames(); }
        catch { return Array.Empty<string>(); }
    }

    // Filter obvious non-user-facing noise (uninstallers, system stubs).
    private static bool IsNoise(string exe, string name)
    {
        var file = Path.GetFileName(exe).ToLowerInvariant();
        if (file is "unins000.exe" or "uninstall.exe" or "setup.exe") return true;
        var n = name.ToLowerInvariant();
        return n.Contains("uninstall") || n.Contains("readme") || n.Contains("documentation");
    }

    // --- Icon extraction ----------------------------------------------------
    // Extract the associated icon once and cache it as PNG keyed by exe path.
    // Uses a STABLE hash (string.GetHashCode is randomized per-process in .NET,
    // which would defeat the on-disk cache across launches).
    private string? TryExtractIcon(string exePath)
    {
        try
        {
            var cacheFile = Path.Combine(_iconCacheDir, $"{StableHash(exePath.ToLowerInvariant())}.png");
            if (File.Exists(cacheFile)) return cacheFile;

            using var icon = Icon.ExtractAssociatedIcon(exePath);
            if (icon is null) return null;
            using var bmp = icon.ToBitmap();
            bmp.Save(cacheFile, ImageFormat.Png);
            return cacheFile;
        }
        catch (Exception ex)
        {
            _logger.LogTrace(ex, "Icon extraction failed for '{Exe}'.", exePath);
            return null;
        }
    }

    // FNV-1a 64-bit — deterministic across processes/runs, unlike GetHashCode.
    private static string StableHash(string s)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in s)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }
        return hash.ToString("X16");
    }
}
