using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace WhisperDesk.App.Services;

public sealed class WpfClipboardService : IClipboardService
{
    // Windows only lets one process own the clipboard at a time, so SetText throws a COMException
    // (CLIPBRD_E_CANT_OPEN) when another app is mid-copy. Retry briefly before giving up.
    public void SetText(string text)
    {
        const int maxAttempts = 10;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text ?? string.Empty, copy: true);
                return;
            }
            catch (COMException) when (attempt < maxAttempts)
            {
                Thread.Sleep(50);
            }
            catch (COMException exception)
            {
                throw new InvalidOperationException(
                    "The Windows clipboard is in use by another application. Try again in a moment.",
                    exception);
            }
        }
    }
}
