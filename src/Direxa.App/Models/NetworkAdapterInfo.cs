using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;

namespace Direxa.App.Models;

/// <summary>
/// Immutable snapshot of a single usable network adapter and the local IP
/// addresses the hook engine can bind a process to. This is a plain data record;
/// the UI-facing observable wrapper lives in the ViewModel layer (MVVM).
/// </summary>
public sealed record NetworkAdapterInfo
{
    /// <summary>Stable OS identifier (GUID-like), used for matching across refreshes.</summary>
    public required string Id { get; init; }

    /// <summary>Human-friendly name, e.g. "Ethernet", "Wi-Fi".</summary>
    public required string Name { get; init; }

    /// <summary>Vendor description, e.g. "Intel(R) Wi-Fi 6 AX201".</summary>
    public required string Description { get; init; }

    public NetworkInterfaceType Type { get; init; }

    /// <summary>First usable unicast IPv4 address, or null if none.</summary>
    public IPAddress? IPv4 { get; init; }

    /// <summary>First usable unicast (preferably global) IPv6 address, or null.</summary>
    public IPAddress? IPv6 { get; init; }

    /// <summary>IPv6 scope id (zone index) required to bind link-local v6.</summary>
    public long IPv6ScopeId { get; init; }

    public bool IsUp { get; init; }

    /// <summary>Convenience for binding decisions.</summary>
    public bool HasUsableAddress => IPv4 is not null || IPv6 is not null;

    /// <summary>One-line label for list display, e.g. "Wi-Fi — 192.168.1.50".</summary>
    public string DisplayLabel
    {
        get
        {
            var addr = IPv4?.ToString() ?? IPv6?.ToString() ?? "no IP";
            return $"{Name} — {addr}";
        }
    }

    /// <summary>Segoe Fluent Icons glyph chosen by adapter type (decorative).</summary>
    public string TypeGlyph => Type switch
    {
        NetworkInterfaceType.Wireless80211 => "",                       // Wi-Fi
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx => "", // wired
        NetworkInterfaceType.Ppp or NetworkInterfaceType.Wman or NetworkInterfaceType.Wwanpp
            or NetworkInterfaceType.Wwanpp2 => "",                       // cellular/mobile
        _ => "",                                                          // generic NIC
    };

    /// <summary>Friendly adapter type, e.g. "Wi-Fi", "Ethernet".</summary>
    public string TypeLabel => Type switch
    {
        NetworkInterfaceType.Wireless80211 => "Wi-Fi",
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx => "Ethernet",
        _ => Type.ToString(),
    };

    /// <summary>Both addresses on one line for detail cards.</summary>
    public string AddressSummary
    {
        get
        {
            var parts = new System.Collections.Generic.List<string>();
            if (IPv4 is not null) parts.Add($"IPv4 {IPv4}");
            if (IPv6 is not null) parts.Add($"IPv6 {IPv6}");
            return parts.Count > 0 ? string.Join("   ·   ", parts) : "No usable address";
        }
    }
}
