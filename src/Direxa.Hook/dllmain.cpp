// ============================================================================
//  Direxa.Hook - dllmain.cpp
//  ---------------------------------------------------------------------------
//  Entry point of the injected DLL. The C# Orchestrator injects this module via
//  the classic CreateRemoteThread(LoadLibraryW) technique into a *suspended*
//  target process, so by the time the host's own code (and Winsock) starts
//  running, our hooks are already live.
//
//  Loader-lock discipline:
//    DllMain runs under the OS loader lock. We must NOT do anything that can
//    re-enter the loader (LoadLibrary, COM, large CRT work) here. MinHook itself
//    is loader-safe for create/enable on this platform, but to be maximally
//    robust we spin the heavy lifting onto a brand-new thread and return from
//    DllMain immediately. The new thread runs *after* the loader lock is
//    released, which is the documented-safe place to do real work.
// ============================================================================
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include "HookEngine.h"
#include "Logger.h"

namespace {

// Worker that installs hooks off the loader lock.
DWORD WINAPI InstallThread(LPVOID) {
    dualnet::HookEngine::Instance().Install();
    return 0;
}

}  // namespace

BOOL APIENTRY DllMain(HMODULE hModule, DWORD reason, LPVOID /*reserved*/) {
    switch (reason) {
        case DLL_PROCESS_ATTACH: {
            // We don't need per-thread notifications; disabling them is a small
            // perf win in a busy networked process.
            DisableThreadLibraryCalls(hModule);

            // Hand off to a worker thread so we exit the loader lock fast.
            HANDLE h = CreateThread(nullptr, 0, InstallThread, nullptr, 0, nullptr);
            if (h) {
                CloseHandle(h);
            } else {
                // As a last resort, install inline. Risk: loader re-entrancy, but
                // better than silently not hooking.
                dualnet::HookEngine::Instance().Install();
            }
            break;
        }
        case DLL_PROCESS_DETACH:
            dualnet::HookEngine::Instance().Uninstall();
            break;
    }
    return TRUE;
}
