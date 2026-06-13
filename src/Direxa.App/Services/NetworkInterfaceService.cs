using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Direxa.App.Models;
using Microsoft.Extensions.Logging;

namespace Direxa.App.Services;

/// <summary>
/// Enumerates active network interfaces and projects them into
/// <see cref="NetworkAdapterInfo"/> records suitable for the UI and the injector.
/// </summary>
public interface INetworkInterfaceService
{
    IReadOnlyList<NetworkAdapterInfo> GetActiveAdapters();
}

/// <inheritdoc />
public sealed class NetworkInterfaceService : INetworkInterfaceService
{
    private readonly ILogger<NetworkInterfaceService> _logger;

    public NetworkInterfaceService(ILogger<NetworkInterfaceService> logger)
        => _logger = logger;

    public IReadOnlyList<NetworkAdapterInfo> GetActiveAdapters()
    {
        var results = new List<NetworkAdapterInfo>();

        NetworkInterface[] nics;
        try
        {
            nics = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException ex)
        {
            // Can happen transiently while adapters are being (re)configured.
            _logger.LogError(ex, "Failed to enumerate network interfaces.");
            return results;
        }

        foreach (var nic in nics)
        {
            try
            {
                // Skip anything that can't carry user traffic: loopback, tunnels
                // that are down, and interfaces not in the Up state.
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback
                    or NetworkInterfaceType.Tunnel)
                    continue;

                IPAddress? ipv4 = null;
                IPAddress? ipv6 = null;
                long scopeId = 0;

                IPInterfaceProperties props;
                try
                {
                    props = nic.GetIPProperties();
                }
                catch (Exception ex)
                {
                    // Some virtual adapters throw on GetIPProperties; skip them.
                    _logger.LogWarning(ex, "GetIPProperties failed for '{Name}'.", nic.Name);
                    continue;
                }

                foreach (var ua in props.UnicastAddresses)
                {
                    var addr = ua.Address;

                    if (addr.AddressFamily == AddressFamily.InterNetwork && ipv4 is null)
                    {
                        ipv4 = addr;
                    }
                    else if (addr.AddressFamily == AddressFamily.InterNetworkV6 && ipv6 is null)
                    {
                        // Prefer a routable address; ignore link-local unless it's
                        // the only one (it still needs the scope id to bind).
                        if (!addr.IsIPv6LinkLocal || ipv6 is null)
                        {
                            ipv6 = addr;
                            scopeId = addr.ScopeId;
                        }
                    }
                }

                var info = new NetworkAdapterInfo
                {
                    Id = nic.Id,
                    Name = nic.Name,
                    Description = nic.Description,
                    Type = nic.NetworkInterfaceType,
                    IPv4 = ipv4,
                    IPv6 = ipv6,
                    IPv6ScopeId = scopeId,
                    IsUp = true,
                };

                if (info.HasUsableAddress)
                {
                    results.Add(info);
                    _logger.LogInformation(
                        "Adapter '{Name}' [{Type}] v4={V4} v6={V6}",
                        info.Name, info.Type, info.IPv4, info.IPv6);
                }
            }
            catch (Exception ex)
            {
                // Never let a single bad adapter abort the whole enumeration.
                _logger.LogError(ex, "Unexpected error processing adapter '{Name}'.", nic.Name);
            }
        }

        return results;
    }
}
