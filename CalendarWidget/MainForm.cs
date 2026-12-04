// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CalendarWidget;

public class MainForm : Form
{
    private const string CalendarUrl = "https://calendar.google.com/calendar/u/0/r";

    private readonly AppSettings settings = AppSettings.Load();
    private readonly bool firstRun = AppSettings.IsFirstRun;
    private readonly WebView2 webView = new()
    {
        Dock = DockStyle.Fill,
        DefaultBackgroundColor = Color.FromArgb(32, 33, 36),  // no white flash while pages load
    };
    private readonly NotifyIcon tray = new();
    private readonly System.Windows.Forms.Timer hoverPoll = new() { Interval = 100 };
    private readonly HoverPanel hoverPanel;
    private readonly TitleBar titleBar;
    private SettingsForm? settingsForm;

    private Theme theme;                  // chrome colors, following the calendar page's background
    private bool isClickThrough;
    private bool previewLook;             // interactive mode showing the widget look while Settings is open
    private DateTime? hoverHideDeadline;  // set while the panel is visible but the mouse has left it
    private int guardTick;                // periodic re-assert of click-through styles
    private int styleBurst;               // fast re-assert right after enabling (Chrome recreates windows)
    private int attachCheckTick;          // throttle for the behind-icons re-attach watchdog
    private bool attachedToDesktop;       // reparented into WorkerW (behind the desktop icons)
    private IntPtr attachedWorkerW;       // the specific WorkerW we parented into; its destruction = orphaned
    private DateTime nextAttachTry;       // after a failed attach, when the watchdog may try again
    private Rectangle boundsBeforeAttach; // screen bounds to restore on detach (child coords are parent-relative)
    private bool maximizedBeforeAttach;   // attached windows are always Normal; re-maximize on detach
    private Rectangle normalBoundsBeforeAttach;  // the pre-maximize rect to give back to RestoreBounds
    private readonly HashSet<IntPtr> clickThroughApplied = [];  // windows WE made transparent
    private readonly System.Windows.Forms.Timer updateTimer = new() { Interval = 60_000 };  // first check a minute after start
    private DateTime lastUpdateAnswerUtc;  // when a check last got an answer (MinValue: not since start)
    private bool checkingForUpdate;
    private UpdateChecker.Release? availableUpdate;
    private bool updating;         // the one-click update is downloading or starting
    private string? updateStatus;  // what it is doing, for Settings and the tray
    private readonly CancellationTokenSource updateCancel = new();  // stops a download when Dayvu closes
    private readonly System.Windows.Forms.Timer displaySettle = new() { Interval = 1500 };  // snap-back after monitors settle
    private readonly System.Windows.Forms.Timer dateTimer = new() { Interval = 60_000 };    // tray date icon rollover
    private readonly System.Windows.Forms.Timer pingTimer = new() { Interval = 120_000 };   // statistics: 2 min after start, then hourly
    private Icon? dateIcon;
    private int desktopCheckTick;     // throttle for the "still above the desktop?" check
    private bool inSizeMove;          // the user is dragging or resizing: never move the window under them
    private string dateIconKey = "";  // day + taskbar theme + mode the current tray icon was drawn for  // widget lifted over the desktop window (Show Desktop / desktop click)

    /// <summary>Raised when an option changes outside Settings (tray menu), so Settings can follow.</summary>
    public event EventHandler? OptionsChanged;

    /// <summary>A newer release found by the daily update check, or null.</summary>
    public UpdateChecker.Release? AvailableUpdate => availableUpdate;
    /// <summary>What the one-click update is doing right now ("Downloading update… 40%"), or null.</summary>
    public string? UpdateStatus => updateStatus;
    public event EventHandler? AvailableUpdateChanged;

    /// <summary>The news message last shown and not opened yet (see News.cs), or null.</summary>
    public NewsItem? CurrentNews => News.Current(settings);
    public bool NewsEnabled => News.Enabled(settings);
    public event EventHandler? NewsChanged;

    /// <summary>Free trial / licence state (see Licensing.cs); NotNeeded while licensing is not switched on.</summary>
    public LicenseStatus License { get; private set; } = new(LicenseKind.NotNeeded);
    public event EventHandler? LicenseChanged;
    private readonly System.Windows.Forms.Timer licenseTimer = new() { Interval = 20_000 };  // first check 20 s after start
    private DateTime lastLicenseAnswerUtc;
    private bool checkingLicense;
    private bool lockedPageShown;  // the calendar is replaced by the "trial ended" page
    private bool widgetBeforeLock; // it was in widget mode when that page took over: return to it afterwards

    private Action? balloonClick;  // what a click on the tray notification now showing does
    private bool shuttingDown;     // Dayvu is closing or Windows is signing out: the browser going away is expected
    private DateTime lastPageReload;
    private readonly DateTime startedAt = DateTime.UtcNow;

    public MainForm()
    {
        Text = "Dayvu";
        FormBorderStyle = FormBorderStyle.None;  // always borderless; TitleBar is the caption in interactive mode
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = InitialBounds();
        // a new install opens filling the screen (a calendar wants the room, and people did
        // not find how to make the small default window bigger) with the look most people
        // end up choosing. Later starts keep what the user left (OnLoad maximizes; the
        // bounds above are what "restore" returns to).
        if (firstRun)
            settings.ApplyNewInstallDefaults();
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { /* keep default */ }

        // the bar is a separate owned window floating over the form's top edge; the padding
        // reserves that strip so the calendar never renders underneath it. The bar sizes
        // itself for its monitor's DPI and reports changes, so the strip always matches.
        titleBar = new TitleBar(this, ToggleClickThrough, ShowSettings, ToggleMaximize);
        titleBar.BarHeightChanged += (_, _) =>
        {
            ApplyPadding();
            titleBar.Reposition();
            ApplyEdgeShadows();  // the corner blend follows the buttons' size
        };
        ApplyPadding();
        Controls.Add(webView);

        hoverPanel = new HoverPanel(ToggleClickThrough, ShowSettings);

        // last known calendar theme, so the chrome starts in the right colors before the page loads
        theme = Theme.FromHex(settings.ThemeColor) ?? Theme.Dark;
        ApplyThemeColors();

        SetupTray();
        // notifications with buttons (Notifications.cs); a click comes back as its argument
        Toasts.Init(OnNotificationClick);
        ShowUpdateResult();
#if DEBUG
        StartTestNotifyHook();
#endif
        hoverPoll.Tick += (_, _) => CheckMouseHover();
        hoverPoll.Start();

        updateTimer.Tick += async (_, _) => await CheckForUpdateAsync();
        if (!Telemetry.UpdateCheckDisabledByPolicy)
        {
            updateTimer.Start();
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }

        // anonymous usage statistics: at most one ping per day (Telemetry.cs lists what is sent)
        Telemetry.Init(settings);
        News.Init(settings);
        if (UpdateChecker.StartCounting(settings.LastUpdateNoticeDay, DateTime.Today) is { } countFrom)
        {
            settings.LastUpdateNoticeDay = countFrom;
            settings.Save();
        }

        // free trial and licence (Licensing.cs): nothing happens here until licensing is switched on
        Licensing.Init(settings);
        License = Licensing.Status(settings);
        if (Licensing.Active)
        {
            licenseTimer.Tick += async (_, _) => await CheckLicenseAsync();
            licenseTimer.Start();
        }

        // a desktop calendar is only useful if it's there after a restart: new installs start with
        // Windows (Settings > General switches it off). Existing installs keep what they had.
        if (firstRun)
        {
            try { SettingsForm.SetStartup(true); }
            catch { /* registry not writable: the Settings switch still shows the real state */ }
        }
        Microsoft.Win32.SystemEvents.SessionEnding += OnSessionEnding;
        pingTimer.Tick += async (_, _) =>
        {
            // 2 minutes after start, half an hour later, then hourly; Telemetry sends only what is due
            pingTimer.Interval = pingTimer.Interval == 120_000 ? 1_800_000 : 3_600_000;
            await Telemetry.PingIfDueAsync(TelemetrySnapshotAsync);
        };
        pingTimer.Start();

        displaySettle.Tick += (_, _) => { displaySettle.Stop(); EnsureOnScreen(); };
        dateTimer.Tick += (_, _) => UpdateTrayIcon();
        // taskbar switched light/dark: redraw the date icon to match
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    // A minute after start, then once a day. The timer ticks hourly and a check that got no
    // answer (no network yet at login, VPN, proxy) simply runs again on the next tick, where
    // it used to wait a whole day. The day is counted on the clock, so sleep counts too.
    // A newer version is offered at once in Settings, in the tray menu and in the tray icon's
    // tooltip. The tray notification comes at most every two weeks (UpdateChecker.NoticeDue),
    // so several releases in a row don't nag. Each of them starts the update itself (StartUpdate).
    private async Task CheckForUpdateAsync()
    {
        updateTimer.Interval = (int)TimeSpan.FromHours(1).TotalMilliseconds;
        if (checkingForUpdate || shuttingDown || DateTime.UtcNow - lastUpdateAnswerUtc < TimeSpan.FromHours(23))
            return;
        checkingForUpdate = true;
        try
        {
            var result = await UpdateChecker.CheckAsync();
            if (IsDisposed || shuttingDown)
                return;
            if (result.Answered)
                lastUpdateAnswerUtc = DateTime.UtcNow;
            if (result.Answered && result.Newer is null && !updating)
            {
                UpdateInstaller.CleanUp();  // the installer an update left behind
                Toasts.Remove(UpdateTag);   // and an offer still in the notification centre (updated by hand)
            }
            if (result.Newer is { } release)
            {
                SetAvailableUpdate(release);
                // asked on every check, not only when the version changes: a notification held
                // back today is due once the quiet days are over
                if (!updating && UpdateChecker.NoticeDue(release, settings.NotifiedVersion, settings.LastUpdateNoticeDay, DateTime.Today))
                {
                    settings.NotifiedVersion = release.Version.ToString();
                    settings.LastUpdateNoticeDay = UpdateChecker.Day(DateTime.Today);
                    settings.Save();
                    ShowUpdateOffer(release.Version);
                    return;  // one notification at a time: news waits for the next check
                }
            }
            await CheckForNewsAsync();
        }
        finally
        {
            checkingForUpdate = false;
        }
    }

    // back from sleep: the network needs a moment, then look right away instead of waiting
    // for the next hourly tick (a laptop that only ever sleeps would otherwise check late)
    private void OnPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode != Microsoft.Win32.PowerModes.Resume || IsDisposed || !IsHandleCreated)
            return;
        BeginInvoke(() =>  // raised on a system thread
        {
            updateTimer.Stop();
            updateTimer.Interval = 120_000;
            updateTimer.Start();
        });
    }

    // Stays on screen until answered. "Update now" keeps it there and the download's
    // progress takes its place (StartUpdate); "Later" only closes it.
    private void ShowUpdateOffer(Version version)
    {
        if (!Toasts.Show(UpdateTag, "Update available", $"Dayvu {version} is ready to install.", click: "settings", sticky: true,
                buttons: [new ToastButton("Update now", "update", KeepOpen: true), ToastButton.Dismiss("Later")]))
            ShowBalloon("Update available", $"Dayvu {version} is out. Click here to update.", StartUpdate);
    }

    private void SetAvailableUpdate(UpdateChecker.Release release)
    {
        if (release == availableUpdate)
            return;
        availableUpdate = release;
        if (updateStatus is null)
            tray.Text = $"Dayvu (update available: {release.Version})";
        AvailableUpdateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OpenUpdatePage()
    {
        if (availableUpdate is { } update)
            SettingsForm.OpenUrl(update.PageUrl);
    }

    // "Update now" on the notification. It may be clicked days later from the notification
    // centre, also after a restart (Windows even starts Dayvu for it): ask again what the
    // newest version is when this copy has not looked yet.
    private async void UpdateFromNotification()
    {
        try
        {
            if (availableUpdate is null && !checkingForUpdate && !Telemetry.UpdateCheckDisabledByPolicy)
            {
                checkingForUpdate = true;
                try
                {
                    var result = await UpdateChecker.CheckAsync();
                    if (IsDisposed || shuttingDown)
                        return;
                    if (result.Newer is { } release)
                        SetAvailableUpdate(release);
                }
                finally
                {
                    checkingForUpdate = false;
                }
            }
            if (availableUpdate is null)
                Toasts.Remove(UpdateTag);  // nothing newer (or no answer): don't leave the notification waiting
            else
                StartUpdate();
        }
        catch (Exception ex)
        {
            Telemetry.ReportError(ex);  // async void: nothing else would see it
        }
    }

    /// <summary>
    /// The one-click update (UpdateInstaller.cs): download the new installer, check it is
    /// ours, start it. Windows asks its "allow changes?" question; the installer then closes
    /// this copy, replaces the files and starts Dayvu again. Whatever goes wrong on the way
    /// ends with the download page in the browser, where the user downloads it by hand.
    /// </summary>
    public async void StartUpdate()
    {
        if (availableUpdate is not { } update || updating || shuttingDown)
            return;
        updating = true;
        try
        {
            SetUpdateStatus("Downloading update…");
            // one notification follows the whole update, changed in place: the offer (if it
            // is still up) becomes the download's progress bar, then "Installing…", and the
            // new copy turns it into "Dayvu is up to date" (ShowUpdateResult)
            string title = $"Updating to Dayvu {update.Version}";
            bool notice = Toasts.Show(UpdateTag, title, click: "settings", progress: new ToastProgress("Downloading…", null));
            bool downloading = true;  // progress reports arrive as messages: late ones must not overwrite the next step
            var progress = new Progress<int>(percent =>
            {
                if (!downloading || shuttingDown || IsDisposed)
                    return;
                SetUpdateStatus($"Downloading update… {percent}%");
                if (notice)
                    notice = Toasts.SetProgress(UpdateTag, new ToastProgress("Downloading…", percent));  // false: closed by the user, leave it closed
            });
            string? installer = await UpdateInstaller.PrepareAsync(update.Version, progress, updateCancel.Token);
            downloading = false;
            if (IsDisposed || shuttingDown)
                return;
            if (installer is null)
            {
                SetUpdateStatus(null);
                Toasts.Remove(UpdateTag);
                OpenUpdatePage();
                return;
            }
            SetUpdateStatus("Starting update…");
            if (notice)
                notice = Toasts.SetProgress(UpdateTag, new ToastProgress("Starting…", null));
            // remembered across the restart, so the new copy can say that it worked
            settings.UpdatingTo = update.Version.ToString();
            settings.Save();
            switch (UpdateInstaller.Launch(installer, out var setup))
            {
                case UpdateInstaller.Started.Yes:
                    // the installer closes Dayvu within seconds. If it ends and Dayvu is still
                    // here (the user said no to Windows' question, or cancelled), or nothing
                    // happened for two minutes, the offer comes back
                    SetUpdateStatus("Installing update…");
                    if (notice)
                        Toasts.SetProgress(UpdateTag, new ToastProgress("Installing…", null));
                    try
                    {
                        using (setup)
                        {
                            var limit = Task.Delay(TimeSpan.FromMinutes(2), updateCancel.Token);
                            if (setup is not null)
                                await Task.WhenAny(setup.WaitForExitAsync(updateCancel.Token), limit);
                            else
                                await limit;
                        }
                        await Task.Delay(TimeSpan.FromSeconds(3), updateCancel.Token);
                    }
                    catch (OperationCanceledException) { return; }
                    break;
                case UpdateInstaller.Started.Failed:
                    OpenUpdatePage();
                    break;
                // Declined: the user said no to Windows' question; nothing more to do
            }
            // still here: the update did not happen
            settings.UpdatingTo = null;
            settings.Save();
            Toasts.Remove(UpdateTag);
            if (!IsDisposed && !shuttingDown)
                SetUpdateStatus(null);
        }
        catch (Exception ex)
        {
            Telemetry.ReportError(ex);  // async void: nothing else would see it
        }
        finally
        {
            updating = false;
        }
    }

    // At start: the copy before this one began an update (StartUpdate). Its notification
    // still says "Installing…": say how it ended, or take it away when nothing was installed.
    private void ShowUpdateResult()
    {
        if (settings.UpdatingTo is not { } target)
            return;
        settings.UpdatingTo = null;
        settings.Save();
        Toasts.Remove(UpdateTag);
        if (Version.TryParse(target, out var version) && UpdateChecker.Current >= version)
        {
            Toasts.Show("updated", "Dayvu is up to date", $"Version {UpdateChecker.Current} is installed.", click: "new",
                buttons: [new ToastButton("What's new", "new")]);
        }
    }

    private void SetUpdateStatus(string? status)
    {
        if (updateStatus == status)
            return;
        updateStatus = status;
        if (availableUpdate is { } update)
            tray.Text = status is null ? $"Dayvu (update available: {update.Version})" : $"Dayvu ({status})";
        AvailableUpdateChanged?.Invoke(this, EventArgs.Empty);
    }

    // occasional news from dayvu.app, with the daily update check. News.cs holds the limits
    // (quiet first weeks, one message a month, each once); a message is announced once in the
    // tray and stays offered in Settings and the tray menu until it is opened.
    private async Task CheckForNewsAsync()
    {
        var before = settings.CurrentNews;
        if (CurrentNews != before)
            NewsChanged?.Invoke(this, EventArgs.Empty);  // the offered message went out of date
        var item = await News.CheckAsync(settings);
        if (item is null || !News.Enabled(settings))
            return;
        News.MarkShown(settings, item);
        NewsChanged?.Invoke(this, EventArgs.Empty);
        Notify("news", item.Title, item.Text, click: "news", buttons: [new ToastButton("Read more", "news")]);
    }

    /// <summary>Open the offered message's page in the browser; that also takes the offer away.</summary>
    public void OpenNews()
    {
        if (CurrentNews is not { } item)
            return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(item.Url) { UseShellExecute = true }); }
        catch { return; }  // no default browser: keep the offer
        Toasts.Remove("news");
        settings.CurrentNews = null;
        settings.Save();
        NewsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetNewsEnabled(bool on)
    {
        if (settings.NewsEnabled == on)
            return;
        settings.NewsEnabled = on;
        if (!on)
        {
            settings.CurrentNews = null;
            Toasts.Remove("news");
        }
        OptionChanged();
        NewsChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---------------- free trial and licence ----------------

    // 20 seconds after start, then hourly: asks the licence server once a day (a check with no
    // answer runs again on the next tick) and re-reads the state every time, so the trial's
    // last day ends without a restart.
    private async Task CheckLicenseAsync()
    {
        licenseTimer.Interval = (int)TimeSpan.FromHours(1).TotalMilliseconds;
        if (checkingLicense || shuttingDown)
            return;
        checkingLicense = true;
        try
        {
            Licensing.NoteClock(settings);
            if (DateTime.UtcNow - lastLicenseAnswerUtc >= TimeSpan.FromHours(20) && await Licensing.RefreshAsync(settings))
                lastLicenseAnswerUtc = DateTime.UtcNow;
            if (!IsDisposed && !shuttingDown)
                ApplyLicense(announce: true);
        }
        finally
        {
            checkingLicense = false;
        }
    }

    /// <summary>Re-read the licence state and make the app follow it: Settings, tray, reminders, the locked page.</summary>
    private void ApplyLicense(bool announce)
    {
        var before = License;
        License = Licensing.Status(settings);
        if (License != before)
            LicenseChanged?.Invoke(this, EventArgs.Empty);
        ShowLockedPage(License.Locked);
        if (License.Kind != LicenseKind.Trial)
            Toasts.Remove(TrialTag);  // licensed (or the trial is over and its page says so): a "days left" reminder is out of date
        if (!announce)
            return;
        if (License.Kind == LicenseKind.Trial && !settings.TrialIntroShown)
        {
            // once, so nobody is surprised later; also for people who updated from a free version
            settings.TrialIntroShown = true;
            settings.Save();
            Notify(TrialTag, "Dayvu free trial", $"You can use Dayvu free for {Days(License.TrialDaysLeft)}. Settings shows how long is left.", click: "settings");
        }
        else if (Licensing.DueReminder(settings, License) is { } left)
        {
            // stays on screen until answered, so it is not missed
            Notify(TrialTag, "Dayvu free trial", left == 1
                ? "Your free trial ends tomorrow. Get a licence to keep your calendar on the desktop."
                : $"Your free trial ends in {left} days. Get a licence to keep your calendar on the desktop.", click: "buy", sticky: true,
                buttons: [new ToastButton("Get a licence", "buy"), ToastButton.Dismiss("Later")]);
        }
    }

    private static string Days(int n) => n == 1 ? "1 day" : n + " days";

    public void OpenBuyPage() => SettingsForm.OpenUrl(Licensing.BuyUrl);

    /// <summary>Ask for a licence key and start using it on this PC.</summary>
    public async void EnterLicenseKey()
    {
        string? key = LicenseKeyDialog.Ask(settingsForm is { Visible: true } ? settingsForm : this);
        if (key is null)
            return;
        string? problem = await Licensing.ActivateAsync(settings, key);
        if (IsDisposed)
            return;
        ApplyLicense(announce: false);
        if (problem is null)
            Notify("licence", "Dayvu", "Thank you! Your licence is active on this PC.");
        else
            MessageBox.Show(settingsForm is { Visible: true } ? settingsForm : this, problem, "Dayvu", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>Stop using the licence key on this PC, so it can be moved to another one.</summary>
    public async void RemoveLicenseKey()
    {
        IWin32Window owner = settingsForm is { Visible: true } ? settingsForm : this;
        if (MessageBox.Show(owner, "Remove the licence key from this PC? You can then use it on another one.", "Dayvu",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;
        bool done = await Licensing.ReleaseAsync(settings);
        if (IsDisposed)
            return;
        ApplyLicense(announce: false);
        if (!done)
            MessageBox.Show(owner, "Couldn't reach the licence server. Check your internet connection and try again.", "Dayvu",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // The trial is over: the calendar gives way to a page that says so, with the two ways on.
    // It needs clicking, so the window goes interactive and widget mode stays off while it shows.
    private void ShowLockedPage(bool locked)
    {
        if (locked == lockedPageShown || webView.CoreWebView2 is null)
            return;
        lockedPageShown = locked;
        if (locked)
        {
            widgetBeforeLock |= isClickThrough;
            EnsureInteractive();
            // leaving widget mode without a click from the user (at start, or when the trial
            // runs out) can leave the window above its own title bar: put the bar back on
            // top, now and once the mode switch has settled
            KeepTitleBarOnTop();
            BeginInvoke(KeepTitleBarOnTop);
            webView.CoreWebView2.NavigateToString(LockedPage(License.Unchecked));
        }
        else
        {
            ShowCalendar();
            if (widgetBeforeLock && !isClickThrough)
                SetClickThrough(true);  // back to the desktop, as it was before the page took over
            widgetBeforeLock = false;
        }
    }

    /// <summary>Load the calendar, or the "trial ended" page in its place: every way to the calendar goes through here.</summary>
    private void ShowCalendar()
    {
        if (webView.CoreWebView2 is null)
            return;
        lockedPageShown = false;
        if (License.Locked)
            ShowLockedPage(true);
        else
            webView.CoreWebView2.Navigate(CalendarUrl);
    }

    private string LockedPage(bool couldNotCheck)
    {
        string bg = ColorTranslator.ToHtml(theme.Back), fg = ColorTranslator.ToHtml(theme.Fore), accent = ColorTranslator.ToHtml(theme.Accent);
        string title = couldNotCheck ? "Dayvu couldn't check your licence" : "Your free trial has ended";
        string text = couldNotCheck
            ? "Connect this PC to the internet and Dayvu will check again within the hour."
            : "Get a licence to put your calendar back on the desktop. Already have one? Enter its key.";
        return $$"""
            <!doctype html><html><head><meta charset="utf-8"><style>
            html,body{height:100%;margin:0}
            body{display:flex;align-items:center;justify-content:center;background:{{bg}};color:{{fg}};
                 font:16px/1.5 "Segoe UI",system-ui,sans-serif;text-align:center}
            main{max-width:30em;padding:2em}
            h1{font-size:1.6em;font-weight:600;margin:0 0 .4em}
            p{margin:0 0 1.6em;opacity:.8}
            button{font:inherit;padding:.6em 1.4em;margin:0 .3em .6em;border-radius:6px;cursor:pointer;
                   border:1px solid {{accent}};background:transparent;color:{{fg}}}
            button.main{background:{{accent}};color:{{bg}}}
            </style></head><body><main>
            <h1>{{title}}</h1><p>{{text}}</p>
            <button class="main" onclick="chrome.webview.postMessage({license:'buy'})">Get a licence</button>
            <button onclick="chrome.webview.postMessage({license:'key'})">Enter licence key</button>
            </main></body></html>
            """;
    }

    // ---------------- notifications ----------------

    private const string UpdateTag = "update", TrialTag = "trial";
    private int alertCount;  // calendar alerts get a tag each, so one does not replace another

    /// <summary>
    /// Every notification goes through here (or straight to Toasts.Show for the update's own).
    /// click and the buttons carry an argument that comes back to OnNotificationClick, also
    /// days later from the notification centre. sticky = stays on screen until answered.
    /// Where Windows can't show it that way, the old tray balloon appears instead: no buttons,
    /// and a click does what a click on the notification would.
    /// </summary>
    private void Notify(string tag, string title, string text, string click = "", bool sticky = false, ToastButton[]? buttons = null)
    {
        if (!Toasts.Show(tag, title, text, click, sticky, buttons))
            ShowBalloon(title, text, click.Length == 0 ? null : () => OnNotificationClick(click));
    }

    private void OnNotificationClick(string argument)
    {
        if (IsDisposed || shuttingDown)
            return;
        switch (argument)
        {
            case "update": UpdateFromNotification(); break;
            case "settings": ShowSettings(); break;
            case "news": OpenNews(); break;
            case "buy": OpenBuyPage(); break;
            case "new": SettingsForm.OpenUrl(UpdateChecker.WhatsNewUrl); break;
        }
    }

#if DEBUG
    // Test hook, in builds from source only: write one word into test-notify.txt in the data
    // folder and that notification appears within a second (how each was checked on the lab PC).
    private readonly System.Windows.Forms.Timer testNotifyTimer = new() { Interval = 1000 };

    private void StartTestNotifyHook()
    {
        string file = Path.Combine(AppSettings.DataFolder, "test-notify.txt");
        testNotifyTimer.Tick += (_, _) =>
        {
            if (!File.Exists(file))
                return;
            string word;
            try { word = File.ReadAllText(file).Trim(); File.Delete(file); } catch { return; }
            switch (word)
            {
                case "offer": ShowUpdateOffer(new Version(9, 9, 9)); break;
                case "updated": settings.UpdatingTo = UpdateChecker.Current.ToString(); ShowUpdateResult(); break;
                case "news": Notify("news", "Dayvu on your other screens", "A short message about something new.", click: "news", buttons: [new ToastButton("Read more", "news")]); break;
                case "intro": Notify(TrialTag, "Dayvu free trial", "You can use Dayvu free for 30 days. Settings shows how long is left.", click: "settings"); break;
                case "trial": Notify(TrialTag, "Dayvu free trial", "Your free trial ends in 3 days. Get a licence to keep your calendar on the desktop.", click: "buy", sticky: true,
                    buttons: [new ToastButton("Get a licence", "buy"), ToastButton.Dismiss("Later")]); break;
                case "thanks": Notify("licence", "Dayvu", "Thank you! Your licence is active on this PC."); break;
                case "progress": Toasts.Show(UpdateTag, "Updating to Dayvu 9.9.9", click: "settings", progress: new ToastProgress("Downloading…", null)); break;
                case "installing": Toasts.SetProgress(UpdateTag, new ToastProgress("Installing…", null)); break;
                default:
                    if (int.TryParse(word, out int percent))
                        Toasts.SetProgress(UpdateTag, new ToastProgress("Downloading…", percent));
                    break;
            }
        };
        testNotifyTimer.Start();
    }
#endif

    private void ShowBalloon(string title, string text, Action? onClick)
    {
        balloonClick = onClick;
        tray.BalloonTipTitle = title;
        tray.BalloonTipText = text;
        tray.ShowBalloonTip(10000);
    }

    // native window behaviors (Aero Snap, drag-to-top / double-click maximize) require these
    // styles; the frame and caption they'd normally draw are removed in WM_NCCALCSIZE below
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style |= NativeMethods.WS_CAPTION | NativeMethods.WS_THICKFRAME | NativeMethods.WS_MAXIMIZEBOX;
            return cp;
        }
    }

    public void ToggleMaximize()
    {
        if (!settings.AllowMoveResize)
            return;
        WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        titleBar?.Reposition();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        titleBar?.Reposition();
    }

    private Rectangle InitialBounds()
    {
        if (settings.WinW > 0)
            return new Rectangle(settings.WinX, settings.WinY, settings.WinW, settings.WinH);
        return DefaultBounds();
    }

    private Rectangle DefaultBounds()
    {
        // default: right side of the primary work area (no handle yet: DeviceDpi is the primary's)
        var wa = Screen.PrimaryScreen!.WorkingArea;
        int gap = LogicalToDeviceUnits(20);
        int w = Math.Min(LogicalToDeviceUnits(1000), wa.Width / 2);
        return new Rectangle(wa.Right - w - gap, wa.Top + gap, w, wa.Height - 2 * gap);
    }

    // moved to a monitor with another scale: keep the resize frame matched to it (the bar
    // rescales itself on its own DPI change and reports back through BarHeightChanged)
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyPadding();
        titleBar.Reposition();
    }

    /// <summary>
    /// Interactive mode: the title bar's strip on top and a thin side/bottom frame that
    /// doubles as resize grips (see WM_NCHITTEST), scaled to the current DPI. Widget mode
    /// reserves nothing: the calendar fills the window and the bar is only its buttons,
    /// floating over the top right corner (the page blends them in: ApplyEdgeShadows).
    /// A full-width strip there read as a line across the top of the desktop.
    /// </summary>
    private Padding ModePadding()
    {
        if (isClickThrough)
            return Padding.Empty;
        int frame = LogicalToDeviceUnits(6);
        return new Padding(frame, titleBar.BarHeight, frame, frame);
    }

    private void ApplyPadding() => Padding = ModePadding();

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        // start the bar on the owner's monitor so it is created at that monitor's DPI
        titleBar.Location = PointToScreen(Point.Empty);
        titleBar.Show(this);  // owned: always floats directly above the main window
        titleBar.Reposition();

        EnsureOnScreen();  // e.g. saved on a monitor that's gone now
        titleBar.AllowMove = settings.AllowMoveResize;
        UpdateTrayIcon();

        // first run: stay interactive so the user can sign in to Google;
        // afterwards the widget always starts in click-through mode
        if (settings.Maximized)
            WindowState = FormWindowState.Maximized;  // on the screen the saved bounds are on
        SetClickThrough(!firstRun);
        if (firstRun)
        {
            Notify("welcome", "Dayvu", "Sign in to Google Calendar, then use the tray menu or the "
                + "hover panel (bottom-right of the screen) to enable click-through mode.");
        }

        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, AppSettings.WebViewDataFolder);
            await webView.EnsureCoreWebView2Async(env);
            webView.CoreWebView2.WebMessageReceived += OnWebMessage;
            // the browser's own message boxes pause the whole page while open, and in widget
            // mode nobody can click them: OnScriptDialog answers them instead
            webView.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = false;
            webView.CoreWebView2.ScriptDialogOpening += OnScriptDialog;
            await webView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(ThemeProbeScript);
            webView.CoreWebView2.DOMContentLoaded += (_, _) => ApplyEdgeShadows();
            // again once the page has finished: Google's header (moved aside for the corner
            // buttons) may not exist yet at DOMContentLoaded
            webView.CoreWebView2.NavigationCompleted += (_, _) => ApplyEdgeShadows();
            webView.CoreWebView2.ProcessFailed += OnProcessFailed;
            ShowCalendar();
            // Settings can be open already (a notification clicked while Dayvu was closed
            // starts it and opens Settings at once): it could not see the sign-in until now
            if (settingsForm is { Visible: true })
                settingsForm.RefreshAccountButton();

            // WebView2's child windows didn't exist during the startup toggle; cover them now
            if (isClickThrough)
                NativeMethods.EnableClickThrough(Handle, clickThroughApplied);
        }
        catch (Exception ex)
        {
            Telemetry.ReportError(ex.GetType().Name, "MainForm.InitializeWebView", wait: true);
            MessageBox.Show("Failed to start the embedded browser (WebView2 runtime missing?):\n\n" + ex.Message,
                "Dayvu", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Application.Exit();
        }
    }

    // ---------------- the embedded browser stopped ----------------

    /// <summary>
    /// WebView2 runs the calendar in separate browser processes, and they can end under us (a
    /// crash, something killing them, a runtime update). A dead page is reloaded; when the whole
    /// browser is gone this WebView2 can't be revived, so Dayvu starts afresh by itself: it
    /// comes back in the same mode and place. Reported with the reason and exit code, so the
    /// statistics can tell a crash from the process being ended.
    /// </summary>
    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (shuttingDown)
            return;  // on sign-out and exit the browser simply leaves first: nothing failed
        bool browserGone = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
        Telemetry.ReportError("WebView2.ProcessFailed", $"{e.ProcessFailedKind} {e.Reason} {e.ExitCode}", wait: browserGone);

        if (browserGone)
        {
            // not twice in a row: a copy that is itself a recovery and loses its browser within
            // two minutes stays as it is rather than restarting forever
            if (Program.StartedAsRecovery && (DateTime.UtcNow - startedAt).TotalMinutes < 2)
                return;
            Program.RestartAfterExit = true;
            Application.Exit();
        }
        else if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited
                 or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
        {
            // "unresponsive" repeats while the page hangs: one reload a minute is enough
            if ((DateTime.UtcNow - lastPageReload).TotalSeconds < 60)
                return;
            lastPageReload = DateTime.UtcNow;
            try { webView.CoreWebView2.Reload(); }
            catch { /* the browser went too: its own failure event follows */ }
        }
    }

    private void OnSessionEnding(object? sender, Microsoft.Win32.SessionEndingEventArgs e) => shuttingDown = true;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        shuttingDown = true;
        updateCancel.Cancel();
        Toasts.Shutdown();
        base.OnFormClosing(e);
    }

    // ---------------- message boxes from the calendar page ----------------

    /// <summary>
    /// Google Calendar's "Alerts" notification setting shows reminders with the browser's
    /// alert box. While such a box is open the page's script is paused: the red "now" line and
    /// event updates freeze until someone presses OK, and in widget mode the box can't be
    /// clicked at all. So an alert becomes a tray notification and the page carries on.
    /// Questions (OK / Cancel) are asked in a normal dialog in interactive mode; in widget mode
    /// they count as Cancel, the safe answer when nobody can reply.
    /// </summary>
    private void OnScriptDialog(object? sender, CoreWebView2ScriptDialogOpeningEventArgs e)
    {
        switch (e.Kind)
        {
            case CoreWebView2ScriptDialogKind.Alert:
                string text = (e.Message ?? "").Trim();
                if (text.Length > 0)
                {
                    // a reminder the user set: it stays on screen until dismissed, like the box it replaces
                    Notify("alert" + alertCount++ % 20, "Google Calendar", text.Length <= 250 ? text : text[..249] + "…",
                        sticky: true, buttons: [ToastButton.Dismiss("Dismiss")]);
                }
                break;  // returning without a deferral dismisses it: the page never waits

            case CoreWebView2ScriptDialogKind.Beforeunload:
                e.Accept();  // "leave this page?": never trap the widget on a page
                break;

            case CoreWebView2ScriptDialogKind.Confirm when !isClickThrough:
                // ask after this handler returns (a modal dialog inside a WebView2 event handler re-enters it)
                string question = e.Message ?? "";
                var deferral = e.GetDeferral();
                BeginInvoke(() =>
                {
                    try
                    {
                        if (MessageBox.Show(this, question, "Google Calendar", MessageBoxButtons.OKCancel,
                                MessageBoxIcon.Question) == DialogResult.OK)
                            e.Accept();
                    }
                    finally
                    {
                        deferral.Complete();
                    }
                });
                break;

            // Confirm in widget mode, and Prompt: left unanswered, which the page sees as Cancel
        }
    }

    // ---------------- click-through / interactive ----------------

    public void ToggleClickThrough()
    {
        if (lockedPageShown && !isClickThrough)
            return;  // the "trial ended" page needs clicking: no widget mode while it shows
        SetClickThrough(!isClickThrough);
    }

    private void SetClickThrough(bool enable)
    {
        isClickThrough = enable;
        previewLook = false;  // widget mode shows the real look; interactive starts opaque again
        if (enable)
        {
            SaveBounds();  // no-op while maximized: the last normal bounds stay saved
            ApplyPadding();  // widget mode: no resize frame
            // opacity first: going layered makes Chrome recreate its input windows, which
            // would shed a just-applied WS_EX_TRANSPARENT. SetOpacity then styles the whole
            // tree and keeps re-asserting on every poll tick (~100ms) for the next ~2s to
            // catch any window Chrome recreates asynchronously — only this window's tree
            // goes transparent; the owned TitleBar stays clickable.
            SetOpacity(settings.Transparency / 255.0);
            NativeMethods.SendToBottom(Handle);
            if (settings.BehindDesktopIcons)
                AttachToDesktop();
        }
        else
        {
            DetachFromDesktop();  // interactive mode is always a normal top-level window
            styleBurst = 0;
            NativeMethods.DisableClickThrough(clickThroughApplied);
            NativeMethods.RemoveExStyle(Handle, NativeMethods.WS_EX_NOACTIVATE);
            SetOpacity(1.0);
            ApplyPadding();  // side/bottom frame = resize grips
            hoverPanel.Hide();
            Activate();
        }
        hoverPanel.UpdateState(enable);
        titleBar.UpdateState(enable, Opacity);
        UpdateTitleBarVisibility();
        titleBar.Reposition();
        if (settings.TrayIconShowsDate)
            UpdateTrayIcon();  // the date icon shows which mode is on
        ApplyEdgeShadows();  // widget mode only: they'd hide content while interacting
        settings.Save();
    }

    // widget mode: pin the window directly ABOVE the desktop window and below every app.
    // Any attempt to move it in the Z-order (taskbar click, alt-tab, shell repositioning,
    // our own SendToBottom calls) is rewritten to that spot. Not HWND_BOTTOM: that is
    // below the desktop window too, where Win+D or a mode switch could leave it invisible.
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_WINDOWPOSCHANGING && isClickThrough && !attachedToDesktop && m.LParam != IntPtr.Zero)
        {
            var wp = Marshal.PtrToStructure<NativeMethods.WINDOWPOS>(m.LParam);
            var (insertAfter, alreadyThere) = PinTarget();
            if (alreadyThere)
            {
                wp.flags |= NativeMethods.SWP_NOZORDER;
            }
            else
            {
                wp.hwndInsertAfter = insertAfter;
                wp.flags &= ~NativeMethods.SWP_NOZORDER;
            }
            Marshal.StructureToPtr(wp, m.LParam, false);
        }

        // claim the caption/frame area as client: removes the native title bar visuals
        // while keeping the WS_CAPTION/WS_THICKFRAME behaviors (snap, maximize).
        // When maximized, Windows hangs the invisible frame outside the monitor, so the
        // client must be inset by the frame thickness or content edges get cut off.
        if (m.Msg == NativeMethods.WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
        {
            if (NativeMethods.IsZoomed(Handle) && m.LParam != IntPtr.Zero)
            {
                var rc = Marshal.PtrToStructure<NativeMethods.RECT>(m.LParam);
                var (fx, fy) = NativeMethods.MaximizedFrameThickness(Handle);
                rc.Left += fx;
                rc.Top += fy;
                rc.Right -= fx;
                rc.Bottom -= fy;
                Marshal.StructureToPtr(rc, m.LParam, false);
            }
            m.Result = IntPtr.Zero;
            return;
        }

        // borderless resize: the padding frame around the webview doubles as resize grips
        // "Allow moving and resizing" off: no window-menu move/size/maximize either
        if (m.Msg == NativeMethods.WM_SYSCOMMAND && !settings.AllowMoveResize
            && ((int)m.WParam & NativeMethods.SC_MASK) is NativeMethods.SC_MOVE or NativeMethods.SC_SIZE or NativeMethods.SC_MAXIMIZE)
            return;

        if (m.Msg == NativeMethods.WM_NCHITTEST && !isClickThrough && settings.AllowMoveResize && !NativeMethods.IsZoomed(Handle))
        {
            base.WndProc(ref m);
            if ((int)m.Result == NativeMethods.HTCLIENT)
            {
                int x = unchecked((short)(long)m.LParam);
                int y = unchecked((short)((long)m.LParam >> 16));
                var pt = PointToClient(new Point(x, y));
                int grip = LogicalToDeviceUnits(8);
                bool left = pt.X < grip, right = pt.X >= ClientSize.Width - grip;
                bool top = pt.Y < grip, bottom = pt.Y >= ClientSize.Height - grip;
                int hit =
                    top && left ? NativeMethods.HTTOPLEFT :
                    top && right ? NativeMethods.HTTOPRIGHT :
                    bottom && left ? NativeMethods.HTBOTTOMLEFT :
                    bottom && right ? NativeMethods.HTBOTTOMRIGHT :
                    left ? NativeMethods.HTLEFT :
                    right ? NativeMethods.HTRIGHT :
                    top ? NativeMethods.HTTOP :
                    bottom ? NativeMethods.HTBOTTOM :
                    NativeMethods.HTCLIENT;
                m.Result = new IntPtr(hit);
            }
            return;
        }

        // a display-config change (resolution, monitor add/remove/power) recreates the
        // shell's WorkerW; re-attach promptly rather than waiting for the 1s watchdog
        if (m.Msg == NativeMethods.WM_DISPLAYCHANGE && settings.BehindDesktopIcons && isClickThrough)
            BeginInvoke(EnsureDesktopAttachment);

        // monitors added/removed/rearranged: once things settle, bring the widget back if it
        // ended up off every screen. Only here and at startup, never on a timer.
        if (m.Msg == 0x0231)       // WM_ENTERSIZEMOVE
            inSizeMove = true;
        else if (m.Msg == 0x0232)  // WM_EXITSIZEMOVE
            inSizeMove = false;

        if (m.Msg == NativeMethods.WM_DISPLAYCHANGE)
        {
            displaySettle.Stop();
            displaySettle.Start();
        }

        base.WndProc(ref m);
    }

    // WinForms recreates the handle for some property changes; re-apply manual styles if so
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.ApplyRoundedCorners(Handle);  // borderless windows get square corners by default
        if (isClickThrough)
        {
            NativeMethods.AddExStyle(Handle, NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE);
            NativeMethods.SendToBottom(Handle);
        }
    }

    public void SetTransparencyPercent(int percent)
    {
        settings.TransparencyPercent = percent;
        if (!isClickThrough)
            previewLook = true;  // interactive mode: show the result while Settings is open
        ApplyLook();
        settings.Save();
    }

    /// <summary>
    /// Window alpha. Switching between opaque and translucent makes WinForms rewrite the
    /// ex-style from CreateParams — wiping our manual WS_EX_NOACTIVATE/TRANSPARENT — and
    /// makes Chrome recreate its input windows, so widget mode re-asserts both right after.
    /// </summary>
    private void SetOpacity(double value)
    {
        try
        {
            Opacity = value;
        }
        catch (Win32Exception)
        {
            // SetLayeredWindowAttributes refused — e.g. layering a child of the desktop's
            // WorkerW without Windows 8+ semantics (see app.manifest). Transparency is
            // cosmetic; it must never take the widget down.
        }
        if (isClickThrough)
        {
            NativeMethods.AddExStyle(Handle, NativeMethods.WS_EX_NOACTIVATE);
            NativeMethods.EnableClickThrough(Handle, clickThroughApplied);
            styleBurst = 20;
        }
    }

    /// <summary>
    /// The widget look — transparency and edge shadows. On in widget mode; in interactive
    /// mode only while Settings previews a change (until it closes: <see cref="EndPreview"/>).
    /// </summary>
    private void ApplyLook()
    {
        SetOpacity(isClickThrough || previewLook ? settings.Transparency / 255.0 : 1.0);
        titleBar.UpdateState(isClickThrough, Opacity);
        ApplyEdgeShadows();
    }

    /// <summary>Settings closed: interactive mode drops the previewed widget look again.</summary>
    public void EndPreview()
    {
        if (!previewLook || IsDisposed)
            return;
        previewLook = false;
        ApplyLook();
    }

    // ---------------- theme (chrome follows the calendar's light/dark look) ----------------

    /// <summary>
    /// Injected into every page: reports the first opaque background behind the page's
    /// top-left corner — the color right under the title bar — whenever it changes, so the
    /// bar, the strip beside it and the frame match Google Calendar's light or dark theme
    /// (also on the sign-in pages). Polled because a theme switch can restyle the page
    /// without a navigation; one getComputedStyle walk per second is negligible.
    /// </summary>
    internal const string ThemeProbeScript = """
        (() => {
          if (window !== window.top || !window.chrome?.webview) return;
          const opaque = c => {
            const m = /^rgba?\((\d+),\s*(\d+),\s*(\d+)(?:,\s*([\d.]+))?\)$/.exec(c);
            return m && (m[4] === undefined || +m[4] >= 0.9) ? [+m[1], +m[2], +m[3]] : null;
          };
          let last = '';
          const probe = () => {
            let rgb = null;
            // pointer-events:none overlays (our edge shadows) are skipped by elementFromPoint
            for (let el = document.elementFromPoint(1, 1); el && !rgb; el = el.parentElement)
              rgb = opaque(getComputedStyle(el).backgroundColor);
            for (const el of [document.body, document.documentElement])
              if (!rgb && el) rgb = opaque(getComputedStyle(el).backgroundColor);
            if (!rgb || rgb.join() === last) return;
            last = rgb.join();
            window.chrome.webview.postMessage({ theme: rgb });
          };
          addEventListener('DOMContentLoaded', probe);
          addEventListener('load', probe);
          setInterval(probe, 1000);
        })();
        """;

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        // {"theme":[r,g,b]} from ThemeProbeScript
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            // {"license":"buy"|"key"} from the "trial ended" page's two buttons (LockedPage)
            if (lockedPageShown && doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("license", out var want) && want.ValueKind == JsonValueKind.String)
            {
                if (want.GetString() == "buy")
                    OpenBuyPage();
                else if (want.GetString() == "key")
                    BeginInvoke(EnterLicenseKey);  // a dialog: not from inside the message handler
                return;
            }
            if (doc.RootElement.TryGetProperty("theme", out var rgb) && rgb.GetArrayLength() == 3)
                SetTheme(Theme.FromBackground(Color.FromArgb(Channel(rgb[0]), Channel(rgb[1]), Channel(rgb[2]))));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            // not a theme message
        }

        static int Channel(JsonElement v) => Math.Clamp(v.GetInt32(), 0, 255);
    }

    private void SetTheme(Theme t)
    {
        if (t == theme)
            return;
        theme = t;
        ApplyThemeColors();
        settings.ThemeColor = t.ToHex();
        settings.Save();
    }

    private void ApplyThemeColors()
    {
        BackColor = theme.Back;                     // the strip beside the bar's buttons + the resize frame
        webView.DefaultBackgroundColor = theme.Back;  // shown while a page loads: no off-theme flash
        titleBar.ApplyTheme(theme);
        hoverPanel.ApplyTheme(theme);
        ApplyEdgeShadows();  // the corner blend is drawn in the theme color
    }

    // ---------------- edge shadows (icon backdrop) ----------------

    // cosine ease from opaque black to clear: no visible edge where the fade starts or ends.
    // Invariant formatting — a decimal comma would silently break the CSS.
    private static readonly string ShadowStops = string.Join(", ", Enumerable.Range(0, 11).Select(i =>
        FormattableString.Invariant($"rgba(0,0,0,{(1 + Math.Cos(Math.PI * i / 10)) / 2:0.###}) {i * 10}%")));

    /// <summary>
    /// Widget mode: dark gradients over the calendar's left/right edges so desktop icons on
    /// top of it read against a smooth backdrop instead of calendar text. Drawn INSIDE the
    /// page as fixed, pointer-events:none overlays — a WinForms control can't be translucent
    /// over WebView2's own HWND. Re-run on every DOMContentLoaded, since a navigation
    /// (sign-in, reload) starts a fresh document without them.
    /// </summary>
    private void ApplyEdgeShadows()
    {
        if (webView.CoreWebView2 is null)
            return;
        bool widgetLook = isClickThrough || previewLook;
        int left = widgetLook ? Math.Clamp(settings.EdgeShadowLeftPercent, 0, 100) : 0;
        int right = widgetLook ? Math.Clamp(settings.EdgeShadowRightPercent, 0, 100) : 0;
        // widget mode with the bar shown: the bar is just its buttons over the page's top right
        // corner. A patch of the theme color under them with a soft glow of the same color
        // around it lets the buttons fade into the calendar instead of ending in a hard box.
        bool corner = isClickThrough && settings.ShowTitleBar;
        int cornerW = corner ? titleBar.WidgetButtonsWidth : 0, cornerH = corner ? titleBar.BarHeight : 0;
        string cornerColor = $"rgb({theme.Back.R},{theme.Back.G},{theme.Back.B})";
        // style via CSSOM properties (not a <style> tag or style attribute): Google's CSP allows it
        _ = webView.CoreWebView2.ExecuteScriptAsync($$"""
            (() => {
              const shade = (id, side, width) => {
                let el = document.getElementById(id);
                if (!width) { el?.remove(); return; }
                if (!el) {
                  el = document.createElement('div');
                  el.id = id;
                  document.documentElement.appendChild(el);
                }
                Object.assign(el.style, {
                  position: 'fixed', top: '0', bottom: '0', [side]: '0', width: width + 'vw',
                  pointerEvents: 'none', zIndex: '2147483647',
                  background: `linear-gradient(to ${side === 'left' ? 'right' : 'left'}, {{ShadowStops}})`,
                });
              };
              shade('cw-shadow-left', 'left', {{left}});
              shade('cw-shadow-right', 'right', {{right}});

              // sizes arrive in screen pixels; the page counts in CSS pixels (scale and zoom)
              const w = {{cornerW}} / devicePixelRatio, h = {{cornerH}} / devicePixelRatio;
              // Google's header keeps the account picture and the apps button in that corner:
              // move them left of our buttons. If Google renames the header nothing happens
              // and the buttons simply cover them, as the patch below is opaque.
              const bar = document.querySelector('#gb') || document.querySelector('header[role="banner"]');
              if (bar) {
                bar.style.boxSizing = w ? 'border-box' : '';
                bar.style.paddingRight = w ? w + 'px' : '';
              }
              let c = document.getElementById('cw-corner');
              if (!w) { c?.remove(); return; }
              if (!c) {
                c = document.createElement('div');
                c.id = 'cw-corner';
                document.documentElement.appendChild(c);
              }
              Object.assign(c.style, {
                position: 'fixed', top: '0', right: '0', width: w + 'px', height: h + 'px',
                pointerEvents: 'none', zIndex: '2147483647', background: '{{cornerColor}}',
                boxShadow: `0 0 ${h * 0.7}px ${h * 0.35}px {{cornerColor}}`,
              });
            })();
            """);
    }

    public void SetEdgeShadows(int leftPercent, int rightPercent)
    {
        settings.EdgeShadowLeftPercent = leftPercent;
        settings.EdgeShadowRightPercent = rightPercent;
        if (!isClickThrough)
            previewLook = true;  // interactive mode: show the result while Settings is open
        ApplyLook();
        settings.Save();
    }

    // ---------------- live-wallpaper mode (behind desktop icons) ----------------

    /// <summary>Reparent into the shell's WorkerW layer so the widget renders UNDER the desktop icons.</summary>
    private void AttachToDesktop()
    {
        if (attachedToDesktop)
            return;
        IntPtr workerW = NativeMethods.FindDesktopWorkerW();
        if (workerW == IntPtr.Zero)
            return;  // shell didn't cooperate; stay a normal bottom-pinned window

        NativeMethods.SetRedraw(Handle, false);  // freeze painting so the DPI rescale doesn't flash

        // a child window must not be "maximized": drop to Normal sized to the work area
        // (no invisible-frame overhang, no WM_NCCALCSIZE maximize inset) and re-maximize
        // on detach. RestoreBounds keeps the pre-maximize rect for later.
        maximizedBeforeAttach = WindowState == FormWindowState.Maximized;
        if (maximizedBeforeAttach)
        {
            normalBoundsBeforeAttach = RestoreBounds;
            var wa = Screen.FromControl(this).WorkingArea;
            WindowState = FormWindowState.Normal;
            Bounds = wa;
        }
        boundsBeforeAttach = Bounds;

        uint dpiBefore = NativeMethods.GetDpiForWindow(Handle);
        var pt = boundsBeforeAttach.Location;
        NativeMethods.SetParent(Handle, workerW);
        NativeMethods.ScreenToClient(workerW, ref pt);  // child coordinates are WorkerW-relative
        NativeMethods.SetWindowPos(Handle, IntPtr.Zero, pt.X, pt.Y,
            boundsBeforeAttach.Width, boundsBeforeAttach.Height, NativeMethods.SWP_NOZORDER_NOACTIVATE);
        attachedToDesktop = true;
        attachedWorkerW = workerW;

        // reparenting swaps the DPI context to the primary monitor's: WebView2 re-zooms
        // and WinForms may rescale layout. After the DPI messages drain, compensate the
        // browser zoom and re-assert physical geometry so nothing shifts or resizes, then
        // resume painting in one clean repaint (no visible zoom-in/zoom-out).
        BeginInvoke(() =>
        {
            if (!attachedToDesktop)
            {
                NativeMethods.SetRedraw(Handle, true);
                return;
            }
            uint dpiAfter = Math.Max(1, NativeMethods.GetDpiForWindow(Handle));
            try { webView.ZoomFactor = dpiBefore / (double)dpiAfter; } catch { }
            var p2 = boundsBeforeAttach.Location;
            NativeMethods.ScreenToClient(workerW, ref p2);
            NativeMethods.SetWindowPos(Handle, IntPtr.Zero, p2.X, p2.Y,
                boundsBeforeAttach.Width, boundsBeforeAttach.Height, NativeMethods.SWP_NOZORDER_NOACTIVATE);
            ApplyPadding();
            titleBar.Reposition();
            ReapplyOpacity();
            NativeMethods.SetRedraw(Handle, true);
            NativeMethods.RepaintAll(Handle);
        });
    }

    // the reparent left the transparency set but not applied (NativeMethods.ReapplyAlpha):
    // a new install, which starts behind the icons, showed a solid calendar until the
    // slider in Settings was moved
    private void ReapplyOpacity()
    {
        if (Opacity < 1.0)
            NativeMethods.ReapplyAlpha(Handle, (byte)Math.Round(Opacity * 255));
    }

    private void DetachFromDesktop()
    {
        if (!attachedToDesktop)
            return;
        NativeMethods.SetRedraw(Handle, false);
        NativeMethods.SetParent(Handle, IntPtr.Zero);
        attachedToDesktop = false;
        attachedWorkerW = IntPtr.Zero;
        try { webView.ZoomFactor = 1.0; } catch { }
        Bounds = boundsBeforeAttach;
        if (maximizedBeforeAttach)
        {
            Bounds = normalBoundsBeforeAttach;  // seed RestoreBounds with the original rect
            WindowState = FormWindowState.Maximized;
            maximizedBeforeAttach = false;
        }
        // same DPI-context swap in reverse; re-assert geometry after messages drain
        BeginInvoke(() =>
        {
            if (attachedToDesktop)
            {
                NativeMethods.SetRedraw(Handle, true);
                return;
            }
            if (WindowState == FormWindowState.Normal)
                Bounds = boundsBeforeAttach;
            ApplyPadding();
            titleBar.Reposition();
            NativeMethods.SetRedraw(Handle, true);
            NativeMethods.RepaintAll(Handle);
        });
    }

    /// <summary>
    /// Watchdog: the shell recreates its WorkerW on display changes / monitor power events
    /// (common with multiple monitors), which orphans our reparented window — it survives
    /// but floats at stale WorkerW-relative coordinates, so it appears to vanish. Detect the
    /// orphaning and re-attach to the fresh WorkerW. Runs from the 100 ms poll, throttled.
    ///
    /// The orphaning signal is the DESTRUCTION of the WorkerW we attached to
    /// (`IsWindow(attachedWorkerW)`), NOT `GetParent(Handle)`: a WinForms window keeps its
    /// top-level style after SetParent, so GetParent returns 0 even while correctly parented
    /// — checking it would re-attach every tick and flicker the WebView white.
    /// </summary>
    private void EnsureDesktopAttachment()
    {
        if (!settings.BehindDesktopIcons || !isClickThrough)
            return;
        // alive AND visible: explorer sometimes hides a WorkerW instead of destroying it, which
        // made the widget fade away for good (the old check only asked whether it existed)
        if (attachedToDesktop && NativeMethods.IsWindow(attachedWorkerW) && NativeMethods.IsWindowVisible(attachedWorkerW))
            return;

        if (!attachedToDesktop && DateTime.Now < nextAttachTry)
            return;  // no usable WorkerW last time: don't stall the UI thread re-polling every second

        if (attachedToDesktop)
        {
            bool hidden = NativeMethods.IsWindow(attachedWorkerW);
            Telemetry.ReportError("Recovered", hidden ? "WorkerW hidden" : "WorkerW destroyed");
            // our WorkerW was destroyed or hidden: return to a valid top-level state at known-good bounds
            NativeMethods.SetParent(Handle, IntPtr.Zero);
            attachedToDesktop = false;
            attachedWorkerW = IntPtr.Zero;
            Bounds = boundsBeforeAttach;
        }
        AttachToDesktop();
        if (!attachedToDesktop)
        {
            // explorer has no visible WorkerW right now: stay a normal, visible window pinned to
            // the bottom, and try again in a while
            nextAttachTry = DateTime.Now.AddSeconds(10);
            NativeMethods.SendToBottom(Handle);
        }
    }

    public void SetBehindDesktopIcons(bool behind)
    {
        if (settings.BehindDesktopIcons == behind)
            return;
        settings.BehindDesktopIcons = behind;
        if (isClickThrough)
        {
            if (behind)
            {
                AttachToDesktop();
            }
            else
            {
                DetachFromDesktop();
                NativeMethods.SendToBottom(Handle);
            }
        }
        OptionChanged();
    }

    public void SetCornerPanelEnabled(bool enabled)
    {
        settings.CornerPanelEnabled = enabled;
        PreviewHoverPanel();  // shows it briefly when enabled, hides it when disabled
        settings.Save();
    }

    // ---------------- hover panel ----------------

    /// <summary>Where the panel goes on the widget's monitor, sized for that monitor's DPI.</summary>
    private (Rectangle Bounds, int Dpi) GetPanelPlacement()
    {
        var wa = Screen.FromControl(this).WorkingArea;
        int dpi = NativeMethods.MonitorDpi(Handle);
        var size = HoverPanel.SizeFor(dpi);
        int x = settings.PanelCorner is "BottomLeft" or "TopLeft"
            ? wa.Left + UiScale.Px(40, dpi)
            : wa.Right - size.Width - UiScale.Px(40, dpi);
        int y = settings.PanelCorner is "TopLeft" or "TopRight"
            ? wa.Top + UiScale.Px(30, dpi)
            : wa.Bottom - size.Height - UiScale.Px(30, dpi);
        return (new Rectangle(new Point(x, y), size), dpi);
    }

    public void SetPanelCorner(string corner)
    {
        settings.PanelCorner = corner;
        settings.Save();
        PreviewHoverPanel();
    }

    /// <summary>Flash the panel at its corner for 2 s so a settings change is visible in either mode.</summary>
    private void PreviewHoverPanel()
    {
        if (!settings.CornerPanelEnabled)
        {
            hoverPanel.Hide();
            return;
        }
        var (bounds, dpi) = GetPanelPlacement();
        hoverPanel.ShowAt(bounds, dpi);
        hoverHideDeadline = DateTime.Now.AddSeconds(2);  // CheckMouseHover hides it unless hovered
    }

    private void CheckMouseHover()
    {
        // interactive mode: controls are integrated in the title bar; the corner panel only
        // shows as a settings preview, which just has to time out
        if (!isClickThrough)
        {
            if (hoverPanel.Visible && (hoverHideDeadline is null || DateTime.Now >= hoverHideDeadline))
            {
                hoverPanel.Hide();
                hoverHideDeadline = null;
            }
            return;
        }

        // ~3x a second: Win+D raises the desktop window over us without any event we'd see
        // (no foreground change when the desktop already had focus). Put us back on top of
        // it, unless the user wants Show Desktop to hide the widget like any other window.
        if (!attachedToDesktop && ++desktopCheckTick >= 3)
        {
            desktopCheckTick = 0;
            if (!IsAboveDesktop()
                && (settings.StayOnShowDesktop || !NativeMethods.IsDesktopWindow(NativeMethods.GetForegroundWindow())))
            {
                NativeMethods.SendToBottom(Handle);  // rewritten by WndProc to just above the desktop
            }
            KeepTitleBarOnTop();
        }

        // ~every 1s, make sure we're still behind the icons (the shell can orphan us)
        if (settings.BehindDesktopIcons && ++attachCheckTick >= 10)
        {
            attachCheckTick = 0;
            EnsureDesktopAttachment();
        }

        // right after enabling: re-assert on every tick until the burst runs out, so
        // windows Chrome recreates for layered rendering go transparent within ~100ms
        if (styleBurst > 0)
        {
            styleBurst--;
            NativeMethods.EnableClickThrough(Handle, clickThroughApplied);
        }
        // every ~2s after that: Chrome can still recreate input windows (renderer restart,
        // navigation) and WinForms style updates can wipe manually-set ex-styles.
        // EnableClickThrough no-ops for windows that already carry the style.
        else if (++guardTick >= 20)
        {
            guardTick = 0;
            NativeMethods.EnableClickThrough(Handle, clickThroughApplied);
        }

        if (!settings.CornerPanelEnabled)
            return;

        var (rect, dpi) = GetPanelPlacement();

        if (rect.Contains(Cursor.Position))
        {
            hoverHideDeadline = null;
            if (!hoverPanel.Visible)
                hoverPanel.ShowAt(rect, dpi);  // no-activate: HoverPanel overrides ShowWithoutActivation
        }
        else if (hoverPanel.Visible)
        {
            hoverHideDeadline ??= DateTime.Now.AddSeconds(2);
            if (DateTime.Now >= hoverHideDeadline)
            {
                hoverPanel.Hide();
                hoverHideDeadline = null;
            }
        }
    }

    // ---------------- Google account ----------------

    /// <summary>How Dayvu is set up right now, for the daily anonymous statistics ping.</summary>
    private async Task<Telemetry.Snapshot> TelemetrySnapshotAsync()
    {
        string mode = !isClickThrough ? "interactive" : settings.BehindDesktopIcons ? "wallpaper" : "widget";
        int scale = (int)Math.Round(NativeMethods.MonitorDpi(Handle) * 100 / 96.0);
        return new Telemetry.Snapshot(mode, settings.TransparencyPercent, settings.ShowTitleBar, Screen.AllScreens.Length,
            scale, SettingsForm.IsStartupEnabled(), await IsSignedInAsync(), theme.IsDark, News.Enabled(settings));
    }

    /// <summary>Signed-in check: Google's session cookies exist in the widget's profile.</summary>
    public async Task<bool> IsSignedInAsync()
    {
        if (webView.CoreWebView2 is null)
            return false;
        var cookies = await webView.CoreWebView2.CookieManager.GetCookiesAsync("https://calendar.google.com");
        return cookies.Any(c => c.Name is "SID" or "__Secure-1PSID" or "__Secure-3PSID");
    }

    /// <summary>Clear the embedded browser profile (cookies, storage) and return to the sign-in page.</summary>
    public async Task SignOutAsync()
    {
        if (webView.CoreWebView2 is null)
            return;
        await webView.CoreWebView2.Profile.ClearBrowsingDataAsync();
        EnsureInteractive();  // show the signed-out page so the user can sign back in
        ShowCalendar();
    }

    /// <summary>
    /// Sign out via Google's logout endpoint, keeping the account on Google's chooser
    /// so signing back in doesn't require retyping the address (often just the password).
    /// </summary>
    public async Task SignOutKeepAccountAsync()
    {
        if (webView.CoreWebView2 is null)
            return;
        EnsureInteractive();
        webView.CoreWebView2.Navigate("https://accounts.google.com/Logout");
        await Task.Delay(2500);  // let the logout round-trip settle before heading back
        ShowCalendar();
    }

    /// <summary>Bring the widget to interactive mode on the calendar page, which redirects to Google sign-in.</summary>
    public void BeginSignIn()
    {
        EnsureInteractive();
        ShowCalendar();
    }

    private void EnsureInteractive()
    {
        if (isClickThrough)
            SetClickThrough(false);
        Activate();
    }

    // ---------------- tray + settings ----------------

    private void SetupTray()
    {
        // every option here also lives in Settings; this menu is the quick way to reach them
        var menu = new ContextMenuStrip();
        var widget = new ToolStripMenuItem("Widget mode (click-through)", null, (_, _) => ToggleClickThrough());
        var behind = new ToolStripMenuItem("Sit behind desktop icons", null, (_, _) => SetBehindDesktopIcons(!settings.BehindDesktopIcons));
        var bar = new ToolStripMenuItem("Show title bar in widget mode", null, (_, _) => SetShowTitleBar(!settings.ShowTitleBar));
        var move = new ToolStripMenuItem("Allow moving and resizing", null, (_, _) => SetAllowMoveResize(!settings.AllowMoveResize));
        var desk = new ToolStripMenuItem("Stay visible on Show Desktop", null, (_, _) => SetStayOnShowDesktop(!settings.StayOnShowDesktop));
        var date = new ToolStripMenuItem("Show today's date in tray icon", null, (_, _) => SetTrayIconShowsDate(!settings.TrayIconShowsDate));
        // the news message on offer, if any (News.cs): shown at the top until it is opened
        var news = new ToolStripMenuItem("", null, (_, _) => OpenNews()) { Visible = false };
        var newsLine = new ToolStripSeparator { Visible = false };
        // a newer version, if the daily check found one: stays here until it is installed
        var update = new ToolStripMenuItem("", null, (_, _) => StartUpdate()) { Visible = false };
        var updateLine = new ToolStripSeparator { Visible = false };
        // the free trial's days left (opens the buy page); hidden once licensed or when no licence is needed
        var trial = new ToolStripMenuItem("", null, (_, _) => OpenBuyPage()) { Visible = false };
        var trialLine = new ToolStripSeparator { Visible = false };
        menu.Items.AddRange([trial, trialLine, update, updateLine, news, newsLine, widget, new ToolStripSeparator(), behind, bar, move, desk, date, new ToolStripSeparator()]);
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add("Exit", null, (_, _) => Application.Exit());
        menu.Opening += (_, _) =>
        {
            trial.Visible = trialLine.Visible = License.Kind is LicenseKind.Trial or LicenseKind.Locked;
            trial.Text = License.Locked ? "Free trial ended: get a licence" : $"Free trial: {Days(License.TrialDaysLeft)} left";
            widget.Enabled = !lockedPageShown;
            update.Visible = updateLine.Visible = availableUpdate is not null;
            update.Text = availableUpdate is null ? "" : updateStatus ?? $"Update to Dayvu {availableUpdate.Version}";
            update.Enabled = !updating;
            var item = CurrentNews;
            news.Visible = newsLine.Visible = item is not null;
            news.Text = item is null ? "" : "News: " + item.Title.Replace("&", "&&");
            widget.Checked = isClickThrough;
            behind.Checked = settings.BehindDesktopIcons;
            bar.Checked = settings.ShowTitleBar;
            move.Checked = settings.AllowMoveResize;
            desk.Checked = settings.StayOnShowDesktop;
            date.Checked = settings.TrayIconShowsDate;
        };

        tray.Icon = Icon ?? SystemIcons.Application;
        tray.Text = "Dayvu";
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        tray.DoubleClick += (_, _) => ShowSettings();
        tray.BalloonTipClicked += (_, _) => balloonClick?.Invoke();
    }

    // ---------------- options shared by Settings and the tray menu ----------------

    private bool TitleBarShown => !isClickThrough || settings.ShowTitleBar;

    private void UpdateTitleBarVisibility()
    {
        if (!titleBar.IsHandleCreated)
            return;  // OnLoad shows it; SetClickThrough calls again right after
        if (TitleBarShown)
        {
            if (!titleBar.Visible)
                titleBar.Visible = true;  // ShowWithoutActivation: never takes focus
        }
        else if (titleBar.Visible)
        {
            titleBar.Visible = false;
        }
        ApplyPadding();
    }

    private void OptionChanged()
    {
        settings.Save();
        OptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetShowTitleBar(bool show)
    {
        if (settings.ShowTitleBar == show)
            return;
        settings.ShowTitleBar = show;
        UpdateTitleBarVisibility();
        ApplyEdgeShadows();  // the corner blend comes and goes with the buttons
        titleBar.Reposition();
        OptionChanged();
    }

    public void SetAllowMoveResize(bool allow)
    {
        if (settings.AllowMoveResize == allow)
            return;
        settings.AllowMoveResize = allow;
        titleBar.AllowMove = allow;
        OptionChanged();
    }

    public void SetStayOnShowDesktop(bool stay)
    {
        if (settings.StayOnShowDesktop == stay)
            return;
        settings.StayOnShowDesktop = stay;
        OptionChanged();
    }

    public void SetTrayIconShowsDate(bool showDate)
    {
        if (settings.TrayIconShowsDate == showDate)
            return;
        settings.TrayIconShowsDate = showDate;
        UpdateTrayIcon();
        OptionChanged();
    }

    /// <summary>App icon, or today's date when that option is on (checked every minute for midnight).</summary>
    private void UpdateTrayIcon()
    {
        if (!settings.TrayIconShowsDate)
        {
            dateTimer.Stop();
            tray.Icon = Icon ?? SystemIcons.Application;
            TrayDateIcon.Free(dateIcon);
            dateIcon = null;
            dateIconKey = "";
            return;
        }
        dateTimer.Start();
        int today = DateTime.Now.Day;
        bool darkTaskbar = TrayDateIcon.TaskbarIsDark();
        string key = $"{today}|{darkTaskbar}|{isClickThrough}";
        if (dateIcon is not null && dateIconKey == key)
            return;
        var old = dateIcon;
        dateIcon = TrayDateIcon.Create(today, darkTaskbar, widgetMode: isClickThrough);
        dateIconKey = key;
        tray.Icon = dateIcon;
        TrayDateIcon.Free(old);
    }

    private void OnUserPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (settings.TrayIconShowsDate)
            BeginInvoke(UpdateTrayIcon);  // raised on a system thread
    }

    // ---------------- window position safety ----------------

    /// <summary>
    /// If the window ended up where no monitor shows its top strip (a monitor was removed or
    /// rearranged since it was saved), put it back at the default spot on the primary monitor.
    /// Runs at startup and after display changes only.
    /// </summary>
    private void EnsureOnScreen()
    {
        if (WindowState != FormWindowState.Normal)
            return;
        if (inSizeMove)
        {
            displaySettle.Start();  // check again once the user lets go
            return;
        }
        var screenRect = attachedToDesktop ? boundsBeforeAttach : Bounds;
        int strip = Math.Max(titleBar.BarHeight, LogicalToDeviceUnits(24));
        var top = new Rectangle(screenRect.X, screenRect.Y, screenRect.Width, strip);
        int minVisible = LogicalToDeviceUnits(80);
        foreach (var screen in Screen.AllScreens)
        {
            var seen = Rectangle.Intersect(top, screen.WorkingArea);
            if (seen.Width >= minVisible && seen.Height >= strip / 2)
                return;
        }

        bool reattach = attachedToDesktop;
        if (reattach)
            DetachFromDesktop();
        Bounds = DefaultBounds();
        SaveBounds();
        settings.Save();
        if (reattach)
            AttachToDesktop();
    }

    // ---------------- staying above the desktop ----------------

    /// <summary>
    /// Where widget mode belongs in the Z-order: directly above the shell's desktop window.
    /// Returns the window to insert after (the one currently right above the desktop), or
    /// alreadyThere when that's us. Without a desktop window, the plain bottom.
    /// </summary>
    private (IntPtr InsertAfter, bool AlreadyThere) PinTarget()
    {
        var desktop = NativeMethods.FindWindow("Progman", null);
        if (desktop == IntPtr.Zero)
            return (NativeMethods.HWND_BOTTOM, false);
        var above = NativeMethods.GetWindow(desktop, NativeMethods.GW_HWNDPREV);
        if (above == Handle)
            return (IntPtr.Zero, true);
        // "insert after X" places us right below X, i.e. directly on top of the desktop
        return (above == IntPtr.Zero ? NativeMethods.HWND_TOP : above, false);
    }

    /// <summary>
    /// Re-placing the window with an explicit insert-after position can leave it ABOVE its own
    /// (owned) title bar, hiding the bar behind the calendar. Put the bar back directly on top.
    /// </summary>
    private void KeepTitleBarOnTop()
    {
        if (!titleBar.Visible || !titleBar.IsHandleCreated)
            return;
        var above = NativeMethods.GetWindow(Handle, NativeMethods.GW_HWNDPREV);
        if (above == titleBar.Handle)
            return;
        // inserting the bar "after" the window currently above us puts it right on top of us
        NativeMethods.SetWindowPos(titleBar.Handle, above == IntPtr.Zero ? NativeMethods.HWND_TOP : above,
            0, 0, 0, 0, NativeMethods.SWP_NOSIZE_NOMOVE_NOACTIVATE);
    }

    /// <summary>True when our window is somewhere above the desktop window in the Z-order.</summary>
    private bool IsAboveDesktop()
    {
        var desktop = NativeMethods.FindWindow("Progman", null);
        if (desktop == IntPtr.Zero)
            return true;  // nothing to be hidden by
        var h = Handle;
        for (int i = 0; i < 1000 && h != IntPtr.Zero; i++)
        {
            h = NativeMethods.GetWindow(h, NativeMethods.GW_HWNDNEXT);
            if (h == desktop)
                return true;
        }
        return false;
    }

    public void ShowSettings()
    {
        settingsForm ??= new SettingsForm(this, settings);
        settingsForm.ShowAndActivate();
    }

    private void SaveBounds()
    {
        // behind the desktop icons a maximized window is a normal one sized to the screen
        // (AttachToDesktop), so there the answer is what it was before attaching
        settings.Maximized = attachedToDesktop ? maximizedBeforeAttach : WindowState == FormWindowState.Maximized;
        if (attachedToDesktop || WindowState != FormWindowState.Normal)
            return;
        settings.WinX = Bounds.X;
        settings.WinY = Bounds.Y;
        settings.WinW = Bounds.Width;
        settings.WinH = Bounds.Height;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        hoverPoll.Stop();
        // while attached, Bounds are WorkerW-relative and the window can't have moved
        // since attach anyway — the entering-widget-mode SaveBounds already captured them
        SaveBounds();  // interactive mode included: its size and maximized state count too
        settings.Save();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        Microsoft.Win32.SystemEvents.SessionEnding -= OnSessionEnding;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        tray.Visible = false;
        tray.Dispose();
        TrayDateIcon.Free(dateIcon);
        base.OnFormClosed(e);
    }
}
