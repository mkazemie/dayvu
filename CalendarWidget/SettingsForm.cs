// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace CalendarWidget;

/// <summary>
/// Settings window, in the style of Windows 11 Settings: two columns of grouped cards, each
/// option a title, a one-line explanation and a switch. Follows the Windows light/dark app
/// theme live. Laid out in code at 96 DPI and scaled to the monitor's DPI
/// (<see cref="LayoutForDpi"/>); rows stack by measured height, so nothing overlaps at any scale.
/// </summary>
public class SettingsForm : Form
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "CalendarWidget";

    // 96-DPI design metrics
    private const int LogicalWidth = 700;  // client width
    private const int Margin_ = 24;        // window edge to cards
    private const int ColumnGap = 16;
    private const int CardPad = 16;        // inside a card, left/right
    private const int RowPad = 12;         // inside a row, top/bottom
    private const int SwitchBoxW = 48, SwitchBoxH = 28;

    private readonly MainForm main;
    private SettingsPalette palette = SettingsPalette.Current();

    // section headings (on the window background)
    private readonly Label hLook = Heading("Look");
    private readonly Label hBehaviour = Heading("Behaviour");
    private readonly Label hTray = Heading("Tray and hover panel");
    private readonly Label hGeneral = Heading("General");

    // Look
    private readonly Label tAlpha = Title("Transparency"), valAlpha = Value(ContentAlignment.TopRight);
    private readonly Label dAlpha = Desc("How much of your wallpaper shows through in widget mode.");
    private readonly FlatSlider sldAlpha = new() { Minimum = 0, Maximum = 95 };
    private readonly Label tShadow = Title("Edge shadows");
    private readonly Label dShadow = Desc("Dark fades along the edges keep desktop icons readable.");
    private readonly EdgeShadowSlider sldShadow = new();
    private readonly Label valShadowLeft = Value(ContentAlignment.TopLeft), valShadowRight = Value(ContentAlignment.TopRight);
    private readonly Label tTitleBar = Title("Title bar in widget mode");
    private readonly Label dTitleBar = Desc("Off shows just the calendar. The tray icon still reaches everything.");
    private readonly ToggleSwitch swTitleBar = new();
    private readonly Label lblTip = Note("For a dark calendar, turn on dark mode in Google Calendar's own settings (gear icon).");

    // Behaviour
    private readonly Label tBehind = Title("Sit behind desktop icons");
    private readonly Label dBehind = Desc("Use the calendar as a live wallpaper under your icons.");
    private readonly ToggleSwitch swBehind = new();
    private readonly Label tShowDesktop = Title("Stay visible on Show Desktop");
    private readonly Label dShowDesktop = Desc("Keeps the calendar on screen when you press Win+D.");
    private readonly ToggleSwitch swShowDesktop = new();
    private readonly Label tMove = Title("Allow moving and resizing");
    private readonly Label dMove = Desc("Turn off to lock the window where it is.");
    private readonly ToggleSwitch swMove = new();

    // Tray and hover panel
    private readonly Label tCorner = Title("Hover panel");
    private readonly Label dCorner = Desc("Point at a screen corner to reach the widget's buttons.");
    private readonly ToggleSwitch swCorner = new();
    private readonly ComboBox cmbCorner = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
    private readonly Label tTrayDate = Title("Date in the tray icon");
    private readonly Label dTrayDate = Desc("Shows today's date instead of the Dayvu icon.");
    private readonly ToggleSwitch swTrayDate = new();
    private readonly Label tNews = Title("News from Dayvu");
    private readonly Label dNews = Desc("A tray notification about new versions, once a month at most.");
    private readonly ToggleSwitch swNews = new();

    // General
    private readonly Label tStartup = Title("Start with Windows");
    private readonly Label dStartup = Desc("Opens Dayvu automatically when you sign in.");
    private readonly ToggleSwitch swStartup = new();
    private readonly Label tAccount = Title("Google account");
    private readonly Label dAccount = Desc("Checking…");
    private readonly Button btnAccount;
    private readonly Label tStats = Title("Anonymous usage statistics");
    private readonly Label dStats = Desc("Helps improve Dayvu. Never your calendar.");
    private readonly ToggleSwitch swStats = new();

    // footer
    private readonly LinkLabel lnkNews = new() { LinkBehavior = LinkBehavior.HoverUnderline, Visible = false };  // the message on offer
    private bool hasNews;
    private readonly LinkLabel lnkLicense = new() { LinkBehavior = LinkBehavior.HoverUnderline, Visible = false };  // free trial / licence line
    private bool hasLicenseLine;
    private readonly LinkLabel lnkAbout = new() { LinkBehavior = LinkBehavior.HoverUnderline };
    private readonly Button btnDonate;
    private readonly Button btnExit;

    // painted in OnPaint: card backgrounds and the dividers between rows
    private readonly List<Rectangle> cards = [];
    private readonly List<(int X1, int X2, int Y)> dividers = [];

    private static readonly string[] CornerIds = ["BottomRight", "BottomLeft", "TopRight", "TopLeft"];
    private static readonly string[] CornerNames = ["Bottom-right corner", "Bottom-left corner", "Top-right corner", "Top-left corner"];

    public SettingsForm(MainForm main, AppSettings settings)
    {
        this.main = main;
        Text = "Dayvu settings";
        AutoScaleMode = AutoScaleMode.None;  // LayoutForDpi scales everything itself
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;  // centered by ShowAndActivate / OnHandleCreated
        DoubleBuffered = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { /* keep default */ }

        // ---- Look ----
        sldAlpha.Value = Math.Clamp(settings.TransparencyPercent, 0, 95);
        valAlpha.Text = sldAlpha.Value + "%";
        sldAlpha.ValueChanged += (_, _) =>
        {
            valAlpha.Text = sldAlpha.Value + "%";
            main.SetTransparencyPercent(sldAlpha.Value);
        };
        sldAlpha.AccessibleName = "Transparency";

        sldShadow.LeftPercent = settings.EdgeShadowLeftPercent;
        sldShadow.RightPercent = settings.EdgeShadowRightPercent;
        sldShadow.AccessibleName = "Edge shadows";
        void ShowShadowValues()
        {
            valShadowLeft.Text = SideValue("Left", sldShadow.LeftPercent);
            valShadowRight.Text = SideValue("Right", sldShadow.RightPercent);
        }
        ShowShadowValues();
        sldShadow.ValuesChanged += (_, _) =>
        {
            ShowShadowValues();
            main.SetEdgeShadows(sldShadow.LeftPercent, sldShadow.RightPercent);
        };

        Bind(swTitleBar, tTitleBar, dTitleBar, settings.ShowTitleBar, main.SetShowTitleBar);

        // ---- Behaviour ----
        Bind(swBehind, tBehind, dBehind, settings.BehindDesktopIcons, main.SetBehindDesktopIcons);
        Bind(swShowDesktop, tShowDesktop, dShowDesktop, settings.StayOnShowDesktop, main.SetStayOnShowDesktop);
        Bind(swMove, tMove, dMove, settings.AllowMoveResize, main.SetAllowMoveResize);

        // ---- Tray and hover panel ----
        cmbCorner.Items.AddRange(CornerNames);
        cmbCorner.SelectedIndex = Math.Max(0, Array.IndexOf(CornerIds, settings.PanelCorner));
        cmbCorner.Visible = settings.CornerPanelEnabled;  // only shown while the panel is on
        cmbCorner.AccessibleName = "Hover panel corner";
        cmbCorner.SelectedIndexChanged += (_, _) => main.SetPanelCorner(CornerIds[cmbCorner.SelectedIndex]);
        Bind(swCorner, tCorner, dCorner, settings.CornerPanelEnabled, on =>
        {
            cmbCorner.Visible = on;
            main.SetCornerPanelEnabled(on);
            if (IsHandleCreated)
                LayoutForDpi(DeviceDpi);  // the row grows or shrinks with the picker
        });
        Bind(swTrayDate, tTrayDate, dTrayDate, settings.TrayIconShowsDate, main.SetTrayIconShowsDate);
        Bind(swNews, tNews, dNews, main.NewsEnabled, main.SetNewsEnabled);
        if (Telemetry.NewsDisabledByPolicy)
        {
            swNews.Enabled = false;  // the organisation decided; the switch only shows it
            dNews.Text = "Turned off by your organization.";
        }

        // ---- General ----
        Bind(swStartup, tStartup, dStartup, IsStartupEnabled(), SetStartup);
        Bind(swStats, tStats, dStats, Telemetry.Enabled, Telemetry.SetEnabled);
        if (Telemetry.DisabledByPolicy)
        {
            swStats.Enabled = false;  // the organisation decided; the switch only shows it
            dStats.Text = "Turned off by your organization.";
        }
        btnAccount = ActionButton("Sign in");  // refreshed from the real cookie state whenever the form is shown
        btnAccount.Click += OnAccountClick;

        // the tray menu changes the same options: keep these switches in step
        main.OptionsChanged += (_, _) =>
        {
            swBehind.Checked = settings.BehindDesktopIcons;
            swTitleBar.Checked = settings.ShowTitleBar;
            swMove.Checked = settings.AllowMoveResize;
            swShowDesktop.Checked = settings.StayOnShowDesktop;
            swTrayDate.Checked = settings.TrayIconShowsDate;
            swNews.Checked = main.NewsEnabled;
        };

        // ---- footer: version, update offer, problem reports, support ----
        lnkAbout.LinkClicked += (_, e) => OpenUrl((string)e.Link!.LinkData!);
        main.AvailableUpdateChanged += (_, _) => RefreshAbout();
        RefreshAbout();
        lnkNews.LinkClicked += (_, e) =>
        {
            if ((string)e.Link!.LinkData! == "open")
                main.OpenNews();
            else
                main.SetNewsEnabled(false);  // "Don't show news": the same switch as above
        };
        main.NewsChanged += (_, _) => RefreshNews();
        RefreshNews();
        lnkLicense.LinkClicked += (_, e) =>
        {
            switch ((string)e.Link!.LinkData!)
            {
                case "buy": main.OpenBuyPage(); break;
                case "key": main.EnterLicenseKey(); break;
                case "remove": main.RemoveLicenseKey(); break;
            }
        };
        main.LicenseChanged += (_, _) => RefreshLicense();
        RefreshLicense();
        // the page, not a payment provider: what is behind it can change without a new release
        btnDonate = ActionButton("♥  Support Dayvu");
        btnDonate.Click += (_, _) => OpenUrl("https://dayvu.app/support/?utm_source=app&utm_campaign=settings-support");
        btnExit = ActionButton("Quit Dayvu");
        btnExit.Click += (_, _) => Application.Exit();

        Controls.AddRange([
            hLook, tAlpha, valAlpha, dAlpha, sldAlpha, tShadow, dShadow, sldShadow, valShadowLeft, valShadowRight,
            tTitleBar, dTitleBar, swTitleBar, lblTip,
            hBehaviour, tBehind, dBehind, swBehind, tShowDesktop, dShowDesktop, swShowDesktop, tMove, dMove, swMove,
            hTray, tCorner, dCorner, swCorner, cmbCorner, tTrayDate, dTrayDate, swTrayDate, tNews, dNews, swNews,
            hGeneral, tStartup, dStartup, swStartup, tStats, dStats, swStats, tAccount, dAccount, btnAccount,
            lnkNews, lnkLicense, lnkAbout, btnDonate, btnExit]);

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        ApplyPalette();
        LayoutForDpi(DeviceDpi);  // provisional (system DPI); redone once the window's monitor is known
    }

    /// <summary>Wire a switch to its option; clicking the row's title or description toggles it too.</summary>
    private static void Bind(ToggleSwitch sw, Label title, Label desc, bool initial, Action<bool> apply)
    {
        sw.Checked = initial;
        sw.AccessibleName = title.Text;
        sw.CheckedChanged += (_, _) => apply(sw.Checked);
        title.Click += (_, _) => sw.Toggle();
        desc.Click += (_, _) => sw.Toggle();
    }

    // ---------------- theme ----------------

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (!IsHandleCreated)
            return;
        BeginInvoke(() =>
        {
            var next = SettingsPalette.Current();
            if (next == palette)
                return;
            palette = next;
            ApplyPalette();
        });
    }

    private void ApplyPalette()
    {
        var p = palette;
        BackColor = p.Back;
        ForeColor = p.Fore;
        foreach (Control c in Controls)
        {
            bool onCard = c is not Label || !(c == hLook || c == hBehaviour || c == hTray || c == hGeneral || c == lblTip);
            if (c == lnkNews || c == lnkLicense || c == lnkAbout || c == btnDonate || c == btnExit)
                onCard = false;
            c.BackColor = onCard ? p.Card : p.Back;
            c.ForeColor = p.Fore;
        }
        foreach (var h in new[] { hLook, hBehaviour, hTray, hGeneral })
            h.ForeColor = p.Fore;
        foreach (var d in new[] { dAlpha, dShadow, dTitleBar, dBehind, dShowDesktop, dMove, dCorner, dTrayDate, dNews, dStartup, dStats, dAccount })
            d.ForeColor = p.Muted;
        lblTip.ForeColor = p.Muted;
        valAlpha.ForeColor = valShadowLeft.ForeColor = valShadowRight.ForeColor = p.Accent;

        foreach (var sw in new[] { swTitleBar, swBehind, swShowDesktop, swMove, swCorner, swTrayDate, swNews, swStartup, swStats })
        {
            sw.OnColor = p.Accent;
            sw.OnKnob = p.OnAccent;
            sw.OffColor = p.Muted;
            sw.Invalidate();
        }
        sldAlpha.TrackColor = sldShadow.TrackColor = p.Track;
        sldAlpha.Accent = sldShadow.Accent = p.Accent;
        sldAlpha.Invalidate();
        sldShadow.Invalidate();

        cmbCorner.BackColor = p.Card;
        cmbCorner.ForeColor = p.Fore;

        foreach (var b in new[] { btnAccount, btnDonate, btnExit })
        {
            b.BackColor = b == btnAccount ? p.Card : p.Back;
            b.ForeColor = p.Fore;
            b.FlatAppearance.BorderColor = p.CardBorder;
            b.FlatAppearance.MouseOverBackColor = p.ButtonHover;
            b.FlatAppearance.MouseDownBackColor = p.ButtonHover;
        }
        btnDonate.ForeColor = p.Heart;

        lnkAbout.ForeColor = p.Muted;
        lnkAbout.LinkColor = lnkAbout.VisitedLinkColor = p.Accent;
        lnkAbout.ActiveLinkColor = p.Fore;
        lnkNews.ForeColor = p.Fore;
        lnkNews.LinkColor = lnkNews.VisitedLinkColor = p.Accent;
        lnkNews.ActiveLinkColor = p.Fore;
        lnkLicense.ForeColor = p.Fore;
        lnkLicense.LinkColor = lnkLicense.VisitedLinkColor = p.Accent;
        lnkLicense.ActiveLinkColor = p.Fore;

        if (IsHandleCreated)
            NativeMethods.ApplyTitleBarTheme(Handle, p.Dark, p.Back);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float radius = UiScale.Px(8, DeviceDpi);
        using (var fill = new SolidBrush(palette.Card))
        using (var border = new Pen(palette.CardBorder, 1f))
        {
            foreach (var r in cards)
            {
                using var path = RoundedRect(r, radius);
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
        }
        g.SmoothingMode = SmoothingMode.None;
        using var line = new Pen(palette.Divider, 1f);
        foreach (var (x1, x2, y) in dividers)
            g.DrawLine(line, x1, y, x2, y);
    }

    private static GraphicsPath RoundedRect(Rectangle r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        var rf = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
        p.AddArc(rf.X, rf.Y, d, d, 180, 90);
        p.AddArc(rf.Right - d, rf.Y, d, d, 270, 90);
        p.AddArc(rf.Right - d, rf.Bottom - d, d, d, 0, 90);
        p.AddArc(rf.X, rf.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ---------------- layout ----------------

    /// <summary>
    /// Lay the window out for <paramref name="dpi"/>. Every size is a 96-DPI value scaled by
    /// dpi/96 and fonts are sized in pixels for the same DPI, so text and boxes always scale
    /// together. Rows advance by measured heights rather than fixed offsets.
    /// </summary>
    private void LayoutForDpi(int dpi)
    {
        int S(int v) => UiScale.Px(v, dpi);

        var heading = UiScale.Font(10.5f, dpi, FontStyle.Bold);
        var body = UiScale.Font(10f, dpi);
        var small = UiScale.Font(9f, dpi);

        SuspendLayout();
        // every control gets its font explicitly: on a DPI change WinForms hands children
        // LOCAL fonts of its own, after which they would no longer follow the form's font
        Font = body;
        foreach (Control c in Controls)
            c.Font = body;
        foreach (var h in new[] { hLook, hBehaviour, hTray, hGeneral })
            h.Font = heading;
        foreach (var d in new[] { dAlpha, dShadow, dTitleBar, dBehind, dShowDesktop, dMove, dCorner, dTrayDate, dNews, dStartup, dStats, dAccount })
            d.Font = small;
        valShadowLeft.Font = valShadowRight.Font = lblTip.Font = lnkAbout.Font = lnkNews.Font = lnkLicense.Font = small;

        cards.Clear();
        dividers.Clear();

        int margin = S(Margin_), pad = S(CardPad), rowPad = S(RowPad);
        int colW = (S(LogicalWidth) - 2 * margin - S(ColumnGap)) / 2;
        int leftX = margin, rightX = margin + colW + S(ColumnGap);

        // place a control at its preferred height for the given width; returns its bottom
        int Place(Control c, int x, int y, int width)
        {
            int h = c.GetPreferredSize(new Size(width, 0)).Height;
            c.SetBounds(x, y, width, h);
            return y + h;
        }

        // a row: title + description on the left, an optional control on the right
        int SwitchRow(int x, int y, Label title, Label desc, Control right, int rightW, int rightH, Control? below = null)
        {
            int textW = colW - 2 * pad - rightW - S(12);
            int top = y + rowPad;
            int bottom = Place(title, x + pad, top, textW);
            bottom = Place(desc, x + pad, bottom + S(2), textW);
            right.SetBounds(x + colW - pad - rightW, (top + bottom) / 2 - rightH / 2, rightW, rightH);
            if (below is not null)
            {
                below.SetBounds(x + pad, bottom + S(8), colW - 2 * pad, below.PreferredSize.Height);
                bottom = below.Bottom;
            }
            return bottom + rowPad;
        }

        // a slider row: title and value on one line, the slider, then the description
        int SliderRow(int x, int y, Label title, Label? value, Control slider, int sliderH, Label desc,
            Label? underLeft = null, Label? underRight = null)
        {
            int innerW = colW - 2 * pad;
            int top = y + rowPad;
            int bottom = Place(title, x + pad, top, innerW / 2);
            if (value is not null)
                Place(value, x + pad + innerW / 2, top, innerW / 2);
            int thumbPad = sliderH / 2;  // the sliders pad their track ends by half their height
            slider.SetBounds(x + pad - thumbPad, bottom + S(4), innerW + 2 * thumbPad, sliderH);
            bottom = slider.Bottom;
            if (underLeft is not null && underRight is not null)
            {
                Place(underRight, x + pad + innerW / 2, bottom, innerW / 2);
                bottom = Place(underLeft, x + pad, bottom, innerW / 2);
            }
            bottom = Place(desc, x + pad, bottom + S(4), innerW);
            return bottom + rowPad;
        }

        // a heading and a card holding rows separated by dividers; returns the y below it
        int Section(int x, int y, Label head, params Func<int, int>[] rows)
        {
            int cardTop = Place(head, x + S(2), y, colW) + S(8);
            int rowY = cardTop;
            for (int i = 0; i < rows.Length; i++)
            {
                if (i > 0)
                    dividers.Add((x + pad, x + colW - pad, rowY));
                rowY = rows[i](rowY);
            }
            cards.Add(new Rectangle(x, cardTop, colW, rowY - cardTop));
            return rowY + S(22);
        }

        int sw = S(SwitchBoxW), sh = S(SwitchBoxH);
        int sliderH = S(FlatSlider.LogicalHeight), shadowH = S(EdgeShadowSlider.LogicalHeight);

        // left column: Look, General; right column: Behaviour, Tray (balances the two heights)
        int bw = S(96), bh = S(32);
        int y = S(18);
        int leftY = Section(leftX, y, hLook,
            ry => SliderRow(leftX, ry, tAlpha, valAlpha, sldAlpha, sliderH, dAlpha),
            ry => SliderRow(leftX, ry, tShadow, null, sldShadow, shadowH, dShadow, valShadowLeft, valShadowRight),
            ry => SwitchRow(leftX, ry, tTitleBar, dTitleBar, swTitleBar, sw, sh));
        leftY = Place(lblTip, leftX + S(2), leftY - S(14), colW) + S(22);
        leftY = Section(leftX, leftY, hGeneral,
            ry => SwitchRow(leftX, ry, tStartup, dStartup, swStartup, sw, sh),
            ry => SwitchRow(leftX, ry, tStats, dStats, swStats, sw, sh),
            ry => SwitchRow(leftX, ry, tAccount, dAccount, btnAccount, bw, bh));

        int rightY = Section(rightX, y, hBehaviour,
            ry => SwitchRow(rightX, ry, tBehind, dBehind, swBehind, sw, sh),
            ry => SwitchRow(rightX, ry, tShowDesktop, dShowDesktop, swShowDesktop, sw, sh),
            ry => SwitchRow(rightX, ry, tMove, dMove, swMove, sw, sh));
        rightY = Section(rightX, rightY, hTray,
            ry => SwitchRow(rightX, ry, tCorner, dCorner, swCorner, sw, sh, swCorner.Checked ? cmbCorner : null),
            ry => SwitchRow(rightX, ry, tTrayDate, dTrayDate, swTrayDate, sw, sh),
            ry => SwitchRow(rightX, ry, tNews, dNews, swNews, sw, sh));

        // the news message on offer, across both columns, only while there is one
        int footY = Math.Max(leftY, rightY) - S(6);
        if (hasNews)
            footY = Place(lnkNews, margin + S(2), footY, S(LogicalWidth) - 2 * margin - S(4)) + S(14);
        // the free trial / licence line, the same way, while licensing applies
        if (hasLicenseLine)
            footY = Place(lnkLicense, margin + S(2), footY, S(LogicalWidth) - 2 * margin - S(4)) + S(14);

        // footer: version / update / report on the left, support and quit on the right
        int exitW = S(112), donateW = S(150);
        btnExit.SetBounds(S(LogicalWidth) - margin - exitW, footY, exitW, bh);
        btnDonate.SetBounds(btnExit.Left - S(10) - donateW, footY, donateW, bh);
        int aboutW = btnDonate.Left - S(12) - margin;
        int aboutH = lnkAbout.GetPreferredSize(new Size(aboutW, 0)).Height;
        lnkAbout.SetBounds(margin, footY + (bh - aboutH) / 2, aboutW, aboutH);

        ClientSize = new Size(S(LogicalWidth), footY + bh + S(20));
        ResumeLayout();
        Invalidate();
    }

    /// <summary>Show — the first time centered on the monitor under the mouse — and bring to front.</summary>
    public void ShowAndActivate()
    {
        if (!IsHandleCreated)
            CenterIn(Screen.FromPoint(Cursor.Position));  // so the window is created at that monitor's DPI
        Show();
        Activate();
    }

    private void CenterIn(Screen screen)
    {
        var wa = screen.WorkingArea;
        Location = new Point(wa.Left + Math.Max(0, (wa.Width - Width) / 2), wa.Top + Math.Max(0, (wa.Height - Height) / 2));
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.ApplyTitleBarTheme(Handle, palette.Dark, palette.Back);
        // the handle carries the real monitor DPI: final layout, re-centered for the new size
        LayoutForDpi(DeviceDpi);
        CenterIn(Screen.FromHandle(Handle));
    }

    // dragged onto a monitor with another scale. Cancelled so WinForms doesn't also rescale
    // controls and fonts; we lay out from scratch and take only the suggested position.
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        e.Cancel = true;
        base.OnDpiChanged(e);
        LayoutForDpi(e.DeviceDpiNew);
        Location = e.SuggestedRectangle.Location;
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
            RefreshAccountButton();
        else
            main.EndPreview();  // interactive mode returns to fully opaque once Settings closes
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        base.Dispose(disposing);
    }

    // ---------------- account ----------------

    private async void RefreshAccountButton()
    {
        bool signedIn;
        try
        {
            signedIn = await main.IsSignedInAsync();
        }
        catch
        {
            signedIn = false;  // webview not ready yet; signing in is the sane default
        }
        btnAccount.Text = signedIn ? "Sign out" : "Sign in";
        dAccount.Text = signedIn ? "Signed in. Your session stays on this PC." : "Not signed in.";
        if (IsHandleCreated)
            LayoutForDpi(DeviceDpi);  // the new text can need another line: re-stack the rows
    }

    private async void OnAccountClick(object? sender, EventArgs e)
    {
        if (!await main.IsSignedInAsync())
        {
            main.BeginSignIn();
            Hide();  // get out of the way of the sign-in page
            return;
        }

        var keepBtn = new TaskDialogButton("Sign out, keep account");
        var wipeBtn = new TaskDialogButton("Sign out & delete all data");
        var page = new TaskDialogPage
        {
            Caption = "Dayvu",
            Heading = "Sign out of Google?",
            Text = "Keep account: Google remembers this account, so signing back in is quicker.\n\n"
                 + "Delete all data: wipes the widget's entire browser profile (accounts, cookies, cache) — "
                 + "like a fresh install.",
            Icon = TaskDialogIcon.ShieldBlueBar,
            Buttons = { keepBtn, wipeBtn, TaskDialogButton.Cancel },
            AllowCancel = true,
        };

        var result = TaskDialog.ShowDialog(this, page);
        if (result == keepBtn)
            await main.SignOutKeepAccountAsync();
        else if (result == wipeBtn)
            await main.SignOutAsync();
        else
            return;
        RefreshAccountButton();
    }

    // closing the settings window only hides it; the widget keeps running
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    // ---------------- footer ----------------

    /// <summary>"Version X · Report a problem", or an update offer when a newer release exists.</summary>
    private void RefreshAbout()
    {
        const string report = "Report a problem";
        var update = main.AvailableUpdate;
        string head = update is null
            ? $"Dayvu {UpdateChecker.Current}"
            : $"Update available: {update.Version} (you have {UpdateChecker.Current})";
        lnkAbout.Text = head + "  ·  " + report;
        lnkAbout.Links.Clear();
        if (update is not null)
            lnkAbout.Links.Add(0, "Update available".Length, update.PageUrl);
        lnkAbout.Links.Add(lnkAbout.Text.Length - report.Length, report.Length, UpdateChecker.RepoUrl + "/issues/new/choose");
        if (IsHandleCreated)
            LayoutForDpi(DeviceDpi);  // the update line may need more room
    }

    /// <summary>The news message on offer: "Title: text  Read more · Don't show news". Hidden when there is none.</summary>
    private void RefreshNews()
    {
        const string open = "Read more", off = "Don't show news";
        var item = main.CurrentNews;
        swNews.Checked = main.NewsEnabled;
        hasNews = item is not null;  // (Visible reads false while the window is hidden)
        lnkNews.Visible = hasNews;
        lnkNews.Links.Clear();
        if (item is not null)
        {
            string lead = item.Title + ": " + item.Text + "  ";
            lnkNews.Text = lead + open + "  ·  " + off;
            lnkNews.Links.Add(lead.Length, open.Length, "open");
            lnkNews.Links.Add(lnkNews.Text.Length - off.Length, off.Length, "off");
        }
        if (IsHandleCreated)
            LayoutForDpi(DeviceDpi);  // the line appears or goes: the footer moves
    }

    /// <summary>"Free trial: 12 days left.  Get a licence · Enter licence key", or the licence in use. Hidden when no licence is needed.</summary>
    private void RefreshLicense()
    {
        const string buy = "Get a licence", key = "Enter licence key", remove = "Remove from this PC";
        var license = main.License;
        hasLicenseLine = license.Kind != LicenseKind.NotNeeded;
        lnkLicense.Visible = hasLicenseLine;
        lnkLicense.Links.Clear();
        if (license.Kind == LicenseKind.Licensed)
        {
            string lead = license.Plan switch
            {
                "lifetime" => "Licence: lifetime.  ",
                null => "Licence active.  ",
                _ => license.Until is { } until ? $"Licence: {license.Plan}, until {until:d MMM yyyy}.  " : $"Licence: {license.Plan}.  ",
            };
            lnkLicense.Text = lead + remove;
            lnkLicense.Links.Add(lead.Length, remove.Length, "remove");
        }
        else if (hasLicenseLine)
        {
            string lead = license.Kind == LicenseKind.Trial
                ? $"Free trial: {(license.TrialDaysLeft == 1 ? "1 day" : license.TrialDaysLeft + " days")} left.  "
                : license.Unchecked ? "Dayvu couldn't check your licence.  " : "Your free trial has ended.  ";
            lnkLicense.Text = lead + buy + "  ·  " + key;
            lnkLicense.Links.Add(lead.Length, buy.Length, "buy");
            lnkLicense.Links.Add(lnkLicense.Text.Length - key.Length, key.Length, "key");
        }
        if (IsHandleCreated)
            LayoutForDpi(DeviceDpi);  // the line appears, goes or changes length: the footer moves
    }

    internal static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* no default browser */ }
    }

    // ---------------- control factories (colors come from ApplyPalette) ----------------

    private static Label Heading(string text) => new() { Text = text, AutoSize = false };
    private static Label Title(string text) => new() { Text = text, AutoSize = false };
    private static Label Desc(string text) => new() { Text = text, AutoSize = false };
    private static Label Note(string text) => new() { Text = text, AutoSize = false };
    private static Label Value(ContentAlignment align) => new() { TextAlign = align, AutoSize = false };

    private static Button ActionButton(string text)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 1;
        return b;
    }

    private static string SideValue(string side, int percent) => percent == 0 ? side + " off" : $"{side} {percent}%";

    internal static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunValueName) is not null;
    }

    internal static void SetStartup(bool enable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enable)
            key.SetValue(RunValueName, $"\"{Application.ExecutablePath}\"");
        else
            key.DeleteValue(RunValueName, throwOnMissingValue: false);
    }
}
