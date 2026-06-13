using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Direxa.App.Services;

/// <summary>Abstraction over the native file picker so the ViewModel stays UI-agnostic.</summary>
public interface IFilePickerService
{
    Task<string?> PickExecutableAsync();
}

/// <summary>
/// File picker built on the classic Win32 common dialog (comdlg32!GetOpenFileNameW).
///
/// WHY NOT WinRT FileOpenPicker: that picker is brokered through a COM service that
/// is blocked in *elevated* processes, so it silently fails in an app that runs as
/// administrator (which Direxa must, to inject). The Win32 dialog has no such
/// restriction and works reliably under elevation. We run it on a dedicated STA
/// thread so the modal dialog never blocks the UI dispatcher.
/// </summary>
public sealed class FilePickerService : IFilePickerService
{
    private readonly Func<IntPtr> _hwndProvider;
    private readonly ILogger<FilePickerService> _logger;

    public FilePickerService(Func<IntPtr> hwndProvider, ILogger<FilePickerService> logger)
    {
        _hwndProvider = hwndProvider;
        _logger = logger;
    }

    public Task<string?> PickExecutableAsync()
    {
        IntPtr owner = IntPtr.Zero;
        try { owner = _hwndProvider(); } catch { /* owner is optional */ }

        var tcs = new TaskCompletionSource<string?>();
        var thread = new Thread(() =>
        {
            try { tcs.SetResult(ShowDialog(owner)); }
            catch (Exception ex)
            {
                _logger.LogError(ex, "GetOpenFileName failed.");
                tcs.SetResult(null);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return tcs.Task;
    }

    private string? ShowDialog(IntPtr owner)
    {
        const int bufChars = 4096;
        IntPtr buffer = Marshal.AllocHGlobal(bufChars * sizeof(char));
        try
        {
            // Zero the buffer (empty initial path).
            for (int i = 0; i < bufChars; i++) Marshal.WriteInt16(buffer, i * 2, 0);

            // Double-null-terminated filter: "Label\0pattern\0...\0\0".
            string filter = "Executables (*.exe)\0*.exe\0All files (*.*)\0*.*\0\0";

            var ofn = new OPENFILENAME
            {
                lStructSize = Marshal.SizeOf<OPENFILENAME>(),
                hwndOwner = owner,
                lpstrFilter = filter,
                nFilterIndex = 1,
                lpstrFile = buffer,
                nMaxFile = bufChars,
                lpstrTitle = "Select an application",
                lpstrDefExt = "exe",
                Flags = OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_EXPLORER | OFN_NOCHANGEDIR,
            };

            if (GetOpenFileNameW(ref ofn))
                return Marshal.PtrToStringUni(buffer);

            // Cancelled (0) or error — distinguish via CommDlgExtendedError.
            uint err = CommDlgExtendedError();
            if (err != 0) _logger.LogWarning("Common dialog error 0x{Err:X}.", err);
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    // --- Win32 interop ---
    private const int OFN_FILEMUSTEXIST = 0x00001000;
    private const int OFN_PATHMUSTEXIST = 0x00000800;
    private const int OFN_EXPLORER      = 0x00080000;
    private const int OFN_NOCHANGEDIR   = 0x00000008;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OPENFILENAME
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public string? lpstrFilter;
        public string? lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public IntPtr lpstrFile;
        public int nMaxFile;
        public string? lpstrFileTitle;
        public int nMaxFileTitle;
        public string? lpstrInitialDir;
        public string? lpstrTitle;
        public int Flags;
        public short nFileOffset;
        public short nFileExtension;
        public string? lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public string? lpTemplateName;
        public IntPtr pvReserved;
        public int dwReserved;
        public int FlagsEx;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetOpenFileNameW(ref OPENFILENAME ofn);

    [DllImport("comdlg32.dll")]
    private static extern uint CommDlgExtendedError();
}
