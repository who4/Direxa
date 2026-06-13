// ============================================================================
//  Direxa.Hook - HookEngine.h
//  ---------------------------------------------------------------------------
//  Declares the Winsock interception engine. The engine forces every outbound
//  socket created by the host process to originate from a specific local IP
//  (i.e. a specific network adapter), without the host process being aware.
//
//  Strategy (the same proven approach ForceBindIP uses):
//    * Hook connect() / WSAConnect(): immediately before the real call, bind the
//      socket to the configured local IP on port 0. Binding the *source* address
//      forces the routing layer to egress via that adapter.
//    * Hook bind(): if the host explicitly binds to INADDR_ANY / in6addr_any,
//      rewrite the address to our configured local IP so it cannot escape.
//
//  Configuration is passed in from the C# Orchestrator via environment variables
//  set on the (suspended) target process before injection:
//      DIREXA_BIND_IP_V4 = "192.168.1.50"   (optional)
//      DIREXA_BIND_IP_V6 = "fe80::1%12"     (optional; scope id supported)
// ============================================================================
#pragma once

#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>

namespace dualnet {

class HookEngine {
public:
    static HookEngine& Instance();

    // Reads configuration from the environment, installs the MinHook trampolines.
    // Returns false (and logs) if nothing could be hooked or no bind IP is set.
    bool Install();

    // Removes all hooks and tears down MinHook. Safe to call if not installed.
    void Uninstall();

    // Accessors used by the hook thunks (defined in HookEngine.cpp).
    bool   HasV4() const { return m_hasV4; }
    bool   HasV6() const { return m_hasV6; }
    const sockaddr_in&  BindV4() const { return m_bindV4; }
    const sockaddr_in6& BindV6() const { return m_bindV6; }

    // The configured-but-overridable port is always 0 (let OS pick) — exposed
    // for clarity in the thunks.
    static constexpr u_short kEphemeralPort = 0;

private:
    HookEngine() = default;
    ~HookEngine() = default;
    HookEngine(const HookEngine&) = delete;
    HookEngine& operator=(const HookEngine&) = delete;

    bool LoadConfigFromEnvironment();

    bool m_installed = false;
    bool m_hasV4 = false;
    bool m_hasV6 = false;
    sockaddr_in  m_bindV4{};
    sockaddr_in6 m_bindV6{};
};

}  // namespace dualnet
