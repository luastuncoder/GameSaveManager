using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace GameSaveManager.App.Theme;

/// <summary>
/// Applies the Windows immersive dark title bar via DwmSetWindowAttribute
/// (WPF interop) so the launcher keeps its dark look down to the chrome.
/// </summary>
public static class WpfDarkTitleBarHelper
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModePre2004 = 19;

    public static void ApplyDarkTitleBar(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var enabled = 1;
            if (DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModePre2004, ref enabled, sizeof(int));
            }
        }
        catch
        {
            // Title bar tinting is cosmetic — never break startup.
        }
    }
}
