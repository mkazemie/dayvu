// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using System.Text.Json;
using System.Text.Json.Serialization;

namespace CalendarWidget;

public class AppSettings
{
    public int Transparency { get; set; } = 220;  // stored as window alpha, 13..255

    /// <summary>UI-facing value: how transparent the widget is, 0..95 % (95 keeps it faintly visible).</summary>
    [JsonIgnore]
    public int TransparencyPercent
    {
        get => Math.Clamp((int)Math.Round((1 - Transparency / 255.0) * 100), 0, 95);
        set => Transparency = (int)Math.Round(255 * (100 - Math.Clamp(value, 0, 95)) / 100.0);
    }

    /// <summary>
    /// How a NEW install starts (Martin, 2026-12-02): filling the screen, behind the desktop
    /// icons, a quarter-wide shadow on the left where the icons usually are, 10 % see-through.
    /// Set by MainForm on the first run only, not as property defaults: those would also reach
    /// an existing install whose older settings file lacks one of the keys.
    /// </summary>
    public void ApplyNewInstallDefaults()
    {
        Maximized = true;
        BehindDesktopIcons = true;
        EdgeShadowLeftPercent = 25;
        TransparencyPercent = 10;
    }

    // widget mode sits behind the desktop icons (live-wallpaper style, WorkerW reparenting)
    public bool BehindDesktopIcons { get; set; }

    // widget mode darkens the calendar's edges (fading from black to clear) so desktop icons
    // on top read against a smooth backdrop instead of calendar text; width in % of the
    // calendar, 0 = off. Their sum stays <= 100 - EdgeShadowSlider.MinGap.
    public int EdgeShadowLeftPercent { get; set; }
    public int EdgeShadowRightPercent { get; set; }

    // hover panel in a screen corner (click-through mode); redundant with the title bar, so toggleable
    public bool CornerPanelEnabled { get; set; } = true;

    // which screen corner hosts the hover panel: BottomRight, BottomLeft, TopRight, TopLeft
    public string PanelCorner { get; set; } = "BottomRight";

    // last background color seen under the title bar ("#RRGGBB"), so the chrome starts in the
    // calendar's light/dark theme instead of flashing the default until the page loads
    public string? ThemeColor { get; set; }

    // widget mode shows the title bar's buttons; off = a clean calendar (tray and hover panel
    // still reach everything). Interactive mode always shows the bar: it's the move handle.
    public bool ShowTitleBar { get; set; } = true;

    // interactive mode can move/resize/maximize the window; off locks it where it is
    public bool AllowMoveResize { get; set; } = true;

    // widget mode stays visible when Show Desktop (Win+D) or a desktop click raises the desktop
    public bool StayOnShowDesktop { get; set; } = true;

    // the tray icon shows today's day of the month instead of the app icon
    public bool TrayIconShowsDate { get; set; }

    // anonymous usage statistics (see Telemetry.cs): on unless the user, the installer's
    // checkbox or a company policy turned them off
    public bool TelemetryEnabled { get; set; } = true;

    // random ID made on this PC for the statistics; not tied to the user or the Google account
    public string? InstallId { get; set; }

    // local date (yyyy-MM-dd) of the last daily statistics ping
    public string? LastPingDay { get; set; }

    // how many pings went out that day, and the setup the last one reported: a changed setup
    // (signed in, another mode...) is reported again the same day, a few times at most
    public int PingsToday { get; set; }
    public string? LastPingState { get; set; }

    // the last installer run whose statistics checkbox was applied (its InstallStamp)
    public string? InstallerStampSeen { get; set; }

    // newest version already announced in the tray, so each release is announced only once
    public string? NotifiedVersion { get; set; }

    // local date (yyyy-MM-dd) of the last "update available" notification: the next one waits
    // two weeks (UpdateChecker.NoticeDue). Unset = set to today at start
    public string? LastUpdateNoticeDay { get; set; }

    // the version a one-click update was started for: the copy that starts next turns the
    // update's notification into "Dayvu is up to date" (or removes it) and clears this
    public string? UpdatingTo { get; set; }

    // occasional news from dayvu.app (see News.cs): on unless the user or a company policy turned it off
    public bool NewsEnabled { get; set; } = true;

    // local date (yyyy-MM-dd) Dayvu was first used on this PC; news stays quiet for the first weeks
    public string? FirstSeenDay { get; set; }

    // local date (yyyy-MM-dd) the last news message was shown: at most one per month
    public string? LastNewsDay { get; set; }

    // messages already shown, so each appears once
    public List<string> SeenNewsIds { get; set; } = [];

    // the message last shown and not opened yet: stays offered in Settings and the tray menu
    public NewsItem? CurrentNews { get; set; }

    // ---- free trial and licence (see Licensing.cs) ----

    // the licence key in use on this PC, once the user entered one
    public string? LicenseKey { get; set; }

    // the licence server's last answer and its signature: only what the signature covers is believed
    public string? LicenseAnswer { get; set; }
    public string? LicenseAnswerSig { get; set; }

    // UTC date (yyyy-MM-dd) the trial started here, for when the server can't be reached
    public string? TrialStartDay { get; set; }

    // the latest time seen (the server's, or this PC's clock): the trial never counts backwards
    public string? LicenseClockUtc { get; set; }

    // "N days left" reminders already shown (the steps in Licensing.ReminderDays), and the
    // one-time note that this version starts a trial
    public List<int> TrialRemindersShown { get; set; } = [];
    public bool TrialIntroShown { get; set; }

    // saved window bounds (borderless state); Width == 0 means "not set yet"
    public int WinX { get; set; }
    public int WinY { get; set; }
    public int WinW { get; set; }
    public int WinH { get; set; }

    // the window fills its screen (maximized). New installs start that way; WinX..WinH then
    // hold the size it returns to when restored
    public bool Maximized { get; set; }

    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CalendarWidget");

    public static string WebViewDataFolder => Path.Combine(DataFolder, "WebView2Data");

    private static string SettingsFile => Path.Combine(DataFolder, "settings.json");

    /// <summary>True when no settings file existed yet (used to start in interactive mode for sign-in).</summary>
    public static bool IsFirstRun => !File.Exists(SettingsFile);

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsFile)) ?? new AppSettings();
        }
        catch
        {
            // corrupt settings fall back to defaults
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // settings persistence is best-effort; never crash the widget over it
        }
    }
}
