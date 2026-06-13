<div align="center">

<img src="docs/logo.png" width="128" height="128" alt="Direxa logo" />

# Direxa

**Per-application split tunnelling for Windows.**
Bind individual apps to specific network adapters — route a game over **Ethernet**
while your browser stays on **Wi-Fi**, all at the same time.

![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-0078D6)
![UI](https://img.shields.io/badge/UI-WinUI%203-512BD4)
![.NET](https://img.shields.io/badge/.NET-8-512BD4)
![License](https://img.shields.io/badge/license-MIT-green)

</div>

---

## What it does

Windows has no built-in way to say *"this app uses that network card."* Direxa adds
it. When you launch an app through Direxa, every connection that app makes is pinned
to the local IP of the adapter you chose — so its traffic leaves through that
interface while everything else on the PC is untouched.

It works the same proven way [`ForceBindIP`](https://r1ch.net/projects/forcebindip)
does: it **intercepts the app's Winsock calls** (`connect` / `bind` / `WSAConnect`)
from inside the process and forces the source address to your selected adapter.

## Features

- 🎯 **Per-app binding** — pick an adapter, pick an app, launch it bound.
- 🔎 **Installed-app search** — type to find apps from your Start Menu & registry,
  complete with their real icons. Can't find one? **Browse for any `.exe`.**
- 🛰️ **Adapter explorer** — see every active interface with its type, IPv4/IPv6, and status.
- 📡 **Active bindings** — a live list of what you've launched, with one-click **Terminate**.
- 🎨 **Native Windows 11 UI** — WinUI 3, Fluent design, light/dark/system theme.
- 🧩 **No drivers** — pure user-space injection; nothing installed into the kernel.

## Install

1. Download **`Direxa-Setup-1.0.0.exe`** from the [Releases](../../releases) page.
2. Run it (it installs to Program Files and adds Start Menu / optional Desktop shortcuts).
3. Launch **Direxa** — accept the UAC prompt (admin is required to inject into a target app).

> Prefer portable? Grab the zipped `Direxa` folder from Releases and run `Direxa.exe` directly.

## Usage

1. **Choose a network adapter** (Wi-Fi, Ethernet, …).
2. **Find your app** in the search box, or **Browse** to its `.exe`.
3. Hit **Launch app on selected network**.
4. Manage it any time from the **Active bindings** page.

## How it works

```
┌──────────────────────────────┐
│  WinUI 3 Frontend (MVVM)     │  Pages + ViewModels (CommunityToolkit.Mvvm)
└──────────────┬───────────────┘
               │  in-process (DI)
               ▼
┌──────────────────────────────┐
│  Orchestrator (C#)           │  • Enumerates adapters & installed apps
│  InjectionService            │  • Launches target SUSPENDED
│                              │  • Sets DIREXA_BIND_IP_* in its environment
│                              │  • Injects the hook DLL, then RESUMES it
└──────────────┬───────────────┘
               │  CreateRemoteThread(LoadLibraryW) + environment variables
               ▼
┌──────────────────────────────┐
│  Hook DLL (C++ / MinHook)    │  Lives inside the TARGET process
│  Direxa.Hook.dll             │  • Reads DIREXA_BIND_IP_V4 / _V6
│                              │  • Hooks ws2_32!connect / bind / WSAConnect
│                              │  • Pins every outbound socket to the adapter IP
└──────────────────────────────┘
```

The target is created **suspended**, the hook is injected, and only then is the
process **resumed** — so not a single socket escapes unbound.

## Build from source

**Prerequisites**
- .NET 8 SDK
- Visual Studio 2022 Build Tools with the **Desktop C++** workload + a Windows 10/11 SDK
- [Inno Setup 6](https://jrsoftware.org/isdl.php) (only to build the installer)

MinHook is **vendored** under `src/Direxa.Hook/external/minhook` — no extra fetch needed.

```bash
# 1) Native hook DLL (both bitnesses)
src/Direxa.Hook/build_hook.cmd x64
src/Direxa.Hook/build_hook.cmd Win32

# 2) App (self-contained, portable)
dotnet publish src/Direxa.App/Direxa.App.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained true -o dist/Direxa

# 3) Installer (optional)
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer/Direxa.iss
```

## Project layout

```
src/
├── Direxa.Hook/          # C++ injected payload → Direxa.Hook.dll
│   ├── HookEngine.cpp     #   MinHook install + connect/bind/WSAConnect thunks
│   ├── dllmain.cpp        #   loader-lock-safe attach
│   └── external/minhook/  #   vendored MinHook
└── Direxa.App/           # C# WinUI 3 frontend + orchestrator
    ├── Pages/             #   Launch / Adapters / ActiveBindings / About
    ├── ViewModels/        #   MVVM (CommunityToolkit.Mvvm)
    ├── Services/          #   adapter enum, app discovery, injection, settings, picker
    └── Assets/            #   app icon + logo
installer/Direxa.iss       # Inno Setup script
```

## Limitations

- **64-bit apps.** The injection technique requires matching bitness; a 32-bit
  target is detected and reported rather than mis-injected.
- **Launch-time binding.** Direxa binds apps it launches; already-running apps aren't affected.
- **Source-IP pinning, not routing.** If the chosen adapter has no route to a
  destination, that connection won't succeed — Direxa pins the interface, it
  doesn't create routes.
- **Antivirus/EDR.** DLL injection is a flagged technique; you may need to allow-list Direxa.

## License

[MIT](LICENSE). Bundles [MinHook](https://github.com/TsudaKageyu/minhook) (BSD-2-Clause).
