using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace WhisperDesk.App.Controls;

/// <summary>
/// View plumbing for the custom title bar (the one place the window needs Win32 help; there is no
/// view-model logic here). It does two things:
/// <list type="bullet">
/// <item>Binds the caption buttons' commands (<see cref="MinimizeCommand"/> and friends) to the window.</item>
/// <item>Answers <c>WM_NCHITTEST</c> over the maximise button with <c>HTMAXBUTTON</c>, which is what makes
/// Windows 11 show its snap-layout flyout. Because that hands the mouse to the non-client area, the
/// button no longer receives WPF mouse events, so hover and click are re-created from the NC messages.</item>
/// </list>
/// Set <see cref="SnapLayoutButtonNameProperty"/> on the Window to the x:Name of the maximise button.
/// </summary>
public static class WindowCaption
{
    public static readonly RoutedUICommand MinimizeCommand = new("Minimise", nameof(MinimizeCommand), typeof(WindowCaption));

    public static readonly RoutedUICommand ToggleMaximizeCommand = new("Maximise or restore", nameof(ToggleMaximizeCommand), typeof(WindowCaption));

    public static readonly RoutedUICommand CloseCommand = new("Close", nameof(CloseCommand), typeof(WindowCaption));

    public static readonly DependencyProperty SnapLayoutButtonNameProperty = DependencyProperty.RegisterAttached(
        "SnapLayoutButtonName", typeof(string), typeof(WindowCaption), new PropertyMetadata(null, OnSnapLayoutButtonNameChanged));

    /// <summary>True while the pointer is over the button in the non-client area, where IsMouseOver cannot see it.</summary>
    public static readonly DependencyProperty IsHotProperty = DependencyProperty.RegisterAttached(
        "IsHot", typeof(bool), typeof(WindowCaption), new PropertyMetadata(false));

    public static string? GetSnapLayoutButtonName(DependencyObject element) => (string?)element.GetValue(SnapLayoutButtonNameProperty);

    public static void SetSnapLayoutButtonName(DependencyObject element, string? value) => element.SetValue(SnapLayoutButtonNameProperty, value);

    public static bool GetIsHot(DependencyObject element) => (bool)element.GetValue(IsHotProperty);

    public static void SetIsHot(DependencyObject element, bool value) => element.SetValue(IsHotProperty, value);

    private static void OnSnapLayoutButtonNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Window window && e.NewValue is string name && !string.IsNullOrEmpty(name))
        {
            var helper = new Hook(window, name);
            helper.Attach();
        }
    }

    private sealed class Hook(Window window, string buttonName)
    {
        private const int WM_NCHITTEST = 0x0084;
        private const int WM_NCMOUSEMOVE = 0x00A0;
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int WM_NCLBUTTONUP = 0x00A2;
        private const int WM_NCMOUSELEAVE = 0x02A2;
        private const int HTMAXBUTTON = 9;
        private const uint TME_LEAVE = 0x2;
        private const uint TME_NONCLIENT = 0x10;

        private FrameworkElement? button;

        public void Attach()
        {
            window.CommandBindings.Add(new CommandBinding(MinimizeCommand, (_, _) => SystemCommands.MinimizeWindow(window)));
            window.CommandBindings.Add(new CommandBinding(CloseCommand, (_, _) => SystemCommands.CloseWindow(window)));
            window.CommandBindings.Add(new CommandBinding(ToggleMaximizeCommand, (_, _) => ToggleMaximize()));

            // HwndSource calls the most recently added hook first. WindowChrome adds its own at
            // SourceInitialized and answers HTCLIENT over a button it was told is hit-testable, which
            // would hide the maximise button from the snap-layout flyout; so this hook is added later,
            // on Loaded, to run ahead of it.
            if (window.IsLoaded)
            {
                AddHook();
            }
            else
            {
                window.Loaded += OnLoaded;
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            window.Loaded -= OnLoaded;
            AddHook();
        }

        private void AddHook() =>
            HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.AddHook(WndProc);

        private void ToggleMaximize()
        {
            if (window.WindowState == WindowState.Maximized)
            {
                SystemCommands.RestoreWindow(window);
            }
            else
            {
                SystemCommands.MaximizeWindow(window);
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            switch (message)
            {
                case WM_NCHITTEST:
                    if (IsOverButton(lParam))
                    {
                        SetHot(true);
                        handled = true;
                        return (IntPtr)HTMAXBUTTON;
                    }

                    SetHot(false);
                    break;
                case WM_NCMOUSEMOVE when wParam.ToInt32() == HTMAXBUTTON:
                    TrackLeave(hwnd);
                    SetHot(true);
                    break;
                case WM_NCMOUSELEAVE:
                    SetHot(false);
                    break;
                case WM_NCLBUTTONDOWN when wParam.ToInt32() == HTMAXBUTTON:
                    handled = true;
                    return IntPtr.Zero;
                case WM_NCLBUTTONUP when wParam.ToInt32() == HTMAXBUTTON:
                    handled = true;
                    ToggleMaximize();
                    return IntPtr.Zero;
            }

            return IntPtr.Zero;
        }

        private bool IsOverButton(IntPtr lParam)
        {
            button ??= window.FindName(buttonName) as FrameworkElement;
            if (button is not { IsVisible: true, ActualWidth: > 0 })
            {
                return false;
            }

            var raw = unchecked((int)(long)lParam);
            var x = (short)(raw & 0xFFFF);
            var y = (short)((raw >> 16) & 0xFFFF);

            var dpi = VisualTreeHelper.GetDpi(button);
            var origin = button.PointToScreen(new Point(0, 0));
            return x >= origin.X && x < origin.X + (button.ActualWidth * dpi.DpiScaleX)
                && y >= origin.Y && y < origin.Y + (button.ActualHeight * dpi.DpiScaleY);
        }

        private void SetHot(bool value)
        {
            if (button is not null && GetIsHot(button) != value)
            {
                SetIsHot(button, value);
            }
        }

        private static void TrackLeave(IntPtr hwnd)
        {
            var track = new TrackMouseEventData
            {
                Size = (uint)Marshal.SizeOf<TrackMouseEventData>(),
                Flags = TME_LEAVE | TME_NONCLIENT,
                Target = hwnd,
            };
            _ = TrackMouseEvent(ref track);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrackMouseEventData
        {
            public uint Size;
            public uint Flags;
            public IntPtr Target;
            public uint HoverTime;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TrackMouseEvent(ref TrackMouseEventData lpEventTrack);
    }
}
