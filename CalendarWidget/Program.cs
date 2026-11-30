// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace CalendarWidget;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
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
    }
}
