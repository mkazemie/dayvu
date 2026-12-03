// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace CalendarWidget;

public enum LicenseKind
{
    /// <summary>Nothing to show or check: licensing is not switched on, or the server says no licence is needed.</summary>
    NotNeeded,
    /// <summary>In the free trial; <see cref="LicenseStatus.TrialDaysLeft"/> days remain.</summary>
    Trial,
    /// <summary>A licence key is in use on this PC.</summary>
    Licensed,
    /// <summary>The trial is over and there is no working licence: the calendar is replaced by the "trial ended" page.</summary>
    Locked,
}

/// <param name="Plan">monthly, annual or lifetime, as the seller names it (Licensed only).</param>
/// <param name="Until">When the paid period ends or renews (Licensed, when known).</param>
/// <param name="Unchecked">Locked although a key is entered: the licence could not be checked for too long.</param>
public sealed record LicenseStatus(LicenseKind Kind, int TrialDaysLeft = 0, string? Plan = null, DateTime? Until = null, bool Unchecked = false)
{
    public bool Locked => Kind == LicenseKind.Locked;
}

/// <summary>
/// The free trial and the licence key.
///
/// What is sent to the author's server (t.dayvu.app/license), and nothing else: a one-way hash
/// of this PC's Windows machine ID (so that reinstalling does not start a new trial), the app
/// version and, once the user has entered one, the licence key. This is separate from the
/// usage statistics: it does not carry their install ID and does not follow their switch,
/// because a trial cannot be counted without it.
///
/// The server's answer (when the trial started and ends, whether the key is good) is signed;
/// the app keeps the last answer and trusts only what carries the signature, so editing
/// settings.json changes nothing. Without any answer (offline, blocked) the trial is counted
/// from a date kept on this PC, and a licence stays good for <see cref="GraceDays"/> days after
/// its last successful check, so a bad connection never locks out someone who paid.
///
/// The app talks only to that server, never to a payment provider: who sells the licences can
/// change without a new release. The server can also tell every copy that no licence is needed
/// (its "free" mode), which is the way back if selling ever has to stop.
/// </summary>
public static class Licensing
{
    /// <summary>
    /// On since 1.8.0, the first version that is sold. While false, no request is made, nothing
    /// is shown and nothing is locked (HKCU\Software\Dayvu LicensingPreview=1 switches it on anyway).
    /// The server still has the last word: in its "free" mode every copy needs no licence.
    /// </summary>
    public const bool Released = true;

    public const int TrialDays = 30;
    public const int GraceDays = 14;        // a licence is trusted this long after its last successful check
    private const int FreeModeDays = 30;    // "no licence needed" is believed this long without a newer answer
    public static readonly int[] ReminderDays = [7, 3, 1];  // trial days left at which the tray says so, once each

    public const string BuyUrl = "https://dayvu.app/buy/?utm_source=app&utm_campaign=trial";
    private const string Endpoint = "https://t.dayvu.app/license/check.php";
    private const string MarkerKey = @"Software\Dayvu";  // HKCU: survives an uninstall (the uninstaller removes only its HKLM key)
    private const string DayFormat = "yyyy-MM-dd";

    // the server signs with the matching private key (ECDSA P-256), which exists only there
    private const string PublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEOEhhVIuBGa0w3dmd1hp4PSQbwbU2zHG5Tni/muTYNN4H1mod0hkfoivOpUpvVDSkYNGA1EUtV87ETES5fomg6A==";

    private static readonly HttpClient Http = CreateClient();

    public static bool Active { get; } = Released || ReadMarkerInt("LicensingPreview") == 1;

    /// <summary>This PC, as the server knows it: a one-way hash, never the machine ID itself.</summary>
    public static string Machine { get; } = MachineHash();

    /// <summary>The server's answer about this PC.</summary>
    internal sealed record Answer(string Machine, DateTime Now, bool Free, DateTime TrialStart, DateTime TrialEnd, KeyState? Key);

    /// <param name="Status">active | ended | invalid | limit (in use on too many PCs) | released (good, not in use here).</param>
    internal sealed record KeyState(string Status, string? Plan, DateTime? Until, string KeyHashStart);

    /// <summary>Remember when the trial started on this PC, in settings and in the registry (the earlier one wins).</summary>
    public static void Init(AppSettings s)
    {
        if (!Active)
            return;
        var known = new[] { ParseDay(s.TrialStartDay), ParseDay(ReadMarkerString("TrialStart")) }.Where(d => d is not null).ToList();
        var start = known.Count > 0 ? known.Min()!.Value : DateTime.UtcNow.Date;
        StoreTrialStart(s, start);
    }

    /// <summary>Where this PC stands right now, from the last signed answer and the clock.</summary>
    public static LicenseStatus Status(AppSettings s)
    {
        if (!Active)
            return new LicenseStatus(LicenseKind.NotNeeded);
        var now = DateTime.UtcNow;
        // the clock never counts backwards: setting the date back does not extend a trial
        if (ParseStamp(s.LicenseClockUtc) is { } seen && seen > now)
            now = seen;
        return Evaluate(ReadAnswer(s.LicenseAnswer, s.LicenseAnswerSig, Machine), s.LicenseKey,
            ParseDay(s.TrialStartDay) ?? now.Date, now);
    }

    /// <summary>Remember the latest time this PC has seen (called now and then while Dayvu runs).</summary>
    public static void NoteClock(AppSettings s)
    {
        if (!Active)
            return;
        var now = DateTime.UtcNow;
        if (ParseStamp(s.LicenseClockUtc) is { } seen && seen >= now.AddMinutes(-30))
            return;  // ahead of the clock, or noted recently
        s.LicenseClockUtc = now.ToString("o", CultureInfo.InvariantCulture);
        s.Save();
    }

    /// <summary>The rules, apart from where the facts come from.</summary>
    internal static LicenseStatus Evaluate(Answer? answer, string? key, DateTime localTrialStart, DateTime nowUtc)
    {
        double age = answer is null ? double.MaxValue : (nowUtc - answer.Now).TotalDays;
        if (answer is { Free: true } && age <= FreeModeDays)
            return new LicenseStatus(LicenseKind.NotNeeded);

        bool stale = false;
        if (!string.IsNullOrEmpty(key) && answer?.Key is { Status: "active" } k && k.KeyHashStart == KeyHashStart(key))
        {
            // a lifetime licence needs no further checks; the others are re-checked daily
            if (k.Plan == "lifetime" || age <= GraceDays)
                return new LicenseStatus(LicenseKind.Licensed, Plan: k.Plan, Until: k.Until);
            stale = true;
        }

        var end = answer?.TrialEnd ?? localTrialStart.AddDays(TrialDays);
        int left = (int)Math.Ceiling((end - nowUtc).TotalDays);
        return left > 0
            ? new LicenseStatus(LicenseKind.Trial, TrialDaysLeft: Math.Min(left, TrialDays))
            : new LicenseStatus(LicenseKind.Locked, Unchecked: stale);
    }

    /// <summary>
    /// The reminder to show now, if any: the number of days left, once the trial is down to one
    /// of <see cref="ReminderDays"/> and that step has not been announced yet. Marks it shown.
    /// </summary>
    public static int? DueReminder(AppSettings s, LicenseStatus status)
    {
        if (status.Kind != LicenseKind.Trial)
            return null;
        // the tightest step reached; an earlier, wider one that was missed is not shown after it
        int? step = ReminderDays.Where(d => status.TrialDaysLeft <= d).Select(d => (int?)d).Min();
        if (step is null || s.TrialRemindersShown.Any(d => d <= step))
            return null;
        s.TrialRemindersShown.Add(step.Value);
        s.Save();
        return status.TrialDaysLeft;
    }

    /// <summary>Ask the server for today's answer. False = no answer (offline, blocked): the last one stays.</summary>
    public static Task<bool> RefreshAsync(AppSettings s) => AskAsync(s, s.LicenseKey, null);

    /// <summary>Start using <paramref name="key"/> on this PC. Returns null on success, or what to tell the user.</summary>
    public static async Task<string?> ActivateAsync(AppSettings s, string key)
    {
        key = key.Trim();
        if (key.Length < 8 || key.Length > 128 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            return "That doesn't look like a licence key. Copy it from the email you got after buying.";
        if (!await AskAsync(s, key, "activate"))
            return "Couldn't reach the licence server. Check your internet connection and try again.";
        var state = ReadAnswer(s.LicenseAnswer, s.LicenseAnswerSig, Machine)?.Key;
        switch (state?.Status)
        {
            case "active":
                s.LicenseKey = key;
                s.Save();
                return null;
            case "limit":
                return "This key is already in use on another PC. Remove it there first (Settings, \"Remove from this PC\").";
            case "ended":
                return "This licence has ended. Renew it, then enter the key again.";
            default:
                return "That key isn't valid. Copy it from the email you got after buying.";
        }
    }

    /// <summary>Stop using the key on this PC, so it can be used on another one.</summary>
    public static async Task<bool> ReleaseAsync(AppSettings s)
    {
        if (string.IsNullOrEmpty(s.LicenseKey))
            return true;
        if (!await AskAsync(s, s.LicenseKey, "release"))
            return false;
        s.LicenseKey = null;
        s.Save();
        return true;
    }

    // ---------------- details ----------------

    private static async Task<bool> AskAsync(AppSettings s, string? key, string? act)
    {
        if (!Active)
            return false;
        try
        {
            var body = new Dictionary<string, object?> { ["m"] = Machine, ["v"] = UpdateChecker.Current.ToString() };
            if (!string.IsNullOrEmpty(key))
                body["key"] = key;
            if (act is not null)
                body["act"] = act;
            using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var resp = await Http.PostAsync(Endpoint, content).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return false;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
            string? t = Str(doc.RootElement, "t"), sig = Str(doc.RootElement, "s");
            if (ReadAnswer(t, sig, Machine) is not { } answer)
                return false;  // not signed by the server, or about another PC
            s.LicenseAnswer = t;
            s.LicenseAnswerSig = sig;
            s.LicenseClockUtc = answer.Now.ToString("o", CultureInfo.InvariantCulture);  // the server's clock is the reference
            StoreTrialStart(s, answer.TrialStart);
            return true;
        }
        catch
        {
            return false;  // offline, blocked by a firewall, server down: never bother the user
        }
    }

    /// <summary>The answer in a stored or received reply, or null when it isn't signed by the server or isn't about this PC.</summary>
    internal static Answer? ReadAnswer(string? payload, string? signature, string machine)
    {
        if (string.IsNullOrEmpty(payload) || string.IsNullOrEmpty(signature))
            return null;
        try
        {
            byte[] json = Convert.FromBase64String(payload);
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
            if (!ecdsa.VerifyData(json, Convert.FromBase64String(signature), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
                return null;
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (Str(r, "m") != machine || !r.TryGetProperty("now", out var n) || !n.TryGetInt64(out long unix)
                || ParseDay(Str(r, "trial_start")) is not { } start || ParseDay(Str(r, "trial_end")) is not { } end)
                return null;
            KeyState? key = null;
            if (r.TryGetProperty("lic", out var l) && l.ValueKind == JsonValueKind.Object && Str(l, "status") is { } status)
                key = new KeyState(status, Str(l, "plan"), ParseDay(Str(l, "until")), Str(l, "kh") ?? "");
            return new Answer(machine, DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime, Str(r, "mode") == "free", start, end, key);
        }
        catch
        {
            return null;
        }
    }

    internal static string KeyHashStart(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant()[..16];

    private static void StoreTrialStart(AppSettings s, DateTime day)
    {
        string text = day.ToString(DayFormat, CultureInfo.InvariantCulture);
        if (s.TrialStartDay != text)
        {
            s.TrialStartDay = text;
            s.Save();
        }
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(MarkerKey);
            if (key.GetValue("TrialStart") as string != text)
                key.SetValue("TrialStart", text);
        }
        catch { /* registry not writable: settings.json still has it */ }
    }

    // Windows makes MachineGuid once per installation of Windows. Hashed with a fixed prefix,
    // so the value sent is of no use to anyone else and cannot be turned back into the ID.
    private static string MachineHash()
    {
        string? id = null;
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            id = key?.GetValue("MachineGuid") as string;
        }
        catch { /* unreadable: fall back below */ }
        if (string.IsNullOrWhiteSpace(id))
        {
            // no machine ID to read: a random one kept in the registry stands in for it
            id = ReadMarkerString("Machine");
            if (string.IsNullOrWhiteSpace(id))
            {
                id = Guid.NewGuid().ToString("N");
                try
                {
                    using var key = Registry.CurrentUser.CreateSubKey(MarkerKey);
                    key.SetValue("Machine", id);
                }
                catch { /* then it lasts only for this run */ }
            }
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("dayvu-trial-v1|" + id))).ToLowerInvariant();
    }

    private static string? ReadMarkerString(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(MarkerKey);
            return key?.GetValue(name) as string;
        }
        catch { return null; }
    }

    private static int? ReadMarkerInt(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(MarkerKey);
            return key?.GetValue(name) as int?;
        }
        catch { return null; }
    }

    private static DateTime? ParseDay(string? day) =>
        DateTime.TryParseExact(day, DayFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d : null;

    private static DateTime? ParseStamp(string? stamp) =>
        DateTime.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToUniversalTime() : null;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static HttpClient CreateClient()
    {
        // system proxy plus the user's Windows credentials for proxies that ask, as in Telemetry.cs
        var handler = new HttpClientHandler { DefaultProxyCredentials = CredentialCache.DefaultCredentials };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 16 * 1024 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Dayvu/" + UpdateChecker.Current);
        return http;
    }
}
