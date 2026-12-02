// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CalendarWidget;

/// <summary>A short message from dayvu.app: one title, one line of text and a link to a page there.</summary>
public sealed record NewsItem(string Id, string Title, string Text, string Url, string? Until);

/// <summary>
/// Occasional news from the author (a new version supports something, a way to support the
/// project). The messages live in a small file on the website, so wording, links and timing
/// change there, not in the app. Reading it sends nothing about the user: a plain download of
/// a public file, and every condition is checked here on the PC.
///
/// The limits are fixed in this code so that no mistake in the file can make Dayvu a nuisance:
/// - nothing during the first <see cref="QuietDaysAfterInstall"/> days of use;
/// - at most one message every <see cref="DaysBetweenMessages"/> days, and the file isn't even
///   downloaded while none could be shown;
/// - each message appears once: one tray notification, then a line in Settings and the tray
///   menu until it is opened;
/// - links can only lead to dayvu.app, and the text is plain text of limited length;
/// - off with the Settings switch or the DisableNews / DisableUpdateCheck company policies.
/// </summary>
public static class News
{
    public const string FeedUrl = "https://dayvu.app/app/messages.json";
    public const int QuietDaysAfterInstall = 14;
    public const int DaysBetweenMessages = 30;
    private const int MaxTitle = 60, MaxText = 200, MaxFeedBytes = 64 * 1024, MaxSeen = 200;
    private const string DayFormat = "yyyy-MM-dd";

    public static bool Enabled(AppSettings s) => s.NewsEnabled && !Telemetry.NewsDisabledByPolicy;

    /// <summary>
    /// Remember the day Dayvu was first used here. Installs from before this feature get the
    /// age of their data folder, so long-time users aren't treated as new.
    /// </summary>
    public static void Init(AppSettings s)
    {
        if (ParseDay(s.FirstSeenDay) is not null)
            return;
        var first = DateTime.Today;
        try
        {
            if (Directory.Exists(AppSettings.DataFolder))
            {
                var created = Directory.GetCreationTime(AppSettings.DataFolder).Date;
                if (created < first && created.Year >= 2026)
                    first = created;
            }
        }
        catch { /* unreadable: count from today */ }
        s.FirstSeenDay = first.ToString(DayFormat, CultureInfo.InvariantCulture);
        s.Save();
    }

    /// <summary>Whether a message could be shown today at all (otherwise the file isn't downloaded).</summary>
    public static bool Due(AppSettings s, DateTime today)
    {
        if (!Enabled(s))
            return false;
        if (ParseDay(s.FirstSeenDay) is not { } first || (today - first).TotalDays < QuietDaysAfterInstall)
            return false;
        return ParseDay(s.LastNewsDay) is not { } last || Math.Abs((today - last).TotalDays) >= DaysBetweenMessages;
    }

    /// <summary>The message to show now, or null (not due, none applies, offline, bad file).</summary>
    public static async Task<NewsItem?> CheckAsync(AppSettings s)
    {
        var today = DateTime.Today;
        if (!Due(s, today))
            return null;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = MaxFeedBytes };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Dayvu/" + UpdateChecker.Current);
            using var doc = JsonDocument.Parse(await http.GetStringAsync(FeedUrl));
            return Pick(doc.RootElement, s, today, UpdateChecker.Current);
        }
        catch
        {
            return null;  // offline, blocked, or the file is broken: say nothing
        }
    }

    /// <summary>The first message in the file whose conditions all hold for this install.</summary>
    internal static NewsItem? Pick(JsonElement root, AppSettings s, DateTime today, Version current)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("messages", out var list)
            || list.ValueKind != JsonValueKind.Array)
            return null;
        int daysUsed = ParseDay(s.FirstSeenDay) is { } first ? (int)(today - first).TotalDays : 0;
        foreach (var m in list.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Object)
                continue;
            string? id = Str(m, "id"), title = Str(m, "title"), text = Str(m, "text"), url = Str(m, "url");
            if (string.IsNullOrWhiteSpace(id) || id.Length > 64 || string.IsNullOrWhiteSpace(title)
                || string.IsNullOrWhiteSpace(text) || !IsOurSite(url))
                continue;
            if (s.SeenNewsIds.Contains(id))
                continue;

            // conditions; one that is present but unreadable means "not for this version of the app"
            if (!Int(m, "minDays", 0, out int minDays) || daysUsed < minDays)
                continue;
            if (!Ver(m, "minVersion", out var minV) || (minV is not null && current < minV))
                continue;
            if (!Ver(m, "maxVersion", out var maxV) || (maxV is not null && current > maxV))
                continue;
            if (!Day(m, "from", out var from) || (from is not null && today < from))
                continue;
            if (!Day(m, "until", out var until) || (until is not null && today > until))
                continue;
            if (!Int(m, "percent", 100, out int percent) || Bucket(s.InstallId, id) >= percent)
                continue;

            return new NewsItem(id, Clean(title, MaxTitle), Clean(text, MaxText), url!,
                until?.ToString(DayFormat, CultureInfo.InvariantCulture));
        }
        return null;
    }

    /// <summary>Record that <paramref name="item"/> was shown: once only, and it starts the month's pause.</summary>
    public static void MarkShown(AppSettings s, NewsItem item)
    {
        s.SeenNewsIds.Add(item.Id);
        if (s.SeenNewsIds.Count > MaxSeen)
            s.SeenNewsIds.RemoveRange(0, s.SeenNewsIds.Count - MaxSeen);
        s.LastNewsDay = DateTime.Today.ToString(DayFormat, CultureInfo.InvariantCulture);
        s.CurrentNews = item;
        s.Save();
    }

    /// <summary>The message still offered in Settings and the tray menu, dropped once it is out of date or news is off.</summary>
    public static NewsItem? Current(AppSettings s)
    {
        var item = s.CurrentNews;
        if (item is null)
            return null;
        bool expired = ParseDay(item.Until) is { } until && DateTime.Today > until;
        if (expired || !Enabled(s) || !IsOurSite(item.Url))
        {
            s.CurrentNews = null;
            s.Save();
            return null;
        }
        return item;
    }

    /// <summary>Only https pages on dayvu.app (or a subdomain) may be opened from a message.</summary>
    public static bool IsOurSite(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort
        && string.IsNullOrEmpty(u.UserInfo)
        && (u.Host.Equals("dayvu.app", StringComparison.OrdinalIgnoreCase)
            || u.Host.EndsWith(".dayvu.app", StringComparison.OrdinalIgnoreCase));

    // ---------------- details ----------------

    private static DateTime? ParseDay(string? day) =>
        DateTime.TryParseExact(day, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static string? Str(JsonElement m, string name) =>
        m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // each reader returns false when the property exists but can't be understood
    private static bool Int(JsonElement m, string name, int fallback, out int value)
    {
        value = fallback;
        if (!m.TryGetProperty(name, out var v))
            return true;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out value);
    }

    private static bool Ver(JsonElement m, string name, out Version? value)
    {
        value = null;
        if (!m.TryGetProperty(name, out var v))
            return true;
        return v.ValueKind == JsonValueKind.String && Version.TryParse(v.GetString(), out value);
    }

    private static bool Day(JsonElement m, string name, out DateTime? value)
    {
        value = null;
        if (!m.TryGetProperty(name, out var v))
            return true;
        value = v.ValueKind == JsonValueKind.String ? ParseDay(v.GetString()) : null;
        return value is not null;
    }

    // a stable number 0..99 per install and message, for showing a message to a share of users
    // first; worked out here, never sent anywhere
    private static int Bucket(string? installId, string messageId)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes((installId ?? "") + "|" + messageId));
        return (int)(BitConverter.ToUInt32(hash, 0) % 100);
    }

    // one line of plain text: control characters become spaces, overlong text is cut
    private static string Clean(string s, int max)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
            sb.Append(char.IsControl(c) ? ' ' : c);
        string t = sb.ToString().Trim();
        return t.Length <= max ? t : t[..(max - 1)].TrimEnd() + "…";
    }
}
