using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Extensions.Logging;

namespace WhisperDesk.App.Services;

/// <summary>
/// Registers hotkeys with Win32 <c>RegisterHotKey</c> on the main window's <see cref="HwndSource"/> and
/// turns <c>WM_HOTKEY</c> into <see cref="HotkeyPressed"/>. The window handle outlives a hide to the
/// tray, so the hotkeys keep working while the window is hidden.
/// </summary>
public sealed class GlobalHotkeyService(ILogger<GlobalHotkeyService> logger) : IGlobalHotkeyService
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;

    private readonly Dictionary<HotkeyAction, HotkeyGesture> wanted = [];
    private readonly Dictionary<HotkeyAction, HotkeyStatus> status = [];
    private HwndSource? source;
    private bool disposed;

    public event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed;

    public event EventHandler? StatusChanged;

    public HotkeyStatus GetStatus(HotkeyAction action) =>
        status.TryGetValue(action, out var value) ? value : HotkeyStatus.Off;

    public void Attach(IntPtr windowHandle)
    {
        if (disposed || source is not null)
        {
            return;
        }

        source = HwndSource.FromHwnd(windowHandle);
        if (source is null)
        {
            logger.LogWarning("Global hotkeys could not attach: the main window has no HwndSource");
            return;
        }

        source.AddHook(WndProc);
        foreach (var (action, gesture) in wanted)
        {
            Register(action, gesture);
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    public HotkeyStatus Configure(HotkeyAction action, HotkeyGesture? gesture)
    {
        if (disposed)
        {
            return HotkeyStatus.Off;
        }

        Unregister(action);
        if (gesture is null)
        {
            wanted.Remove(action);
            status[action] = HotkeyStatus.Off;
        }
        else
        {
            wanted[action] = gesture;
            if (source is null)
            {
                status[action] = HotkeyStatus.Pending;
            }
            else
            {
                Register(action, gesture);
            }
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
        return GetStatus(action);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        foreach (var action in wanted.Keys.ToArray())
        {
            Unregister(action);
        }

        source?.RemoveHook(WndProc);
        source = null;
        wanted.Clear();
        disposed = true;
    }

    private void Register(HotkeyAction action, HotkeyGesture gesture)
    {
        if (source is null)
        {
            return;
        }

        if (RegisterHotKey(source.Handle, (int)action + 1, (uint)gesture.Modifiers | ModNoRepeat, (uint)gesture.VirtualKey))
        {
            status[action] = HotkeyStatus.Active;
            return;
        }

        status[action] = HotkeyStatus.Unavailable;
        logger.LogWarning(
            "Global hotkey {Action} ({Gesture}) could not be registered; Win32 error {Error}",
            action,
            gesture.Format(),
            Marshal.GetLastWin32Error());
    }

    private void Unregister(HotkeyAction action)
    {
        if (source is not null && GetStatus(action) == HotkeyStatus.Active)
        {
            UnregisterHotKey(source.Handle, (int)action + 1);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        _ = hwnd;
        _ = lParam;
        if (msg == WmHotkey)
        {
            var action = (HotkeyAction)(wParam.ToInt32() - 1);
            if (Enum.IsDefined(action))
            {
                handled = true;
                HotkeyPressed?.Invoke(this, new HotkeyPressedEventArgs(action));
            }
        }

        return IntPtr.Zero;
    }

    // DllImport rather than LibraryImport: the latter's generator needs AllowUnsafeBlocks, which this
    // project does not enable.
#pragma warning disable SYSLIB1054
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
#pragma warning restore SYSLIB1054
}
