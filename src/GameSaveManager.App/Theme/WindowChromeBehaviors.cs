using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace GameSaveManager.App.Theme;

/// <summary>
/// Shared custom title-bar behavior for every window (crash-log #4 work order:
/// borderless chrome is acceptable ONLY with a fully working replacement).
/// WindowChrome provides native drag / resize / snap / double-click-toggle;
/// this helper wires the caption buttons and a defensive DragMove fallback.
/// </summary>
public static class WindowChromeBehaviors
{
    /// <summary>Wire minimize / maximize-restore / close plus caption drag-fallback.</summary>
    public static void Attach(Window window, Border caption, Button minimize, Button maximize, Button close)
    {
        minimize.Click += (_, _) => window.WindowState = WindowState.Minimized;
        maximize.Click += (_, _) => Toggle(window);
        close.Click += (_, _) => window.Close();
        caption.MouseLeftButtonDown += (_, e) => CaptionMouseDown(window, e);
        window.StateChanged += (_, _) =>
            maximize.Content = window.WindowState == WindowState.Maximized ? "❐" : "□";
    }

    public static void Toggle(Window window)
        => window.WindowState = window.WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    /// <summary>
    /// Defensive fallback: with WindowChrome active the caption area is non-client
    /// (WM_NCHITTEST → HTCAPTION) so this rarely fires — but if WindowChrome is
    /// ever removed the title bar must still drag and double-click-toggle.
    /// </summary>
    public static void CaptionMouseDown(Window window, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            Toggle(window);
            return;
        }

        if (window.WindowState == WindowState.Normal && e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                window.DragMove();
            }
            catch (InvalidOperationException)
            {
                // DragMove throws when the left button is no longer down — harmless.
            }
        }
    }
}
