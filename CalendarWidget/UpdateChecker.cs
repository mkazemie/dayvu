// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using System.Globalization;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace CalendarWidget;

/// <summary>
/// Finds out whether a newer version is out, so Settings and the tray can offer it. Asks two
/// places and believes the higher answer: a small file on dayvu.app (docs/app/version.json,
/// changed with every release) and GitHub's latest release. Sends nothing about the user:
/// plain anonymous requests, the same ones a browser makes for those pages.
/// Two places because each fails in its own way: GitHub's API allows only 60 anonymous
/// requests an hour PER ADDRESS (a whole office can share one) and some networks block it,
/// while the file is only as current as the last release's checklist.
///
/// A new version shows in Settings, the tray menu and the tray tooltip at once. The tray
/// NOTIFICATION is rarer (<see cref="NoticeDue"/>): at most one every
/// <see cref="DaysBetweenNotices"/> days, so frequent releases don't nag. The file can change
/// that number ("noticeDays") and can name a version below which copies are told right away
/// ("urgentBelow", for a fix that should not wait). Versions up to 1.8.1 announce every release.
/// </summary>
public static class UpdateChecker
{
    public const string RepoUrl = "https://github.com/mkazemie/dayvu";
    /// <summary>The website's list of what each version brought ("What's new" on the notification after an update).</summary>
    public const string WhatsNewUrl = "https://dayvu.app/#new";
    private const string VersionFile = "https://dayvu.app/app/version.json";
    private const string LatestApi = "https://api.github.com/repos/mkazemie/dayvu/releases/latest";
    private const int MaxBytes = 64 * 1024;  // both answers are far smaller; never read more
    public const int DaysBetweenNotices = 14;
    private const int MinNoticeDays = 1, MaxNoticeDays = 90;
    private const string DayFormat = "yyyy-MM-dd";

    // Pages opened in the user's browser are always on dayvu.app, never on GitHub (Martin,
    // 2026-12-03): GitHub is where the installer file is fetched from, not a place to send people.
    /// <summary>The website's download section: where the user gets the installer by hand when the update in the app fails.</summary>
    public const string DownloadPageUrl = "https://dayvu.app/?utm_source=app&utm_campaign=update#get";
    /// <summary>The website's help page ("Report a problem").</summary>
    public const string HelpUrl = "https://dayvu.app/help/";

    /// <summary>This build's version (from the project's Version property).</summary>
    public static Version Current { get; } =
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? new Version(v.Major, v.Minor, v.Build) : new Version(0, 0, 0);

    /// <summary>
    /// Urgent: this build is older than the file's "urgentBelow". NoticeDays: days between
    /// two tray notifications about new versions.
    /// </summary>
    public sealed record Release(Version Version, string PageUrl, bool Urgent = false, int NoticeDays = DaysBetweenNotices);

    /// <summary>
    /// Answered: one of the two places told us the latest version (false = offline, blocked
    /// or unreadable: ask again soon). Newer: that version, when it is newer than this build.
    /// </summary>
    public readonly record struct Result(bool Answered, Release? Newer);

    public static async Task<Result> CheckAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = MaxBytes };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Dayvu/" + Current);  // GitHub requires one
        var answers = await Task.WhenAll(
            ReadAsync(http, VersionFile, "version", "url"),
            ReadAsync(http, LatestApi, "tag_name", null));  // GitHub's answer gives the version only, never a page to open
        var latest = answers.Where(r => r is not null).MaxBy(r => r!.Version);
        if (latest is null)
            return new Result(false, null);
        // how often to notify is our file's word, also when GitHub names the newer version
        if (answers[0] is { } file)
            latest = latest with { Urgent = file.Urgent, NoticeDays = file.NoticeDays };
        return new Result(true, latest.Version > Current ? latest : null);
    }

    private static async Task<Release?> ReadAsync(HttpClient http, string address, string versionField, string? pageField)
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync(address));
            return Parse(doc.RootElement, versionField, pageField);
        }
        catch
        {
            return null;  // offline, rate-limited, blocked, or not what we expect
        }
    }

    /// <summary>The release an answer names, or null when it is not a readable answer.</summary>
    internal static Release? Parse(JsonElement root, string versionField, string? pageField)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty(versionField, out var v) || v.ValueKind != JsonValueKind.String
            || !Version.TryParse(v.GetString()!.TrimStart('v', 'V'), out var parsed) || parsed.Build < 0)
            return null;
        var version = new Version(parsed.Major, parsed.Minor, parsed.Build);
        string? page = pageField is not null && root.TryGetProperty(pageField, out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
        bool urgent = root.TryGetProperty("urgentBelow", out var b) && b.ValueKind == JsonValueKind.String
            && Version.TryParse(b.GetString()!.TrimStart('v', 'V'), out var below) && below.Build >= 0
            && Current < new Version(below.Major, below.Minor, below.Build);
        int noticeDays = root.TryGetProperty("noticeDays", out var d) && d.ValueKind == JsonValueKind.Number && d.TryGetInt32(out int days)
            ? Math.Clamp(days, MinNoticeDays, MaxNoticeDays) : DaysBetweenNotices;
        // the link is opened in the user's browser: only ever a page of our own site
        return new Release(version, IsOurPage(page) ? page! : DownloadPageUrl, urgent, noticeDays);
    }

    /// <summary>
    /// Whether to show the tray notification for this release now. Each version is announced
    /// once at most; between two announcements lie <see cref="Release.NoticeDays"/> days,
    /// counted from <paramref name="lastNoticeDay"/> (see <see cref="StartCounting"/>). An
    /// urgent release does not wait.
    /// </summary>
    public static bool NoticeDue(Release release, string? notifiedVersion, string? lastNoticeDay, DateTime today)
    {
        if (notifiedVersion == release.Version.ToString())
            return false;
        if (release.Urgent)
            return true;
        return ParseDay(lastNoticeDay) is not { } last || Math.Abs((today - last).TotalDays) >= release.NoticeDays;
    }

    /// <summary>
    /// The day the quiet time is counted from when no notification was shown yet by this or a
    /// later version: today. So neither a new install nor a copy just updated from a version
    /// that announced every release is told about the next one the day after.
    /// Returns null when a readable day is already stored.
    /// </summary>
    public static string? StartCounting(string? lastNoticeDay, DateTime today) =>
        ParseDay(lastNoticeDay) is null ? Day(today) : null;

    public static string Day(DateTime day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);

    private static DateTime? ParseDay(string? day) =>
        DateTime.TryParseExact(day, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static bool IsOurPage(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host == "dayvu.app";
}
