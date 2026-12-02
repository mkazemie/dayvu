// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using System.Drawing.Drawing2D;

namespace CalendarWidget;

/// <summary>A flat one-thumb slider in the style of <see cref="EdgeShadowSlider"/>.</summary>
public class FlatSlider : Control
{
    private const int ThumbR = 8, Track = 6;
    public const int LogicalHeight = 2 * (ThumbR + 4);

    private int value, minimum, maximum = 100;
    private bool dragging;

    /// <summary>Raised when the user moves the thumb (not for programmatic changes).</summary>
    public event EventHandler? ValueChanged;

    public Color TrackColor { get; set; } = Color.FromArgb(85, 85, 85);
    public Color Accent { get; set; } = Color.FromArgb(122, 167, 255);

    public FlatSlider()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.Slider;
    }

    public int Minimum { get => minimum; set { minimum = value; Invalidate(); } }
    public int Maximum { get => maximum; set { maximum = value; Invalidate(); } }

    public int Value
    {
        get => value;
        set { this.value = Math.Clamp(value, minimum, maximum); Invalidate(); }
    }

    private float K => DeviceDpi / 96f;
    private float Pad => (ThumbR + 4) * K;
    private float XAt(int v) => Pad + (Width - 2 * Pad) * (v - minimum) / Math.Max(1, maximum - minimum);
    private int ValueAt(int x) => minimum + (int)Math.Round((x - Pad) / Math.Max(1f, Width - 2 * Pad) * (maximum - minimum));

    private void SetFromUser(int v)
    {
        v = Math.Clamp(v, minimum, maximum);
        if (v == value)
            return;
        value = v;
        AccessibleDescription = v.ToString();
        Invalidate();
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;
        Focus();
        dragging = true;
        Capture = true;
        SetFromUser(ValueAt(e.X));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragging)
            SetFromUser(ValueAt(e.X));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        dragging = false;
        Capture = false;
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Home) { SetFromUser(minimum); return; }
        if (e.KeyCode == Keys.End) { SetFromUser(maximum); return; }
        int step = e.KeyCode switch
        {
            Keys.Left or Keys.Down => -1,
            Keys.Right or Keys.Up => 1,
            Keys.PageDown => -10,
            Keys.PageUp => 10,
            _ => 0,
        };
        if (step != 0)
            SetFromUser(value + step);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cy = Height / 2f, x0 = XAt(minimum), x1 = XAt(maximum), xv = XAt(value);
        using (var track = new Pen(TrackColor, Track * K) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(track, x0, cy, x1, cy);
        if (xv > x0)
        {
            using var fill = new Pen(Accent, Track * K) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(fill, x0, cy, xv, cy);
        }
        float r = ThumbR * K;
        using (var thumb = new SolidBrush(Accent))
            g.FillEllipse(thumb, xv - r, cy - r, 2 * r, 2 * r);
        if (Focused)
        {
            float rr = (ThumbR + 3) * K;
            using var pen = new Pen(Color.FromArgb(140, Accent), 1.5f * K);
            g.DrawEllipse(pen, xv - rr, cy - rr, 2 * rr, 2 * rr);
        }
    }
}
