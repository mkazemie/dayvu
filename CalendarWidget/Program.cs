// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

namespace CalendarWidget;

internal static class Program
{
    /// <summary>Set by MainForm when the embedded browser died for good: start a fresh copy once this one has ended.</summary>
    public static bool RestartAfterExit { get; set; }

    /// <summary>This copy was started by such a recovery (so it won't restart again right away if the browser fails at once).</summary>
    public static bool StartedAsRecovery { get; private set; }

    private const string RecoveryArg = "--recovered";

    [STAThread]
    private static void Main(string[] args)
    {
        StartedAsRecovery = args.Contains(RecoveryArg);
        // re-running the app silently replaces nothing; the second instance just exits
        using var mutex = new Mutex(true, "CalendarWidget_SingleInstance", out bool createdNew);
        if (!createdNew)
            return;

        ApplicationConfiguration.Initialize();

        // errors are reported (type + app method only, see Telemetry.cs) if statistics are on;
        // the UI thread keeps WinForms' usual error dialog, exactly as before
        Application.ThreadException += (_, e) =>
        {
            Telemetry.ReportError(e.Exception);
            using var dialog = new ThreadExceptionDialog(e.Exception);
            if (dialog.ShowDialog() == DialogResult.Abort)
                Application.Exit();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                Telemetry.ReportError(ex, wait: true);  // the process is ending: give the report a moment
        };
        TaskScheduler.UnobservedTaskException += (_, e) => Telemetry.ReportError(e.Exception.InnerException ?? e.Exception);

        Application.Run(new MainForm());

        if (RestartAfterExit)
        {
            // let go of the single-instance lock first, or the new copy would see it and leave at once
            try { mutex.ReleaseMutex(); } catch { /* not ours to release: Dispose still closes it */ }
            mutex.Dispose();
            try { System.Diagnostics.Process.Start(Application.ExecutablePath, RecoveryArg); }
            catch { /* could not start: the user starts Dayvu again by hand */ }
        }
    }
}
