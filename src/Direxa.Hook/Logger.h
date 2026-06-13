// ============================================================================
//  Direxa.Hook - Logger.h
//  ---------------------------------------------------------------------------
//  Minimal, dependency-free, thread-safe structured logger for an injected DLL.
//
//  Design constraints unique to running *inside another process*:
//    * We cannot assume a console exists, so we log to a file + OutputDebugString.
//    * We must be re-entrancy / loader-lock aware: nothing here allocates from
//      the CRT heap during DllMain(DLL_PROCESS_ATTACH) beyond what is required,
//      and all file handles are opened lazily on first use (outside loader lock).
//    * The target process may be multithreaded (most Winsock apps are), so every
//      write is serialized with a critical section.
// ============================================================================
#pragma once

#include <windows.h>
#include <cstdio>
#include <cstdarg>
#include <string>

namespace dualnet {

enum class LogLevel { Trace, Info, Warn, Error };

class Logger {
public:
    // Singleton: the hook engine and DllMain share one logger instance.
    static Logger& Instance() {
        static Logger s_instance;
        return s_instance;
    }

    // Open the backing log file. Safe to call multiple times; idempotent.
    // We deliberately defer this out of DllMain to avoid loader-lock deadlocks
    // (CreateFileW can trigger module loads under certain AV/EDR shims).
    void Initialize() {
        EnterCriticalSection(&m_lock);
        if (!m_initialized) {
            wchar_t tempPath[MAX_PATH] = {0};
            const DWORD n = GetTempPathW(MAX_PATH, tempPath);
            if (n > 0 && n < MAX_PATH) {
                // Tag the file with the PID so concurrent injections don't clash.
                wchar_t fullPath[MAX_PATH] = {0};
                _snwprintf_s(fullPath, _TRUNCATE, L"%sdirexa_hook_%lu.log",
                             tempPath, GetCurrentProcessId());

                m_file = CreateFileW(fullPath, FILE_APPEND_DATA,
                                     FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr,
                                     OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
                if (m_file == INVALID_HANDLE_VALUE) m_file = nullptr;
            }
            m_initialized = true;
        }
        LeaveCriticalSection(&m_lock);
    }

    void Write(LogLevel level, const char* fmt, ...) {
        char body[1024];
        va_list args;
        va_start(args, fmt);
        const int bodyLen = _vsnprintf_s(body, _TRUNCATE, fmt, args);
        va_end(args);
        if (bodyLen < 0) return;

        // Timestamp + level + thread id => one structured line.
        SYSTEMTIME st;
        GetLocalTime(&st);

        char line[1200];
        const int lineLen = _snprintf_s(
            line, _TRUNCATE,
            "[%04u-%02u-%02u %02u:%02u:%02u.%03u] [tid:%5lu] [%-5s] %s\r\n",
            st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond,
            st.wMilliseconds, GetCurrentThreadId(), LevelName(level), body);
        if (lineLen < 0) return;

        EnterCriticalSection(&m_lock);
        OutputDebugStringA(line);  // Visible in DebugView / a debugger.
        if (m_file) {
            DWORD written = 0;
            WriteFile(m_file, line, static_cast<DWORD>(lineLen), &written, nullptr);
        }
        LeaveCriticalSection(&m_lock);
    }

private:
    Logger() { InitializeCriticalSection(&m_lock); }
    ~Logger() {
        if (m_file) CloseHandle(m_file);
        DeleteCriticalSection(&m_lock);
    }
    Logger(const Logger&) = delete;
    Logger& operator=(const Logger&) = delete;

    static const char* LevelName(LogLevel l) {
        switch (l) {
            case LogLevel::Trace: return "TRACE";
            case LogLevel::Info:  return "INFO";
            case LogLevel::Warn:  return "WARN";
            case LogLevel::Error: return "ERROR";
        }
        return "?";
    }

    CRITICAL_SECTION m_lock{};
    HANDLE m_file = nullptr;
    bool m_initialized = false;
};

}  // namespace dualnet

// Convenience macros so call sites stay readable.
#define LOG_TRACE(...) ::dualnet::Logger::Instance().Write(::dualnet::LogLevel::Trace, __VA_ARGS__)
#define LOG_INFO(...)  ::dualnet::Logger::Instance().Write(::dualnet::LogLevel::Info,  __VA_ARGS__)
#define LOG_WARN(...)  ::dualnet::Logger::Instance().Write(::dualnet::LogLevel::Warn,  __VA_ARGS__)
#define LOG_ERROR(...) ::dualnet::Logger::Instance().Write(::dualnet::LogLevel::Error, __VA_ARGS__)
