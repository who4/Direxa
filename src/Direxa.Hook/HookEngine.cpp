// ============================================================================
//  Direxa.Hook - HookEngine.cpp
//  ---------------------------------------------------------------------------
//  Core Winsock interception. See HookEngine.h for the strategy summary.
//
//  Dependency: MinHook (https://github.com/TsudaKageyu/minhook) — a lightweight
//  inline-hooking library. We hook the *exported* functions of ws2_32.dll by
//  module+name, which is robust against the ordinal/forwarder quirks of Winsock.
//
//  Why bind-before-connect works:
//    A TCP/UDP socket that has not been explicitly bound uses a wildcard source
//    address (INADDR_ANY). At connect() time the Windows routing table chooses
//    the egress interface (and hence source IP) via "best route" to the
//    destination. By calling bind() to a concrete local IP *first*, we pin the
//    source address; the strong/weak host model + route lookup then egress via
//    the adapter that owns that IP. This is per-socket, so two processes (or even
//    two sockets) can use different adapters simultaneously.
// ============================================================================
#define WIN32_LEAN_AND_MEAN
#include "HookEngine.h"
#include "Logger.h"

#include <MinHook.h>
#include <string>

#pragma comment(lib, "ws2_32.lib")

namespace dualnet {

// ---------------------------------------------------------------------------
//  Real (trampoline) function pointers — populated by MinHook at install time.
// ---------------------------------------------------------------------------
using connect_t    = int (WSAAPI*)(SOCKET, const sockaddr*, int);
using bind_t       = int (WSAAPI*)(SOCKET, const sockaddr*, int);
using WSAConnect_t = int (WSAAPI*)(SOCKET, const sockaddr*, int,
                                   LPWSABUF, LPWSABUF, LPQOS, LPQOS);

static connect_t    Real_connect    = nullptr;
static bind_t       Real_bind       = nullptr;
static WSAConnect_t Real_WSAConnect = nullptr;

// ---------------------------------------------------------------------------
//  Helpers
// ---------------------------------------------------------------------------

// True if the socket is already bound to a *concrete* (non-wildcard) local
// address. If so, we must NOT re-bind: the host made a deliberate choice and
// re-binding would fail with WSAEINVAL anyway.
static bool IsAlreadyBound(SOCKET s, ADDRESS_FAMILY family) {
    sockaddr_storage local{};
    int len = sizeof(local);
    if (getsockname(s, reinterpret_cast<sockaddr*>(&local), &len) != 0) {
        // Not yet bound (WSAEINVAL) — getsockname fails for unbound sockets.
        return false;
    }
    if (family == AF_INET) {
        const auto* in4 = reinterpret_cast<const sockaddr_in*>(&local);
        // Port 0 + INADDR_ANY means "not really bound to anything specific".
        return in4->sin_addr.s_addr != INADDR_ANY;
    }
    if (family == AF_INET6) {
        const auto* in6 = reinterpret_cast<const sockaddr_in6*>(&local);
        const in6_addr any = IN6ADDR_ANY_INIT;
        return memcmp(&in6->sin6_addr, &any, sizeof(in6_addr)) != 0;
    }
    return false;
}

// Force the socket's source address to our configured adapter IP. Called from
// the connect / WSAConnect thunks. Logs but never throws; a failed pre-bind is
// non-fatal — we let the original connect proceed so the app does not break.
static void ForceSourceBind(SOCKET s, ADDRESS_FAMILY family) {
    HookEngine& eng = HookEngine::Instance();

    if (family == AF_INET && eng.HasV4()) {
        if (IsAlreadyBound(s, AF_INET)) {
            LOG_TRACE("connect: socket %llu already bound (v4); leaving as-is",
                      static_cast<unsigned long long>(s));
            return;
        }
        sockaddr_in addr = eng.BindV4();
        addr.sin_port = HookEngine::kEphemeralPort;
        const int rc = Real_bind(s, reinterpret_cast<sockaddr*>(&addr), sizeof(addr));
        if (rc == 0) {
            char ip[INET_ADDRSTRLEN] = {0};
            inet_ntop(AF_INET, &addr.sin_addr, ip, sizeof(ip));
            LOG_INFO("connect: pinned socket %llu source -> %s (v4)",
                     static_cast<unsigned long long>(s), ip);
        } else {
            LOG_WARN("connect: pre-bind failed on socket %llu, WSAErr=%d",
                     static_cast<unsigned long long>(s), WSAGetLastError());
        }
    } else if (family == AF_INET6 && eng.HasV6()) {
        if (IsAlreadyBound(s, AF_INET6)) {
            LOG_TRACE("connect: socket %llu already bound (v6); leaving as-is",
                      static_cast<unsigned long long>(s));
            return;
        }
        sockaddr_in6 addr = eng.BindV6();
        addr.sin6_port = HookEngine::kEphemeralPort;
        const int rc = Real_bind(s, reinterpret_cast<sockaddr*>(&addr), sizeof(addr));
        if (rc == 0) {
            char ip[INET6_ADDRSTRLEN] = {0};
            inet_ntop(AF_INET6, &addr.sin6_addr, ip, sizeof(ip));
            LOG_INFO("connect: pinned socket %llu source -> %s (v6)",
                     static_cast<unsigned long long>(s), ip);
        } else {
            LOG_WARN("connect: pre-bind(v6) failed on socket %llu, WSAErr=%d",
                     static_cast<unsigned long long>(s), WSAGetLastError());
        }
    }
}

// ---------------------------------------------------------------------------
//  Hook thunks
// ---------------------------------------------------------------------------

static int WSAAPI Hooked_connect(SOCKET s, const sockaddr* name, int namelen) {
    if (name) ForceSourceBind(s, name->sa_family);
    return Real_connect(s, name, namelen);
}

static int WSAAPI Hooked_WSAConnect(SOCKET s, const sockaddr* name, int namelen,
                                    LPWSABUF lpCallerData, LPWSABUF lpCalleeData,
                                    LPQOS lpSQOS, LPQOS lpGQOS) {
    if (name) ForceSourceBind(s, name->sa_family);
    return Real_WSAConnect(s, name, namelen, lpCallerData, lpCalleeData, lpSQOS, lpGQOS);
}

// Intercept explicit binds. If the host binds to the wildcard address we rewrite
// it to our adapter IP (preserving the host's chosen port). A bind to a concrete
// address is respected — the host knows what it wants.
static int WSAAPI Hooked_bind(SOCKET s, const sockaddr* name, int namelen) {
    HookEngine& eng = HookEngine::Instance();

    if (name && name->sa_family == AF_INET && eng.HasV4() &&
        namelen >= static_cast<int>(sizeof(sockaddr_in))) {
        const auto* req = reinterpret_cast<const sockaddr_in*>(name);
        if (req->sin_addr.s_addr == INADDR_ANY) {
            sockaddr_in addr = eng.BindV4();
            addr.sin_port = req->sin_port;  // honor the requested port
            char ip[INET_ADDRSTRLEN] = {0};
            inet_ntop(AF_INET, &addr.sin_addr, ip, sizeof(ip));
            LOG_INFO("bind: rewrote INADDR_ANY -> %s:%u on socket %llu",
                     ip, ntohs(addr.sin_port), static_cast<unsigned long long>(s));
            return Real_bind(s, reinterpret_cast<sockaddr*>(&addr), sizeof(addr));
        }
    } else if (name && name->sa_family == AF_INET6 && eng.HasV6() &&
               namelen >= static_cast<int>(sizeof(sockaddr_in6))) {
        const auto* req = reinterpret_cast<const sockaddr_in6*>(name);
        const in6_addr any = IN6ADDR_ANY_INIT;
        if (memcmp(&req->sin6_addr, &any, sizeof(in6_addr)) == 0) {
            sockaddr_in6 addr = eng.BindV6();
            addr.sin6_port = req->sin6_port;
            LOG_INFO("bind: rewrote in6addr_any -> [adapter] on socket %llu",
                     static_cast<unsigned long long>(s));
            return Real_bind(s, reinterpret_cast<sockaddr*>(&addr), sizeof(addr));
        }
    }
    return Real_bind(s, name, namelen);
}

// ---------------------------------------------------------------------------
//  HookEngine implementation
// ---------------------------------------------------------------------------

HookEngine& HookEngine::Instance() {
    static HookEngine s_instance;
    return s_instance;
}

bool HookEngine::LoadConfigFromEnvironment() {
    wchar_t buf[128] = {0};

    DWORD n = GetEnvironmentVariableW(L"DIREXA_BIND_IP_V4", buf, ARRAYSIZE(buf));
    if (n > 0 && n < ARRAYSIZE(buf)) {
        m_bindV4.sin_family = AF_INET;
        if (InetPtonW(AF_INET, buf, &m_bindV4.sin_addr) == 1) {
            m_hasV4 = true;
            LOG_INFO("config: IPv4 bind address = %ls", buf);
        } else {
            LOG_ERROR("config: invalid DIREXA_BIND_IP_V4 = %ls", buf);
        }
    }

    ZeroMemory(buf, sizeof(buf));
    n = GetEnvironmentVariableW(L"DIREXA_BIND_IP_V6", buf, ARRAYSIZE(buf));
    if (n > 0 && n < ARRAYSIZE(buf)) {
        m_bindV6.sin6_family = AF_INET6;
        // InetPtonW handles a "%scope" suffix only via the address; we parse the
        // scope id separately if present.
        wchar_t* pct = wcschr(buf, L'%');
        if (pct) {
            *pct = L'\0';
            m_bindV6.sin6_scope_id = wcstoul(pct + 1, nullptr, 10);
        }
        if (InetPtonW(AF_INET6, buf, &m_bindV6.sin6_addr) == 1) {
            m_hasV6 = true;
            LOG_INFO("config: IPv6 bind address = %ls (scope %lu)", buf,
                     m_bindV6.sin6_scope_id);
        } else {
            LOG_ERROR("config: invalid DIREXA_BIND_IP_V6 = %ls", buf);
        }
    }

    return m_hasV4 || m_hasV6;
}

bool HookEngine::Install() {
    if (m_installed) return true;

    Logger::Instance().Initialize();
    LOG_INFO("Direxa hook engine attaching to PID %lu", GetCurrentProcessId());

    if (!LoadConfigFromEnvironment()) {
        LOG_ERROR("No valid bind address configured; engine will not hook.");
        return false;
    }

    if (MH_Initialize() != MH_OK) {
        LOG_ERROR("MH_Initialize failed");
        return false;
    }

    struct HookSpec {
        const wchar_t* module;
        const char*    name;
        LPVOID         detour;
        LPVOID*        original;
    };
    const HookSpec specs[] = {
        {L"ws2_32", "connect",    &Hooked_connect,    reinterpret_cast<LPVOID*>(&Real_connect)},
        {L"ws2_32", "bind",       &Hooked_bind,       reinterpret_cast<LPVOID*>(&Real_bind)},
        {L"ws2_32", "WSAConnect", &Hooked_WSAConnect, reinterpret_cast<LPVOID*>(&Real_WSAConnect)},
    };

    int created = 0;
    for (const auto& s : specs) {
        const MH_STATUS st = MH_CreateHookApi(s.module, s.name, s.detour, s.original);
        if (st == MH_OK) {
            ++created;
            LOG_TRACE("hook created: %ls!%hs", s.module, s.name);
        } else {
            LOG_ERROR("MH_CreateHookApi failed for %ls!%hs (status %d)",
                      s.module, s.name, st);
        }
    }

    if (created == 0) {
        LOG_ERROR("No hooks created; tearing down MinHook.");
        MH_Uninitialize();
        return false;
    }

    if (MH_EnableHook(MH_ALL_HOOKS) != MH_OK) {
        LOG_ERROR("MH_EnableHook(MH_ALL_HOOKS) failed");
        MH_Uninitialize();
        return false;
    }

    m_installed = true;
    LOG_INFO("Direxa hook engine installed (%d/%d hooks active).", created, 3);
    return true;
}

void HookEngine::Uninstall() {
    if (!m_installed) return;
    MH_DisableHook(MH_ALL_HOOKS);
    MH_Uninitialize();
    m_installed = false;
    LOG_INFO("Direxa hook engine uninstalled.");
}

}  // namespace dualnet
