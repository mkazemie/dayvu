// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace CalendarWidget;

/// <summary>
/// The one-click update: downloads the new version's installer from Dayvu's own release
/// page, makes sure it is really ours, and starts it. Windows then asks the usual "allow
/// this app to make changes?" question, the installer replaces the files and starts Dayvu
/// again (the /DAYVUUPDATE switch, see installer/CalendarWidget.iss).
///
/// The file is run with administrator rights, so nothing about it is taken on trust:
/// - the address is built here from the version number, never read from an answer;
/// - Windows must find its signature valid (the file is exactly what was signed);
/// - it must be signed by Dayvu's publisher: the name AND the identity number Microsoft's
///   signing service puts in every certificate it issues to that verified person. The
///   certificates themselves last three days, so neither one of them nor its thumbprint
///   can be compared; the identity number stays the same;
/// - it must be the version that was offered (an older signed installer is refused);
/// - the file stays open, closed to writing, from the check until Dayvu ends, so it cannot
///   be swapped between the check and the start.
/// Anything that fails here ends with the download page in the browser instead.
/// </summary>
public static class UpdateInstaller
{
    private const string SignerName = "Mahdi Kazemiesfahani";
    // Azure Artifact Signing's lasting identity for this publisher (an "enhanced key usage"
    // entry under 1.3.6.1.4.1.311.97). It changes only if the signing identity is validated
    // anew (another account or name); then this constant must follow, in the release BEFORE
    // the first one signed with the new identity.
    private const string SignerIdentity = "1.3.6.1.4.1.311.97.816174317.979103057.15552654.352179751";
    private const long MaxBytes = 400L * 1024 * 1024;  // the installer is about 50 MB; never read more than this
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(45);

    // quiet install with only a progress window; errors still show. /DAYVUUPDATE=1 tells the
    // installer to start Dayvu again afterwards and to leave the statistics choice alone
    private const string InstallerArguments = "/SILENT /NORESTART /DAYVUUPDATE=1";

    private static FileStream? held;  // the checked installer, kept open so nobody can change it

    private static string Folder => Path.Combine(AppSettings.DataFolder, "update");

    internal static string InstallerUrl(Version version) =>
        $"{UpdateChecker.RepoUrl}/releases/download/v{version}/DayvuSetup-{version}.exe";

    public enum Started { Yes, Declined, Failed }

    /// <summary>
    /// The checked installer for that version, downloaded unless a good copy is already
    /// there; null when it could not be downloaded or is not ours. Reports 0–100.
    /// </summary>
    public static async Task<string?> PrepareAsync(Version version, IProgress<int>? progress, CancellationToken cancel)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            string file = Path.Combine(Folder, $"DayvuSetup-{version}.exe");
            Release();
            foreach (var other in Directory.GetFiles(Folder))  // older downloads and unfinished ones
            {
                if (!string.Equals(other, file, StringComparison.OrdinalIgnoreCase))
                    TryDelete(other);
            }

            if (File.Exists(file) && await HoldAndCheckAsync(file, version))
                return file;
            TryDelete(file);

            string part = file + ".part";
            await DownloadAsync(InstallerUrl(version), part, progress, cancel);
            File.Move(part, file, overwrite: true);
            if (await HoldAndCheckAsync(file, version))
                return file;
            TryDelete(file);
            return null;
        }
        catch
        {
            Release();
            return null;  // offline, blocked, disk full, cancelled: the caller falls back to the download page
        }
    }

    /// <summary>
    /// Start the installer PrepareAsync returned. Declined = the user said no to Windows'
    /// question. The installer may still ask that question itself after it has started (its
    /// first part runs without administrator rights): running tells when it has ended, which
    /// with Dayvu still alive means nothing was installed.
    /// </summary>
    public static Started Launch(string file, out Process? running)
    {
        running = null;
        try
        {
            // through the shell, so Windows asks for administrator rights (the installer needs them)
            running = Process.Start(new ProcessStartInfo(file, InstallerArguments) { UseShellExecute = true });
            return Started.Yes;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)  // ERROR_CANCELLED
        {
            return Started.Declined;
        }
        catch
        {
            return Started.Failed;
        }
    }

    /// <summary>Remove downloaded installers (after an update, or when nothing newer is on offer).</summary>
    public static void CleanUp()
    {
        try
        {
            Release();
            if (Directory.Exists(Folder))
                Directory.Delete(Folder, recursive: true);
        }
        catch { /* still in use by the installer that just ran: the next daily check tries again */ }
    }

    private static async Task DownloadAsync(string url, string target, IProgress<int>? progress, CancellationToken cancel)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };  // a slow line is fine; a stalled one is caught below
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Dayvu/" + UpdateChecker.Current);
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stall.CancelAfter(StallTimeout);
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token);
        response.EnsureSuccessStatusCode();
        long? total = response.Content.Headers.ContentLength;
        if (total > MaxBytes)
            throw new InvalidDataException("too large");

        await using var input = await response.Content.ReadAsStreamAsync(stall.Token);
        await using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
        var buffer = new byte[128 * 1024];
        long done = 0;
        int lastPercent = -1;
        while (true)
        {
            stall.CancelAfter(StallTimeout);
            int n = await input.ReadAsync(buffer, stall.Token);
            if (n == 0)
                break;
            done += n;
            if (done > MaxBytes)
                throw new InvalidDataException("too large");
            await output.WriteAsync(buffer.AsMemory(0, n), stall.Token);
            if (total > 0)
            {
                int percent = (int)(done * 100 / total.Value);
                if (percent != lastPercent)
                    progress?.Report(lastPercent = percent);
            }
        }
        if (total is { } expected && done != expected)
            throw new InvalidDataException("incomplete");
    }

    // open the file closed to writing FIRST, then check it: what was checked is what runs
    private static async Task<bool> HoldAndCheckAsync(string file, Version version)
    {
        Release();
        var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        bool ours;
        try { ours = await Task.Run(() => IsOurInstaller(file, version)); }
        catch { ours = false; }
        if (ours)
            held = stream;
        else
            stream.Dispose();
        return ours;
    }

    /// <summary>True when the file is Dayvu's installer for exactly that version, validly signed by its publisher.</summary>
    internal static bool IsOurInstaller(string file, Version version)
    {
        if (!NativeTrust.SignatureIsValid(file))
            return false;
#pragma warning disable SYSLIB0057  // the simple way to read a signed file's certificate; validity is Windows' call above
        using var signer = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
        if (signer.GetNameInfo(X509NameType.SimpleName, false) != SignerName)
            return false;
        bool identity = signer.Extensions.OfType<X509EnhancedKeyUsageExtension>()
            .SelectMany(e => e.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>())
            .Any(oid => oid.Value == SignerIdentity);
        if (!identity)
            return false;
        // Inno Setup writes the app version into the installer's version details
        string? product = FileVersionInfo.GetVersionInfo(file).ProductVersion?.Trim();
        return Version.TryParse(product, out var built) && built == version;
    }

    private static void Release()
    {
        held?.Dispose();
        held = null;
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); } catch { /* in use or gone */ }
    }

    /// <summary>Windows' own check of a file's signature (what Explorer's "Digital Signatures" tab reports).</summary>
    private static class NativeTrust
    {
        private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        private const uint WTD_UI_NONE = 2, WTD_REVOKE_WHOLECHAIN = 1, WTD_CHOICE_FILE = 1;
        private const uint WTD_STATEACTION_VERIFY = 1, WTD_STATEACTION_CLOSE = 2;
        private const uint WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT = 0x80;

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public IntPtr pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern int WinVerifyTrust(IntPtr hwnd, in Guid action, ref WINTRUST_DATA data);

        public static bool SignatureIsValid(string file)
        {
            IntPtr path = Marshal.StringToCoTaskMemUni(file);
            IntPtr info = Marshal.AllocCoTaskMem(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            try
            {
                Marshal.StructureToPtr(new WINTRUST_FILE_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                    pcwszFilePath = path,
                }, info, false);
                var data = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                    dwUIChoice = WTD_UI_NONE,
                    fdwRevocationChecks = WTD_REVOKE_WHOLECHAIN,
                    dwUnionChoice = WTD_CHOICE_FILE,
                    pFile = info,
                    dwStateAction = WTD_STATEACTION_VERIFY,
                    dwProvFlags = WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT,
                };
                int result = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data);
                data.dwStateAction = WTD_STATEACTION_CLOSE;
                WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data);
                return result == 0;
            }
            finally
            {
                Marshal.FreeCoTaskMem(info);
                Marshal.FreeCoTaskMem(path);
            }
        }
    }
}
