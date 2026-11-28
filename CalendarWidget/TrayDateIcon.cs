// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CalendarWidget;

/// <summary>
/// Draws a small calendar-page icon with today's day of the month for the tray. Drawn at
/// the tray's icon size so the digits stay crisp at every display scale.
/// </summary>
internal static class TrayDateIcon
{
    private static readonly Color Page = Color.FromArgb(250, 250, 250);
    private static readonly Color Band = Color.FromArgb(37, 99, 235);
    private static readonly Color Digits = Color.FromArgb(32, 33, 36);

    /// <summary>A new icon for <paramref name="day"/>; the caller disposes it with <see cref="Free"/>.</summary>
    public static Icon Create(int day)
    {
        int size = SystemInformation.SmallIconSize.Width;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float r = size * 0.18f;
            var page = new RectangleF(0.5f, 0.5f, size - 1f, size - 1f);
            using (var path = Rounded(page, r))
            using (var fill = new SolidBrush(Page))
                g.FillPath(fill, path);
            // a colored band along the top marks it as a calendar page
            float band = size * 0.26f;
            using (var clip = Rounded(page, r))
            {
                g.SetClip(clip);
                using var b = new SolidBrush(Band);
                g.FillRectangle(b, 0, 0, size, band);
                g.ResetClip();
            }
            string text = day.ToString();
            float em = size * (text.Length == 1 ? 0.62f : 0.54f);
            using var font = new Font("Segoe UI", em, FontStyle.Bold, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Digits);
            var area = new RectangleF(0, band - size * 0.04f, size, size - band + size * 0.04f);
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(text, font, brush, area, fmt);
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
