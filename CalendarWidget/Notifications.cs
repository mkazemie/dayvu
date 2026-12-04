// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace CalendarWidget;

/// <summary>A button on a notification. KeepOpen: the notification stays where it is after the click, to be replaced by what comes next.</summary>
internal sealed record ToastButton(string Text, string Argument, bool KeepOpen = false)
{
    /// <summary>A button that only closes the notification: Dayvu is not told.</summary>
    public static ToastButton Dismiss(string text) => new(text, "");
}

/// <summary>A progress bar in a notification: what is happening and how far it is (null = no number yet, the bar just moves).</summary>
internal sealed record ToastProgress(string Status, int? Percent);

/// <summary>
/// Windows notifications with buttons, a progress bar and Dayvu's logo. Unlike the old tray
/// balloons they stay in the notification centre and a click there still works later, also
/// when Dayvu was closed in between (Windows then starts it).
///
/// For that Windows needs to know the app: a name and logo under an app ID, and the address
/// of a small COM class it calls when a notification or one of its buttons is clicked. Both
/// are written to the signed-in user's registry at every start (the app is installed for all
/// users, each gets the entries on first run). The uninstaller removes the class and leaves
/// the name (installer/CalendarWidget.iss says why). Nothing here is sent anywhere.
///
/// Windows reads an app's name once, when it first sees the app ID, and again at sign-in:
/// never change AppId or expect a new DisplayName to show before the next sign-in.
///
/// Every call answers false when a notification could not be shown this way (Windows 10
/// before 1809, or Windows refused): MainForm then falls back to the tray balloon.
/// </summary>
internal static class Toasts
{
#if DEBUG
    // a build from source has its own identity, so it never redirects the installed copy's clicks
    public const string AppId = "Dayvu.CalendarWidget.Dev";
    private const string DisplayName = "Dayvu (dev)";
    private static readonly Guid ActivatorId = new("63ff433e-3ee9-4c34-82d4-25dc4eedf4a6");
#else
    public const string AppId = "Dayvu.CalendarWidget";
    private const string DisplayName = "Dayvu";
    private static readonly Guid ActivatorId = new("4e010a8e-b6bd-4ea3-8693-d522e8f4d5e8");
#endif
    private const string Group = "dayvu";
    /// <summary>What Windows adds to the command line when it starts Dayvu for a click.</summary>
    public const string ActivatedArgument = "-ToastActivated";

    private static bool ready;
    private static uint cookie;
    private static Factory? factory;             // kept alive for as long as it is registered
    private static SynchronizationContext? ui;
    private static Action<string>? clicked;
    private static ToastNotifier? notifier;
    private static uint sequence;

    private static string LogoFile => Path.Combine(AppContext.BaseDirectory, "app.png");

    /// <summary>
    /// Call once at start, on the UI thread. onClick gets the argument of the notification or
    /// button that was clicked, on the UI thread.
    /// </summary>
    public static void Init(Action<string> onClick)
    {
        if (ready || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            return;
        try
        {
            ui = SynchronizationContext.Current;
            clicked = onClick;
            Register();
            factory = new Factory();
            // without this a click could not reach us: balloons are the better choice then
            ready = CoRegisterClassObject(ActivatorId, factory, CLSCTX_LOCAL_SERVER, REGCLS_MULTIPLEUSE, out cookie) >= 0;
        }
        catch
        {
            ready = false;
        }
    }

    /// <summary>Stop taking clicks (Dayvu is closing). Notifications already shown stay.</summary>
    public static void Shutdown()
    {
        if (!ready)
            return;
        ready = false;
        try { CoRevokeClassObject(cookie); } catch { /* closing anyway */ }
    }

    /// <summary>
    /// Show a notification, replacing the one with the same tag where it is. click = the
    /// argument for a click on the notification itself ("" = nothing). sticky = stays on
    /// screen until the user answers it (Windows asks for at least one button for that).
    /// </summary>
    public static bool Show(string tag, string title, string? text = null, string click = "", bool sticky = false,
        ToastButton[]? buttons = null, ToastProgress? progress = null)
    {
        if (!ready)
            return false;
        try
        {
            var xml = new XmlDocument();
            xml.LoadXml(Build(title, text, click, sticky, buttons ?? [], progress is not null));
            var toast = new ToastNotification(xml) { Tag = tag, Group = Group };
            if (progress is not null)
                toast.Data = Data(progress);
            notifier ??= ToastNotificationManager.CreateToastNotifier(AppId);
            notifier.Show(toast);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Move the progress bar of a notification shown with one. False when it is gone (closed by the user).</summary>
    public static bool SetProgress(string tag, ToastProgress progress)
    {
        if (!ready || notifier is null)
            return false;
        try { return notifier.Update(Data(progress), tag, Group) == NotificationUpdateResult.Succeeded; }
        catch { return false; }
    }

    /// <summary>Take a notification away, from the screen and from the notification centre.</summary>
    public static void Remove(string tag)
    {
        if (!ready)
            return;
        try { ToastNotificationManager.History.Remove(tag, Group, AppId); }
        catch { /* not there */ }
    }

    // ---------------- what a notification looks like ----------------

    private static string Build(string title, string? text, string click, bool sticky, ToastButton[] buttons, bool progress)
    {
        var xml = new StringBuilder();
        xml.Append($"<toast launch=\"{Esc(click)}\"");
        if (sticky && buttons.Length > 0)
            xml.Append(" scenario=\"reminder\"");
        else if (progress)
            xml.Append(" duration=\"long\"");  // a download takes a moment: stay up for it
        xml.Append("><visual><binding template=\"ToastGeneric\">");
        if (File.Exists(LogoFile))
            xml.Append($"<image placement=\"appLogoOverride\" src=\"{Esc(new Uri(LogoFile).AbsoluteUri)}\"/>");
        xml.Append($"<text>{Esc(title)}</text>");
        if (!string.IsNullOrEmpty(text))
            xml.Append($"<text>{Esc(text)}</text>");
        if (progress)  // the values in braces are filled from the notification's data, so they can change later
            xml.Append("<progress value=\"{value}\" valueStringOverride=\"{valueText}\" status=\"{status}\"/>");
        xml.Append("</binding></visual>");
        if (buttons.Length > 0)
        {
            xml.Append("<actions>");
            foreach (var button in buttons)
            {
                if (button.Argument.Length == 0)
                    xml.Append($"<action content=\"{Esc(button.Text)}\" arguments=\"dismiss\" activationType=\"system\"/>");
                else
                    xml.Append($"<action content=\"{Esc(button.Text)}\" arguments=\"{Esc(button.Argument)}\" activationType=\"background\""
                        + (button.KeepOpen ? " afterActivationBehavior=\"pendingUpdate\"" : "") + "/>");
            }
            xml.Append("</actions>");
        }
        xml.Append("</toast>");
        return xml.ToString();
    }

    private static NotificationData Data(ToastProgress progress)
    {
        var data = new NotificationData { SequenceNumber = ++sequence };
        data.Values["status"] = progress.Status;
        data.Values["value"] = progress.Percent is { } percent
            ? (Math.Clamp(percent, 0, 100) / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
            : "indeterminate";
        data.Values["valueText"] = progress.Percent is { } shown ? shown + "%" : " ";
        return data;
    }

    private static string Esc(string text) => SecurityElement.Escape(text) ?? "";

    // ---------------- telling Windows who we are ----------------

    private static void Register()
    {
        using (var app = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppId}"))
        {
            app.SetValue("DisplayName", DisplayName);
            if (File.Exists(LogoFile))
                app.SetValue("IconUri", LogoFile);
            app.SetValue("CustomActivator", ActivatorId.ToString("B"));
        }
        using var server = Registry.CurrentUser.CreateSubKey($@"Software\Classes\CLSID\{ActivatorId:B}\LocalServer32");
        server.SetValue("", $"\"{Application.ExecutablePath}\" {ActivatedArgument}");
    }

    // ---------------- the class Windows calls on a click ----------------

    private const uint CLSCTX_LOCAL_SERVER = 4, REGCLS_MULTIPLEUSE = 1;
    private const int CLASS_E_NOAGGREGATION = unchecked((int)0x80040110);

    [DllImport("ole32.dll")]
    private static extern int CoRegisterClassObject(in Guid clsid, [MarshalAs(UnmanagedType.IUnknown)] object factory,
        uint context, uint flags, out uint cookie);

    [DllImport("ole32.dll")]
    private static extern int CoRevokeClassObject(uint cookie);

    [ComImport, Guid("53E31837-6600-4A81-9395-75CFFE746F94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INotificationActivationCallback
    {
        void Activate([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
            [MarshalAs(UnmanagedType.LPWStr)] string? invokedArgs, IntPtr data, uint count);
    }

    [ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IClassFactory
    {
        [PreserveSig] int CreateInstance(IntPtr outer, in Guid iid, out IntPtr instance);
        [PreserveSig] int LockServer([MarshalAs(UnmanagedType.Bool)] bool locked);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Activator : INotificationActivationCallback
    {
        public void Activate(string appUserModelId, string? invokedArgs, IntPtr data, uint count)
        {
            // answer Windows at once and do the work afterwards, on the UI thread
            string argument = invokedArgs ?? "";
            if (argument.Length == 0 || clicked is not { } handler)
                return;
            if (ui is { } context)
                context.Post(_ => handler(argument), null);
            else
                handler(argument);
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Factory : IClassFactory
    {
        public int CreateInstance(IntPtr outer, in Guid iid, out IntPtr instance)
        {
            instance = IntPtr.Zero;
            if (outer != IntPtr.Zero)
                return CLASS_E_NOAGGREGATION;
            IntPtr unknown = Marshal.GetIUnknownForObject(new Activator());
            try { return Marshal.QueryInterface(unknown, in iid, out instance); }
            finally { Marshal.Release(unknown); }
        }

        public int LockServer(bool locked) => 0;
    }
}
