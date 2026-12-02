// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using Microsoft.Win32;

namespace CalendarWidget;

/// <summary>Colors of the Settings window, following the Windows app theme (light or dark).</summary>
public sealed record SettingsPalette(
    bool Dark, Color Back, Color Card, Color CardBorder, Color Divider, Color Fore, Color Muted,
    Color Accent, Color OnAccent, Color Track, Color ButtonHover, Color Heart)
{
    public static readonly SettingsPalette DarkTheme = new(
        Dark: true,
        Back: Color.FromArgb(32, 32, 32),
        Card: Color.FromArgb(43, 43, 43),
        CardBorder: Color.FromArgb(56, 56, 56),
        Divider: Color.FromArgb(58, 58, 58),
        Fore: Color.FromArgb(243, 243, 243),
        Muted: Color.FromArgb(168, 168, 168),
        Accent: Color.FromArgb(122, 167, 255),
        OnAccent: Color.FromArgb(24, 24, 24),
        Track: Color.FromArgb(85, 85, 85),
        ButtonHover: Color.FromArgb(55, 55, 55),
        Heart: Color.FromArgb(242, 139, 130));

    public static readonly SettingsPalette LightTheme = new(
        Dark: false,
        Back: Color.FromArgb(243, 243, 243),
        Card: Color.FromArgb(251, 251, 251),
        CardBorder: Color.FromArgb(229, 229, 229),
        Divider: Color.FromArgb(234, 234, 234),
        Fore: Color.FromArgb(27, 27, 27),
        Muted: Color.FromArgb(96, 99, 104),
        Accent: Color.FromArgb(37, 99, 235),
        OnAccent: Color.White,
        Track: Color.FromArgb(200, 200, 200),
        ButtonHover: Color.FromArgb(236, 236, 236),
        Heart: Color.FromArgb(217, 48, 37));

    /// <summary>The palette for the current Windows app theme.</summary>
    public static SettingsPalette Current() => AppsUseDarkTheme() ? DarkTheme : LightTheme;

    private static bool AppsUseDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch
        {
            return false;
        }
    }
}
