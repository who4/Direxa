using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Direxa.App.Models;
using Microsoft.Extensions.Logging;

namespace Direxa.App.Services;

/// <summary>
/// Concrete orchestrator. Implements the canonical "suspended launch +
/// CreateRemoteThread(LoadLibraryW)" injection sequence with full Win32 error
/// handling. Must run elevated (see app.manifest) so it can open and write to
/// arbitrary target processes.
/// </summary>
public sealed class InjectionService : IInjectionService
{
    private readonly ILogger<InjectionService> _logger;

    public InjectionService(ILogger<InjectionService> logger) => _logger = logger;

    public LaunchResult LaunchBound(string exePath, string arguments, NetworkAdapterInfo adapter)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return new LaunchResult(false, 0, $"Executable not found: {exePath}");
        if (!adapter.HasUsableAddress)
            return new LaunchResult(false, 0, $"Adapter '{adapter.Name}' has no usable IP.");

        // Resolve which build of the hook DLL to use based on target bitness.
        // (A 64-bit DLL loads only in a 64-bit process and vice-versa.)
        string dllPath;
        try
        {
            dllPath = ResolveHookDllPath(exePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not resolve hook DLL path.");
            return new LaunchResult(false, 0, ex.Message);
        }

        var pi = default(Native.PROCESS_INFORMATION);
        try
        {
            // 1) Build the child environment block with our bind-IP variables.
            byte[] envBlock = BuildEnvironmentBlock(adapter);

            // 2) Create the process SUSPENDED so no socket runs before we hook.
            var si = new Native.STARTUPINFO { cb = Marshal.SizeOf<Native.STARTUPINFO>() };
            string cmdLine = BuildCommandLine(exePath, arguments);
            string workingDir = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory;

            // CommandLine must be a writable buffer for CreateProcessW.
            var cmdBuffer = new StringBuilder(cmdLine);

            bool created;
            unsafe
            {
                fixed (byte* envPtr = envBlock)
                {
                    created = Native.CreateProcessW(
                        lpApplicationName: exePath,
                        lpCommandLine: cmdBuffer,
                        lpProcessAttributes: IntPtr.Zero,
                        lpThreadAttributes: IntPtr.Zero,
                        bInheritHandles: false,
                        dwCreationFlags: Native.CREATE_SUSPENDED | Native.CREATE_UNICODE_ENVIRONMENT,
                        lpEnvironment: (IntPtr)envPtr,
                        lpCurrentDirectory: workingDir,
                        lpStartupInfo: ref si,
                        lpProcessInformation: out pi);
                }
            }

            if (!created)
                return Fail("CreateProcessW", Marshal.GetLastWin32Error());

            _logger.LogInformation("Launched '{Exe}' suspended as PID {Pid}.", exePath, pi.dwProcessId);

            // 3) Inject the DLL while the process is frozen.
            string? injectError = InjectDll(pi.hProcess, dllPath);
            if (injectError is not null)
            {
                // Kill the suspended husk so we don't leak a half-initialized process.
                Native.TerminateProcess(pi.hProcess, 1);
                return new LaunchResult(false, (int)pi.dwProcessId, injectError);
            }

            // 4) Resume — Winsock now starts up with our hooks already in place.
            if (Native.ResumeThread(pi.hThread) == unchecked((uint)-1))
                return Fail("ResumeThread", Marshal.GetLastWin32Error());

            _logger.LogInformation(
                "PID {Pid} resumed, bound to '{Adapter}' ({Ip}).",
                pi.dwProcessId, adapter.Name, adapter.IPv4?.ToString() ?? adapter.IPv6?.ToString());

            return new LaunchResult(true, (int)pi.dwProcessId,
                $"Launched bound to {adapter.Name}.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled error during launch+inject.");
            if (pi.hProcess != IntPtr.Zero) Native.TerminateProcess(pi.hProcess, 1);
            return new LaunchResult(false, (int)pi.dwProcessId, ex.Message);
        }
        finally
        {
            if (pi.hThread != IntPtr.Zero) Native.CloseHandle(pi.hThread);
            if (pi.hProcess != IntPtr.Zero) Native.CloseHandle(pi.hProcess);
        }
    }

    // ------------------------------------------------------------------
    //  DLL injection: write the DLL path into the target, then run
    //  LoadLibraryW(path) on a remote thread. kernel32 is mapped at the same
    //  base in every process of a session, so &LoadLibraryW is valid remotely
    //  (for a same-bitness target).
    // ------------------------------------------------------------------
    private string? InjectDll(IntPtr hProcess, string dllPath)
    {
        byte[] pathBytes = Encoding.Unicode.GetBytes(dllPath + "\0");
        IntPtr remoteMem = IntPtr.Zero;

        try
        {
            remoteMem = Native.VirtualAllocEx(hProcess, IntPtr.Zero, (uint)pathBytes.Length,
                Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_READWRITE);
            if (remoteMem == IntPtr.Zero)
                return FailMsg("VirtualAllocEx", Marshal.GetLastWin32Error());

            if (!Native.WriteProcessMemory(hProcess, remoteMem, pathBytes,
                    (uint)pathBytes.Length, out _))
                return FailMsg("WriteProcessMemory", Marshal.GetLastWin32Error());

            IntPtr hKernel32 = Native.GetModuleHandleW("kernel32.dll");
            if (hKernel32 == IntPtr.Zero)
                return FailMsg("GetModuleHandle(kernel32)", Marshal.GetLastWin32Error());

            IntPtr loadLibrary = Native.GetProcAddress(hKernel32, "LoadLibraryW");
            if (loadLibrary == IntPtr.Zero)
                return FailMsg("GetProcAddress(LoadLibraryW)", Marshal.GetLastWin32Error());

            IntPtr hThread = Native.CreateRemoteThread(hProcess, IntPtr.Zero, 0,
                loadLibrary, remoteMem, 0, out _);
            if (hThread == IntPtr.Zero)
                return FailMsg("CreateRemoteThread", Marshal.GetLastWin32Error());

            try
            {
                // 10s is generous; the loader thread only runs DllMain attach.
                uint wait = Native.WaitForSingleObject(hThread, 10_000);
                if (wait != Native.WAIT_OBJECT_0)
                    return $"Remote LoadLibrary did not complete (wait=0x{wait:X}).";

                // Exit code == the HMODULE LoadLibraryW returned (truncated to 32-bit).
                // Zero means the DLL failed to load inside the target.
                if (!Native.GetExitCodeThread(hThread, out uint exitCode))
                    return FailMsg("GetExitCodeThread", Marshal.GetLastWin32Error());
                if (exitCode == 0)
                    return "Remote LoadLibraryW returned NULL — the hook DLL failed to load " +
                           "(check bitness match and that MinHook-linked Direxa.Hook.dll exists).";

                _logger.LogInformation("Hook DLL loaded in target (HMODULE low32=0x{Mod:X}).", exitCode);
                return null;
            }
            finally
            {
                Native.CloseHandle(hThread);
            }
        }
        finally
        {
            if (remoteMem != IntPtr.Zero)
                Native.VirtualFreeEx(hProcess, remoteMem, 0, Native.MEM_RELEASE);
        }
    }

    // ------------------------------------------------------------------
    //  Environment block construction
    // ------------------------------------------------------------------
    // CreateProcessW wants a sorted, double-null-terminated block of
    // "NAME=VALUE\0" entries (Unicode). We clone the current environment and add
    // our DIREXA_BIND_IP_* variables so the hook DLL can read its config.
    private static byte[] BuildEnvironmentBlock(NetworkAdapterInfo adapter)
    {
        var vars = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry kv in Environment.GetEnvironmentVariables())
            vars[(string)kv.Key] = (string?)kv.Value ?? string.Empty;

        if (adapter.IPv4 is not null)
            vars["DIREXA_BIND_IP_V4"] = adapter.IPv4.ToString();
        if (adapter.IPv6 is not null)
        {
            // Encode scope id as "addr%zone" so the DLL can bind link-local v6.
            string v6 = adapter.IPv6ScopeId > 0
                ? $"{adapter.IPv6}%{adapter.IPv6ScopeId}"
                : adapter.IPv6.ToString();
            vars["DIREXA_BIND_IP_V6"] = v6;
        }

        var sb = new StringBuilder();
        foreach (var kv in vars)
            sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\0');
        sb.Append('\0'); // terminating block null

        return Encoding.Unicode.GetBytes(sb.ToString());
    }

    private static string BuildCommandLine(string exePath, string arguments)
        => string.IsNullOrWhiteSpace(arguments)
            ? $"\"{exePath}\""
            : $"\"{exePath}\" {arguments}";

    // ------------------------------------------------------------------
    //  Bitness resolution
    // ------------------------------------------------------------------
    private string ResolveHookDllPath(string exePath)
    {
        bool target64 = IsProcess64BitFromImage(exePath);
        bool self64 = Environment.Is64BitProcess;

        // The LoadLibraryW remote-thread trick requires the orchestrator and the
        // target to share bitness. Cross-bitness needs a separate helper process
        // (out of MVP scope) — fail loudly rather than silently mis-injecting.
        if (target64 != self64)
        {
            throw new NotSupportedException(
                $"Target is {(target64 ? "64" : "32")}-bit but the orchestrator is " +
                $"{(self64 ? "64" : "32")}-bit. Run the matching-bitness orchestrator/helper.");
        }

        string baseDir = AppContext.BaseDirectory;
        string subdir = target64 ? "x64" : "x86";
        string dll = Path.Combine(baseDir, "HookBin", subdir, "Direxa.Hook.dll");
        if (!File.Exists(dll))
            throw new FileNotFoundException($"Hook DLL not found at '{dll}'. Build Direxa.Hook for {subdir}.");
        return dll;
    }

    // Reads the PE header to determine 32- vs 64-bit without loading the image.
    private static bool IsProcess64BitFromImage(string exePath)
    {
        using var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var br = new BinaryReader(fs);

        if (br.ReadUInt16() != 0x5A4D) // "MZ"
            throw new BadImageFormatException("Not a valid PE image (missing MZ).");
        fs.Position = 0x3C;
        int peOffset = br.ReadInt32();
        fs.Position = peOffset;
        if (br.ReadUInt32() != 0x00004550) // "PE\0\0"
            throw new BadImageFormatException("Not a valid PE image (missing PE signature).");

        ushort machine = br.ReadUInt16();
        return machine switch
        {
            0x8664 => true,  // AMD64
            0xAA64 => true,  // ARM64
            0x014C => false, // I386
            _ => throw new BadImageFormatException($"Unknown PE machine type 0x{machine:X}."),
        };
    }

    // ------------------------------------------------------------------
    //  Error helpers
    // ------------------------------------------------------------------
    private LaunchResult Fail(string api, int err)
    {
        string msg = FailMsg(api, err);
        return new LaunchResult(false, 0, msg);
    }

    private string FailMsg(string api, int err)
    {
        string msg = $"{api} failed (Win32 error {err}: {new System.ComponentModel.Win32Exception(err).Message}).";
        _logger.LogError(msg);
        return msg;
    }
}
