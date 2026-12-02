// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CalendarWidget;

/// <summary>
/// Draws a small calendar-page icon with today's day of the month for the tray. Drawn at
/// the tray's icon size so the digits stay crisp at every display scale.
/// </summary>
internal static class TrayDateIcon
{
    // the band along the top shows the mode: accent while the calendar takes clicks
    // (interactive), muted while it's a click-through widget
    private static readonly Color BandInteractive = Color.FromArgb(37, 99, 235);
    private static readonly Color BandWidgetLight = Color.FromArgb(150, 154, 160);
    private static readonly Color BandWidgetDark = Color.FromArgb(120, 124, 130);

    /// <summary>True when the taskbar uses the dark theme (the default on Windows 11).</summary>
    public static bool TaskbarIsDark()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is not int light || light == 0;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>A new icon for <paramref name="day"/>, matching the taskbar theme; free it with <see cref="Free"/>.</summary>
    public static Icon Create(int day, bool darkTaskbar, bool widgetMode)
    {
        // a page that blends with the taskbar, with digits in strong contrast
        var pageColor = darkTaskbar ? Color.FromArgb(58, 58, 60) : Color.FromArgb(252, 252, 252);
        var digitColor = darkTaskbar ? Color.FromArgb(245, 245, 245) : Color.FromArgb(32, 33, 36);
        var edgeColor = darkTaskbar ? Color.FromArgb(110, 255, 255, 255) : Color.FromArgb(90, 0, 0, 0);
        var bandColor = !widgetMode ? BandInteractive : darkTaskbar ? BandWidgetDark : BandWidgetLight;

        int size = SystemInformation.SmallIconSize.Width;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float r = size * 0.18f;
            var page = new RectangleF(0.5f, 0.5f, size - 1f, size - 1f);
            using (var path = Rounded(page, r))
            {
                using (var fill = new SolidBrush(pageColor))
                    g.FillPath(fill, path);
                float band = size * 0.26f;
                g.SetClip(path);
                using (var b = new SolidBrush(bandColor))
                    g.FillRectangle(b, 0, 0, size, band);
                g.ResetClip();
                using (var pen = new Pen(edgeColor, Math.Max(1f, size / 32f)))
                    g.DrawPath(pen, path);

                string text = day.ToString();
                float em = size * (text.Length == 1 ? 0.62f : 0.54f);
                using var font = new Font("Segoe UI", em, FontStyle.Bold, GraphicsUnit.Pixel);
                using var brush = new SolidBrush(digitColor);
                var area = new RectangleF(0, band - size * 0.04f, size, size - band + size * 0.04f);
                using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(text, font, brush, area, fmt);
            }
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    /// <summary>Icon.FromHandle doesn't own its handle: release it explicitly.</summary>
    public static void Free(Icon? icon)
    {
        if (icon is null)
            return;
        var h = icon.Handle;
        icon.Dispose();
        NativeMethods.DestroyIcon(h);
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
