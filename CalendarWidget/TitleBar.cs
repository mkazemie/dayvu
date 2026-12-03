// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

namespace CalendarWidget;

/// <summary>
/// The widget's title bar, visible in BOTH modes. It is a separate top-level window
/// owned by MainForm (owned windows always float directly above their owner), so it is
/// never subject to the click-through styling applied to the main window's tree — the
/// controls keep working while the calendar underneath passes clicks to the desktop.
/// Dragging it forwards a native caption drag to the owner, so Aero Snap works.
/// In widget mode the window shrinks to just its two buttons in the owner's top right corner,
/// without outline or rounded corners; the calendar page blends them in (MainForm.ApplyEdgeShadows).
/// Colors follow the calendar's theme (<see cref="ApplyTheme"/>); sizes follow the DPI of
/// the monitor the bar is on (<see cref="BarHeight"/> changes with it).
/// </summary>
public class TitleBar : Form
{
    // 96-DPI design metrics, scaled to the bar's monitor in ApplyScale
    private const int LogicalHeight = 34;
    private const int LogicalBtnW = 46;

    private static readonly Color CloseHover = Color.FromArgb(196, 43, 28);  // Win11 close-button red

    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 2;

    private readonly Form owner;
    private readonly Action onToggleMaximize;
    private readonly PictureBox iconBox;
    private readonly Label title;
    private readonly Button btnToggle;
    private readonly Button btnMenu;
    private readonly Button btnMax;
    private readonly Button btnClose;
    private readonly ToolTip tips = new();
    private Theme theme = Theme.Dark;
    private bool maximized;
    private bool allowMove = true;
    private bool clickThrough;
    private int btnW = LogicalBtnW;

    /// <summary>Bar height in pixels at the bar's DPI; the owner reserves a strip this tall.</summary>
    public int BarHeight { get; private set; } = LogicalHeight;

    /// <summary>Width in pixels of what is left of the bar in widget mode: the mode and Settings buttons.</summary>
    public int WidgetButtonsWidth => 2 * btnW;

    /// <summary>Raised when a DPI change resized the bar, so the owner can resize its strip.</summary>
    public event EventHandler? BarHeightChanged;

    // the bar must never steal focus from the owner or anything else
    /// <summary>"Allow moving and resizing": off = the bar no longer drags or maximizes the window.</summary>
    public bool AllowMove
    {
        get => allowMove;
        set
        {
            if (allowMove == value)
                return;
            allowMove = value;
            LayoutButtons();  // the maximize button comes and goes with it
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= unchecked((int)NativeMethods.WS_EX_NOACTIVATE);
            return cp;
        }
    }

    public TitleBar(Form owner, Action onToggle, Action onSettings, Action onToggleMaximize)
    {
        this.owner = owner;
        this.onToggleMaximize = onToggleMaximize;

        AutoScaleMode = AutoScaleMode.None;  // ApplyScale lays the bar out for its DPI
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;

        iconBox = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom };
        try { iconBox.Image = Icon.ExtractAssociatedIcon(Application.ExecutablePath)?.ToBitmap(); } catch { }

        title = new Label
        {
            Text = "Dayvu",
            AutoEllipsis = true,  // a narrow widget truncates the title instead of hiding it under the buttons
            BackColor = Color.Transparent,
        };

        btnToggle = MakeButton("");  // mouse: toggle click-through
        btnMenu = MakeButton("");    // hamburger: settings
        btnClose = MakeButton("");   // ChromeClose
        btnMax = MakeButton("");    // ChromeMaximize; ChromeRestore while maximized (Reposition)
        // names for screen readers and UI automation (the glyphs alone say nothing)
        btnToggle.AccessibleName = "Switch between widget and interactive mode";
        btnMenu.AccessibleName = "Settings";
        btnMax.AccessibleName = "Maximize";
        btnClose.AccessibleName = "Close";
        btnToggle.Click += (_, _) => onToggle();
        btnMenu.Click += (_, _) => onSettings();
        btnMax.Click += (_, _) => onToggleMaximize();
        btnClose.Click += (_, _) => Application.Exit();
        // Win11 caption style: white glyph on the red hover
        btnClose.MouseEnter += (_, _) => btnClose.ForeColor = Color.White;
        btnClose.MouseLeave += (_, _) => btnClose.ForeColor = theme.Fore;

        tips.SetToolTip(btnToggle, "Toggle click-through (pass clicks to the desktop or not)");
        tips.SetToolTip(btnMenu, "Settings");
        tips.SetToolTip(btnMax, "Maximize");
        tips.SetToolTip(btnClose, "Exit widget");

        Controls.AddRange([iconBox, title, btnToggle, btnMenu, btnMax, btnClose]);

        // right-align the buttons whenever the bar resizes with the window
        Resize += (_, _) => LayoutButtons();

        // dragging the bar (or the title/icon on it) moves the owner window
        MouseDown += StartDrag;
        title.MouseDown += StartDrag;
        iconBox.MouseDown += StartDrag;

        ApplyScale();
        ApplyTheme(theme);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.SetWindowOutline(Handle, show: !clickThrough);
        ApplyScale();  // DeviceDpi is the real monitor's only once the handle exists
    }

    // moved onto a monitor with another scale: re-lay out ourselves. Cancelled so WinForms
    // doesn't also rescale controls/fonts on top; Reposition() owns the bounds.
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        e.Cancel = true;
        base.OnDpiChanged(e);
        ApplyScale();
    }

    private void ApplyScale()
    {
        int dpi = DeviceDpi;
        int S(int v) => UiScale.Px(v, dpi);

        var titleFont = UiScale.Font(9.5f, dpi);
        var iconFont = UiScale.IconFont(10f, dpi);

        int oldHeight = BarHeight;
        BarHeight = S(LogicalHeight);
        btnW = S(LogicalBtnW);

        iconBox.Bounds = new Rectangle(S(12), (BarHeight - S(16)) / 2, S(16), S(16));
        title.Font = titleFont;
        int titleH = title.PreferredHeight;
        title.SetBounds(S(36), (BarHeight - titleH) / 2, title.Width, titleH);
        foreach (var b in new[] { btnToggle, btnMenu, btnMax, btnClose })
        {
            b.Font = iconFont;
            b.Size = new Size(btnW, BarHeight);
        }
        Height = BarHeight;
        LayoutButtons();

        if (BarHeight != oldHeight)
            BarHeightChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Recolor to match the calendar page: background, glyphs, hover highlight.</summary>
    public void ApplyTheme(Theme t)
    {
        theme = t;
        BackColor = t.Back;
        title.ForeColor = t.Fore;
        foreach (var b in new[] { btnToggle, btnMenu, btnMax, btnClose })
        {
            b.BackColor = t.Back;
            b.ForeColor = t.Fore;
            b.FlatAppearance.MouseOverBackColor = b == btnClose ? CloseHover : t.Hover;
            b.FlatAppearance.MouseDownBackColor = b == btnClose ? CloseHover : t.Hover;
        }
        btnToggle.ForeColor = clickThrough ? t.Accent : t.Fore;
    }

    /// <summary>
    /// Snap the bar onto the top edge of the owner window. Called for every move during a
    /// drag, so it uses raw SetWindowPos — the WinForms Bounds setter would run the full
    /// managed layout pipeline per pixel and make dragging visibly laggy.
    /// </summary>
    public void Reposition()
    {
        if (!IsHandleCreated || !owner.IsHandleCreated)
            return;
        // track the CLIENT origin, not Bounds: when maximized the window rect overhangs
        // the monitor by the invisible frame, but the client rect stays fully visible
        var origin = owner.PointToScreen(Point.Empty);
        // widget mode: the window IS the two buttons, in the owner's top right corner.
        // Not a full-width window clipped by a Region: Windows 11 still draws that
        // window's outline along the whole rectangle, a line across the top of the calendar.
        int width = owner.ClientSize.Width;
        int w = clickThrough ? Math.Min(WidgetButtonsWidth, width) : width;
        NativeMethods.SetWindowPos(Handle, IntPtr.Zero, origin.X + width - w, origin.Y, w, BarHeight,
            NativeMethods.SWP_NOZORDER_NOACTIVATE);

        // the button offers the opposite of the window's state (IsZoomed: WindowState lags mid-transition)
        bool zoomed = NativeMethods.IsZoomed(owner.Handle);
        if (zoomed != maximized)
        {
            maximized = zoomed;
            btnMax.Text = zoomed ? "" : "";
            btnMax.AccessibleName = zoomed ? "Restore" : "Maximize";
            tips.SetToolTip(btnMax, btnMax.AccessibleName);
        }
    }

    /// <summary>
    /// Widget mode: tint the mouse icon; hide close; disable drag/maximize; shrink to the
    /// buttons, with no outline or rounded corners so they blend into the calendar. The bar always takes the widget's current opacity so it reads as part of
    /// the calendar — also in interactive mode while Settings previews a transparency.
    /// </summary>
    public void UpdateState(bool clickThrough, double widgetOpacity)
    {
        this.clickThrough = clickThrough;
        btnToggle.ForeColor = clickThrough ? theme.Accent : theme.Fore;
        btnClose.Visible = !clickThrough;
        iconBox.Visible = title.Visible = !clickThrough;  // no room, and nothing to say, beside two buttons
        if (IsHandleCreated)
            NativeMethods.SetWindowOutline(Handle, show: !clickThrough);
        Reposition();  // the window's own size changes with the mode
        LayoutButtons();
        Opacity = widgetOpacity;
    }

    private void LayoutButtons()
    {
        // decided by mode, not Button.Visible: that reads false until the bar is first shown
        // maximize only where the window may be resized: interactive mode with moving allowed
        Button[] shown = clickThrough ? [btnToggle, btnMenu]
            : allowMove ? [btnToggle, btnMenu, btnMax, btnClose]
            : [btnToggle, btnMenu, btnClose];
        btnMax.Visible = shown.Contains(btnMax);
        int buttonsLeft = Width - shown.Length * btnW;
        for (int i = 0; i < shown.Length; i++)
            shown[i].Location = new Point(buttonsLeft + i * btnW, 0);
        title.Width = Math.Max(0, buttonsLeft - title.Left);

        // widget mode: the window is ONLY its buttons (Reposition sizes it to them), so
        // everything beside them is simply not ours and clicks reach whatever is below:
        // the click-through calendar, desktop icons in live-wallpaper mode.
    }

    private static Button MakeButton(string glyph)
    {
        var b = new BarButton
        {
            Text = glyph,
            FlatStyle = FlatStyle.Flat,
            TabStop = false,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    /// <summary>
    /// A flat button that never draws the "this one was clicked last" outline: WinForms
    /// frames the focused/default button, which left a box around a button of the bar.
    /// </summary>
    private sealed class BarButton : Button
    {
        protected override bool ShowFocusCues => false;
        public override void NotifyDefault(bool value) => base.NotifyDefault(false);
    }

    private void StartDrag(object? sender, MouseEventArgs e)
    {
        // widget mode: the bar only hosts the toggle/settings buttons — the pinned
        // widget must not be movable or maximizable by accident
        if (clickThrough || !AllowMove || e.Button != MouseButtons.Left)
            return;
        if (e.Clicks == 2)
        {
            onToggleMaximize();  // native caption double-click behavior
            return;
        }
        // native caption drag on the OWNER: gives live move + Aero Snap (drag-to-top/edges)
        NativeMethods.ReleaseCapture();
        NativeMethods.SendMessage(owner.Handle, WM_NCLBUTTONDOWN, new IntPtr(HTCAPTION), IntPtr.Zero);
    }
}
