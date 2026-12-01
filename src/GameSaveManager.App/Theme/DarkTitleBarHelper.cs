using System.Runtime.InteropServices;

namespace GameSaveManager.App.Theme;

/// <summary>
/// Applies the Windows dark title bar via DwmSetWindowAttribute so the caption
/// blends seamlessly with the dark gaming theme. Safe no-op on non-Windows hosts.
/// </summary>
public static class DarkTitleBarHelper
{
    private const int DwmWaUseImmersiveDarkMode = 20;
    private const int DwmWaUseImmersiveDarkModeLegacy = 19;
    private const int DwmWaWindowCornerPreference = 33;
    private const int DwmWindowCornerPreferenceRound = 2;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttr,
        ref int pvAttr,
        int cbAttr);

    public static void ApplyDarkTitleBar(Form form)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var handle = form.Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var dark = 1;
            var result = DwmSetWindowAttribute(handle, DwmWaUseImmersiveDarkMode, ref dark, sizeof(int));
            if (result != 0)
            {
                // Older Windows 10 builds use attribute 19
                DwmSetWindowAttribute(handle, DwmWaUseImmersiveDarkModeLegacy, ref dark, sizeof(int));
            }

            var corner = DwmWindowCornerPreferenceRound;
            DwmSetWindowAttribute(handle, DwmWaWindowCornerPreference, ref corner, sizeof(int));
        }
        catch
        {
            // Title bar theming is cosmetic — never break startup on restricted VMs
        }
    }
}
