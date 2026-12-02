// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace CalendarWidget;

/// <summary>
/// Anonymous usage statistics, sent to the author's own server (t.dayvu.app) over HTTPS.
///
/// What is sent, and nothing else:
/// - once a day (again that day, twice more at most, only if the setup changed since, so the day's
///   record shows how Dayvu ended up being used rather than its first two minutes): a random
///   install ID (made on this PC, not tied to the user), app version, Windows
///   version, the Windows region setting, and how Dayvu is set up (mode, transparency range, title
///   bar, monitors, display scale, start with Windows, signed in yes/no, light or dark calendar,
///   news on or off);
/// - when something breaks: the error's type and the app method it happened in (no message,
///   no file paths, nothing from the calendar page);
/// - when the user switches statistics off: one last "off" signal WITHOUT the install ID.
/// Never calendar content, account details, IP-derived data, or anything from the web page.
///
/// Company-friendly: one HTTPS request at a time to the product's own domain, through the
/// system proxy, short timeout, silent on any failure. IT can turn it off for everyone with
/// HKLM\Software\Policies\Dayvu DisableTelemetry=1 (also honoured: Windows' own diagnostic
/// data policy set to 0 / "Security"); then nothing at all is sent, not even the "off" signal.
/// </summary>
public static class Telemetry
{
    private const string Endpoint = "https://t.dayvu.app/event.php";
    private const string PolicyKey = @"Software\Policies\Dayvu";
    private const string InstallerKey = @"Software\Dayvu";  // written by the installer (its checkbox)
    private const int MaxErrorsPerDay = 5;
    private const int MaxPingsPerDay = 3;

    private static readonly HttpClient Http = CreateClient();
    private static AppSettings? settings;
    private static readonly HashSet<string> errorsSent = [];
    private static DateTime errorDay;

    /// <summary>IT turned statistics off by policy: send nothing, and the Settings switch is locked.</summary>
    public static bool DisabledByPolicy { get; } = ReadPolicy("DisableTelemetry") || WindowsDiagnosticsOff();

    /// <summary>IT turned the daily update check off by policy.</summary>
    public static bool UpdateCheckDisabledByPolicy { get; } = ReadPolicy("DisableUpdateCheck");

    /// <summary>IT turned the occasional news off by policy (no update check also means no news: same daily request slot).</summary>
    public static bool NewsDisabledByPolicy { get; } = ReadPolicy("DisableNews") || ReadPolicy("DisableUpdateCheck");

    public static bool Enabled => settings is { TelemetryEnabled: true } && !DisabledByPolicy;

    /// <summary>Wire up at startup: creates the install ID and applies the installer's checkbox.</summary>
    public static void Init(AppSettings s)
    {
        settings = s;
        bool dirty = false;
        if (string.IsNullOrEmpty(s.InstallId))
        {
            s.InstallId = Guid.NewGuid().ToString("N");
            dirty = true;
        }
        // the installer's checkbox can only switch statistics OFF (never back on, so an upgrade
        // with the default-checked box doesn't undo the user's own choice in Settings). Each
        // install writes a new stamp; act once per stamp.
        var (choice, stamp) = ReadInstallerChoice();
        if (stamp is not null && stamp != s.InstallerStampSeen)
        {
            s.InstallerStampSeen = stamp;
            dirty = true;
            if (choice == 0 && s.TelemetryEnabled)
            {
                SetEnabled(false);  // saves, and sends the one "off" signal
                dirty = false;
            }
        }
        if (dirty)
            s.Save();
    }

    /// <summary>The Settings switch. Turning it off sends one anonymous "off" signal, then nothing.</summary>
    public static void SetEnabled(bool on)
    {
        if (settings is null || settings.TelemetryEnabled == on)
            return;
        if (!on && !DisabledByPolicy)
            Post(new Dictionary<string, object?> { ["e"] = "optout", ["v"] = Version, ["os"] = OsName, ["build"] = OsBuild });
        settings.TelemetryEnabled = on;
        settings.Save();
    }

    /// <summary>How Dayvu is set up right now, for the daily ping.</summary>
    public sealed record Snapshot(string Mode, int TransparencyPercent, bool TitleBar, int Monitors, int ScalePercent,
        bool StartWithWindows, bool SignedIn, bool DarkCalendar, bool News);

    /// <summary>
    /// Sends today's ping if it hasn't gone out yet, or again if the setup changed since (the
    /// server keeps one record per install and day: the latest). The first ping of a new install
    /// leaves two minutes after start, before most people have signed in or picked a mode.
    /// </summary>
    public static async Task PingIfDueAsync(Func<Task<Snapshot>> snapshot)
    {
        if (!Enabled || settings is null)
            return;
        string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        bool newDay = settings.LastPingDay != today;
        if (!newDay && settings.PingsToday >= MaxPingsPerDay)
            return;
        Snapshot s;
        try { s = await snapshot(); }
        catch { return; }
        string state = s.ToString();
        if (!newDay && state == settings.LastPingState)
            return;
        if (await PostAsync(new Dictionary<string, object?>
            {
                ["e"] = "ping",
                ["id"] = settings.InstallId,
                ["v"] = Version,
                ["os"] = OsName,
                ["build"] = OsBuild,
                ["region"] = Region,
                ["mode"] = s.Mode,
                ["transp"] = Bucket(s.TransparencyPercent),
                ["bar"] = s.TitleBar,
                ["mon"] = Math.Clamp(s.Monitors, 1, 9),
                ["scale"] = Math.Clamp(s.ScalePercent, 50, 500),
                ["auto"] = s.StartWithWindows,
                ["signed"] = s.SignedIn,
                ["dark"] = s.DarkCalendar,
                ["news"] = s.News,
            }))
        {
            settings.PingsToday = newDay ? 1 : settings.PingsToday + 1;
            settings.LastPingDay = today;
            settings.LastPingState = state;
            settings.Save();
        }
    }

    /// <summary>Reports an error by type and the app method it came from; a few per day at most.</summary>
    public static void ReportError(Exception ex, string? where = null, bool wait = false) =>
        ReportError(ex.GetType().Name, where ?? WhereFrom(ex), wait);

    public static void ReportError(string type, string where, bool wait = false)
    {
        if (!Enabled || settings is null)
            return;
        string key = type + "|" + where;
        lock (errorsSent)
        {
            // the app runs for weeks: the per-day limit starts over each day
            var today = DateTime.Now.Date;
            if (today != errorDay) { errorsSent.Clear(); errorDay = today; }
            if (errorsSent.Count >= MaxErrorsPerDay || !errorsSent.Add(key))
                return;
        }
        var body = new Dictionary<string, object?>
        {
            ["e"] = "error", ["id"] = settings.InstallId, ["v"] = Version, ["os"] = OsName, ["build"] = OsBuild,
            ["type"] = Trim(type, 80), ["where"] = Trim(where, 120),
        };
        if (wait)
            PostAsync(body).Wait(TimeSpan.FromSeconds(3));  // the process is about to end
        else
            Post(body);
    }

    // ---------------- details ----------------

    public static string Version => UpdateChecker.Current.ToString();

    private static int OsBuild => Environment.OSVersion.Version.Build;

    private static string OsName => OsBuild >= 22000 ? "11" : Environment.OSVersion.Version.Major == 10 ? "10" : "other";

    // the user's Windows region setting (e.g. "CA"), not anything derived from the IP address
    private static string Region
    {
        get { try { return RegionInfo.CurrentRegion.TwoLetterISORegionName; } catch { return ""; } }
    }

    private static string Bucket(int percent) => percent switch
    {
        <= 0 => "0",
        <= 25 => "1-25",
        <= 50 => "26-50",
        _ => "51-95",
    };

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];

    // the first stack frame inside Dayvu's own code: "MainForm.SetClickThrough"
    private static string WhereFrom(Exception ex)
    {
        try
        {
            var frames = new System.Diagnostics.StackTrace(ex, false).GetFrames();
            foreach (var f in frames)
                if (f.GetMethod() is { DeclaringType: { } t } m && t.Namespace?.StartsWith("CalendarWidget") == true)
                    return (t.DeclaringType?.Name ?? t.Name) + "." + m.Name;
            if (frames.Length > 0 && frames[0].GetMethod() is { DeclaringType: { } t0 } m0)
                return t0.Name + "." + m0.Name;
        }
        catch { /* fall through */ }
        return "unknown";
    }

    private static HttpClient CreateClient()
    {
        // system proxy (the .NET default) plus the user's Windows credentials for proxies that
        // ask for them, as on many company networks
        var handler = new HttpClientHandler { DefaultProxyCredentials = CredentialCache.DefaultCredentials };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Dayvu/" + UpdateChecker.Current);
        return http;
    }

    private static void Post(Dictionary<string, object?> body) => _ = PostAsync(body);

    private static async Task<bool> PostAsync(Dictionary<string, object?> body)
    {
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var resp = await Http.PostAsync(Endpoint, content).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;  // offline, blocked by a firewall, server down: never bother the user
        }
    }

    private static bool ReadPolicy(string name)
    {
        foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            try
            {
                using var key = root.OpenSubKey(PolicyKey);
                if (key?.GetValue(name) is int v && v != 0)
                    return true;
            }
            catch { /* unreadable: not set */ }
        }
        return false;
    }

    // Windows' own diagnostic-data policy at 0 ("Security", Enterprise only): the organisation wants no telemetry
    private static bool WindowsDiagnosticsOff()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection");
            return key?.GetValue("AllowTelemetry") is int v && v == 0;
        }
        catch { return false; }
    }

    private static (int? Choice, string? Stamp) ReadInstallerChoice()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(InstallerKey);
            if (key is null)
                return (null, null);
            return (key.GetValue("UsageStatistics") as int?, key.GetValue("InstallStamp") as string);
        }
        catch { return (null, null); }
    }
}
