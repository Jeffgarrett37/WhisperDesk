using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace WhisperDesk.App.Services;

/// <summary>The desktop implementation: <c>FlashWindowEx</c> on the main window.</summary>
public sealed class WindowAlertService : IWindowAlertService
{
    private const uint FlashTaskbarButton = 0x00000002;

    public void FlashTaskbarOnce()
    {
        var window = Application.Current?.MainWindow;
        if (window is null)
        {
            return;
        }

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var info = new FlashInfo
        {
            Size = (uint)Marshal.SizeOf<FlashInfo>(),
            Window = handle,
            Flags = FlashTaskbarButton,
            Count = 1,
            Timeout = 0,
        };
        _ = FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    // DllImport rather than LibraryImport: the latter's generator needs AllowUnsafeBlocks, which this
    // project does not otherwise want, for a single call.
#pragma warning disable SYSLIB1054
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashInfo info);
#pragma warning restore SYSLIB1054
}
