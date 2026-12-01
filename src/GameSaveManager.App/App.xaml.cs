using System.IO;
using System.Windows;
using System.Windows.Threading;
using GameSaveManager.Core.Services;

namespace GameSaveManager.App;

/// <summary>
/// WPF application entry point with global crash resilience: unhandled
/// dispatcher/domain exceptions are written to a crash log (exe dir, with
/// Desktop/Downloads fallback) and surfaced to the user instead of dying silently.
/// </summary>
public partial class App : Application
{
    private const string CrashLogFileName = "GameSaveManager-crash.log";

    /// <summary>
    /// Messages already surfaced in a dialog this session. Layout exceptions can
    /// re-throw on every resize/layout pass — without this set the user gets a
    /// dialog storm (38 identical dialogs in one crash log). First occurrence of
    /// each unique error shows a dialog; repeats are logged-only.
    /// </summary>
    private readonly HashSet<string> _recentDialogErrors = new(StringComparer.Ordinal);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog(e.Exception);

        var dialogKey = $"{e.Exception.GetType().Name}: {e.Exception.Message}";
        if (_recentDialogErrors.Add(dialogKey))
        {
            MessageBox.Show(
                $"GameSaveManager hit an unexpected error and recovered it safely.\n\n" +
                $"{dialogKey}\n\n" +
                $"Details were appended to {CrashLogFileName} next to the .exe (or Downloads/Desktop). " +
                "Repeat occurrences of this error are logged silently.",
                "GameSaveManager — Recovered Error",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        e.Handled = true;
    }

    private void OnAppDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        WriteCrashLog(e.ExceptionObject);
    }

    /// <summary>
    /// Appends the exception (type, message, stack trace, UTC time) to the crash log.
    /// Prefers the exe directory; falls back to Desktop, then Downloads, so the log
    /// is always written even under kiosk-style read-only exe folders.
    /// </summary>
    internal static void WriteCrashLog(object? exception)
    {
        try
        {
            var envPaths = EnvironmentPaths.FromCurrentEnvironment();
            var message = $"""
                ─── {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC ───
                {exception}

                {(exception is Exception ex ? ex.StackTrace : string.Empty)}

                """;

            foreach (var candidate in new[] { AppContext.BaseDirectory, envPaths.Desktop, envPaths.Downloads })
            {
                try
                {
                    if (!Directory.Exists(candidate))
                    {
                        Directory.CreateDirectory(candidate);
                    }

                    File.AppendAllText(Path.Combine(candidate, CrashLogFileName), message);
                    break;
                }
                catch
                {
                    // Try the next fallback location.
                }
            }
        }
        catch
        {
            // Never throw from the crash logger itself.
        }
    }
}
