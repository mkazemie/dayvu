// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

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
/// </summary>
public static class UpdateChecker
{
    public const string RepoUrl = "https://github.com/mkazemie/dayvu";
    private const string VersionFile = "https://dayvu.app/app/version.json";
    private const string LatestApi = "https://api.github.com/repos/mkazemie/dayvu/releases/latest";
    private const int MaxBytes = 64 * 1024;  // both answers are far smaller; never read more

    /// <summary>This build's version (from the project's Version property).</summary>
    public static Version Current { get; } =
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? new Version(v.Major, v.Minor, v.Build) : new Version(0, 0, 0);

    public sealed record Release(Version Version, string PageUrl);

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
            ReadAsync(http, LatestApi, "tag_name", "html_url"));
        var latest = answers.Where(r => r is not null).MaxBy(r => r!.Version);
        if (latest is null)
            return new Result(false, null);
        return new Result(true, latest.Version > Current ? latest : null);
    }

    private static async Task<Release?> ReadAsync(HttpClient http, string address, string versionField, string pageField)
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
    internal static Release? Parse(JsonElement root, string versionField, string pageField)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty(versionField, out var v) || v.ValueKind != JsonValueKind.String
            || !Version.TryParse(v.GetString()!.TrimStart('v', 'V'), out var parsed) || parsed.Build < 0)
            return null;
        var version = new Version(parsed.Major, parsed.Minor, parsed.Build);
        string? page = root.TryGetProperty(pageField, out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
        // the link is opened in the user's browser: only ever our own release pages or site
        return new Release(version, IsOurPage(page) ? page! : RepoUrl + "/releases/latest");
    }

    private static bool IsOurPage(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host == "dayvu.app"
            || (uri.Host == "github.com" && uri.AbsolutePath.StartsWith("/mkazemie/dayvu/", StringComparison.OrdinalIgnoreCase)));
}
