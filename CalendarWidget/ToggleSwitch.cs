// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using System.Drawing.Drawing2D;

namespace CalendarWidget;

/// <summary>A Windows 11 style on/off switch, drawn at the control's DPI.</summary>
public class ToggleSwitch : Control
{
    public const int LogicalWidth = 40, LogicalHeight = 20;

    private bool isChecked;

    public event EventHandler? CheckedChanged;

    public Color OnColor { get; set; } = Color.FromArgb(37, 99, 235);
    public Color OnKnob { get; set; } = Color.White;
    public Color OffColor { get; set; } = Color.FromArgb(96, 99, 104);

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.CheckButton;
    }

    public bool Checked
    {
        get => isChecked;
        set
        {
            if (isChecked == value)
                return;
            isChecked = value;
            AccessibleDescription = value ? "On" : "Off";
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Toggle() => Checked = !Checked;

    // screen readers and UI automation: a check button that reports its state and toggles on its default action
    protected override AccessibleObject CreateAccessibilityInstance() => new SwitchAccessibleObject(this);

    private sealed class SwitchAccessibleObject(ToggleSwitch owner) : ControlAccessibleObject(owner)
    {
        public override AccessibleRole Role => AccessibleRole.CheckButton;
        public override string DefaultAction => owner.Checked ? "Turn off" : "Turn on";
        public override AccessibleStates State =>
            base.State | AccessibleStates.Focusable | (owner.Checked ? AccessibleStates.Checked : AccessibleStates.None);
        public override void DoDefaultAction() => owner.Toggle();
    }

    protected override void OnClick(EventArgs e)
    {
        Focus();
        Toggle();
        base.OnClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            Toggle();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float k = DeviceDpi / 96f;
        float w = LogicalWidth * k, h = LogicalHeight * k;
        float x = (Width - w) / 2f, y = (Height - h) / 2f;
        var pill = new RectangleF(x + 0.5f, y + 0.5f, w - 1, h - 1);

        using (var path = Pill(pill))
        {
            if (isChecked)
            {
                using var fill = new SolidBrush(OnColor);
                g.FillPath(fill, path);
            }
            else
            {
                using var pen = new Pen(OffColor, Math.Max(1f, k));
                g.DrawPath(pen, path);
            }
        }

        // the knob sits right when on, and is a little smaller while off, like Windows
        float knob = (isChecked ? 12 : 10) * k;
        float cx = isChecked ? pill.Right - pill.Height / 2f : pill.Left + pill.Height / 2f;
        float cy = pill.Top + pill.Height / 2f;
        using (var b = new SolidBrush(isChecked ? OnKnob : OffColor))
            g.FillEllipse(b, cx - knob / 2, cy - knob / 2, knob, knob);

        if (Focused && ShowFocusCues)
        {
            using var ring = new Pen(isChecked ? OnColor : OffColor, Math.Max(1f, k)) { DashStyle = DashStyle.Dot };
            var r = RectangleF.Inflate(pill, 2.5f * k, 2.5f * k);
            using var path = Pill(r);
            g.DrawPath(ring, path);
        }
    }

    private static GraphicsPath Pill(RectangleF r)
    {
        var p = new GraphicsPath();
        float d = r.Height;
        p.AddArc(r.X, r.Y, d, d, 90, 180);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 180);
        p.CloseFigure();
        return p;
    }
}
