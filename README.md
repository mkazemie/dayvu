<div align="center">

<img src="assets/logo.svg" width="88" alt="Calendar Widget logo"/>

# Dayvu: desktop widget for Google Calendar

> Formerly **Google Calendar Desktop Widget**. Same app, new name; updating keeps your settings and sign-in.

**Your Google Calendar, living on your desktop.**
Transparent. Click-through. Always up to date. Never in the way.

🌐 **[Website](https://dayvu.app/)** · 📥 **[Download](https://github.com/mkazemie/dayvu/releases/download/v1.8.1/DayvuSetup-1.8.1.exe)**

<img src="assets/hero.jpg" width="100%" alt="Dayvu on a Windows 11 desktop: Google Calendar's week view fills the whole screen as the wallpaper, with the desktop icons on top of it and a soft dark shadow behind them"/>

</div>

## Your schedule, always one glance away

Stop alt-tabbing to check what's next. Dayvu makes the **real Google Calendar** your desktop: tucked **behind your desktop icons** as a live wallpaper, or as a see-through widget on top of them. Either way it sits beneath all your windows and is invisible to your mouse — you click, drag and work right *through* it, like it's part of the background.

And because it's the live Google Calendar — not a copy — **it updates in real time**. Add an event from your phone, accept an invite on your laptop, and watch it appear on your desktop seconds later.

## ✨ Why you'll love it

- 🪟 **Truly click-through** — clicks, drags, even *right-clicks* land on whatever is behind it: desktop icons, files, the wallpaper menu. Zero interference.
- 🔄 **Live, not a snapshot** — it *is* Google Calendar, synced across all your devices in real time.
- ✏️ **Edit in place** — one click on the title bar makes it a normal window: add events, drag meetings around, then toggle back.
- 🖼️ **Live-wallpaper mode** — tuck the calendar *behind your desktop icons*; the icons sit on top of your schedule and stay clickable.
- 🌫️ **Edge shadows** — soft dark fades on the calendar's left and right edges keep desktop icons readable, even over a busy week.
- 🌗 **Matches your calendar** — light or dark, the title bar and window frame follow Google Calendar's own theme automatically.
- 👻 **As subtle as you want** — transparency from 0 to 95 %, so it melts into your wallpaper. Every change previews live.
- 📌 **Stays in the background** — pinned to the bottom and still there when you press **Win+D**; it never pops over your work, never steals focus, never interrupts a game or a full-screen video.
- 🖥️ **Feels native** — snap it, maximize it, drag it between monitors like any Windows 11 app, or lock it in place. Sharp at every display scale.
- 🚀 **Set and forget** — starts with Windows, remembers your sign-in, and every switch is in its tray menu (it can even show today's date as the tray icon).

## 🖱️ One button, two modes

In widget mode your clicks — even right-clicks — go straight through the calendar to the desktop. The title-bar mouse button **stays clickable**: one click gives you a normal window to add or edit events, one more puts it back. (Shown here at 27 % transparency, so you can see the desktop underneath.)

<div align="center">
<img src="assets/modes.jpg" width="100%" alt="The calendar switched to a normal, editable window with one click on the title-bar mouse button."/>
</div>

## 📌 Never in the way, always within reach

Apps open on top of it as usual. **Win+D** hides your windows but keeps your calendar. Point at a screen corner for its buttons, and reach every switch from the tray icon — even hiding the title bar.

<div align="center">
<img src="assets/background.jpg" width="100%" alt="After Win+D, every window is hidden but Google Calendar stays on the desktop under the icons."/>
</div>

## 🖼️ Make it your live wallpaper

Turn on **Sit behind desktop icons** and, in widget mode, the calendar slides under your desktop icons — just like a wallpaper. Add **edge shadows** and the icon labels stay crisp on top of your schedule. The title-bar buttons stay above the icons, so editing is still one click away.

<div align="center">
<img src="assets/wallpaper.jpg" width="100%" alt="Google Calendar fills the desktop under the icons; in Settings the left edge shadow is turned up and a dark fade appears behind the icons."/>
</div>

## 🌗 Light or dark — it matches your calendar

Switch Google Calendar to dark mode in its own settings (gear icon) and the widget's title bar, window frame and hover panel follow within a second. Nothing to set up in the widget.

<div align="center">
<img src="assets/theme.jpg" width="100%" alt="The same screen split in two: on the left Google Calendar's light theme with a light title bar, on the right its dark theme with a dark title bar."/>
</div>

## 📐 Full screen or just a corner

Snap it, maximize it, resize it from any edge, or move it to another monitor; it stays sharp at every display scale. Found the right spot? **Lock it in place** from Settings or the tray.

<div align="center">
<img src="assets/size.jpg" width="100%" alt="Dayvu as a normal window in the middle of the desktop, about half the screen wide."/>
</div>

## 🎛️ A tiny control panel runs everything

Transparency, live-wallpaper mode, edge shadows, the title bar, Win+D, the position lock, the hover panel, today's date in the tray icon, start with Windows, sign-in and sign-out. Changes preview live, and every switch is in the tray menu too.

<div align="center">
<img src="assets/settings.jpg" width="100%" alt="The Dayvu settings window with its Look, Behaviour, Tray and hover panel, and General sections, next to the tray menu with the same switches."/>
</div>

## 📥 Get it

1. **[Download the latest installer](https://github.com/mkazemie/dayvu/releases/download/v1.8.1/DayvuSetup-1.8.1.exe)** (about 50 MB, everything included) and run it.
2. **Sign in** to your Google account on first launch.
3. Hit the **mouse button** in the title bar — your calendar fades into the desktop. Done.

> Works on Windows 11 and Windows 10. Free to try for 30 days, then it needs a [licence](https://dayvu.app/buy/). See what changed in each version in the [release notes](https://github.com/mkazemie/dayvu/releases).

## 🔒 Your data

- **Your calendar stays between your PC and Google.** Dayvu shows the real calendar.google.com in its own window; your events never pass through any other server, and your sign-in stays in the app's private browser profile on your PC.
- **Anonymous usage statistics, which you can switch off.** Once a day the app sends a random install ID, the app and Windows version, your region setting, how Dayvu is set up, and the type of any error, to Dayvu's own server (`t.dayvu.app`). Never calendar content or account details; IP addresses aren't stored. Untick it in the installer or switch it off in Settings (switching off sends one last anonymous "off" signal, then nothing). Exactly what's sent: [`Telemetry.cs`](CalendarWidget/Telemetry.cs); what's stored: [`server/telemetry`](server/telemetry).
- **A daily trial and licence check.** Once a day the app sends a one-way hash of the PC's Windows machine ID, the app version and, once you entered one, your licence key to Dayvu's own server (`t.dayvu.app/license`), so that reinstalling doesn't restart the trial and a key works on one PC. It is separate from the statistics (it carries no install ID) and has no off switch, because the trial can't be counted without it. Exactly what's sent: [`Licensing.cs`](CalendarWidget/Licensing.cs); what's stored: [`server/licensing`](server/licensing).
- **A daily update check and occasional news.** The app asks GitHub once a day whether a newer version is out. When you click update, the app downloads the new installer from GitHub and checks its signature before running it. After the first two weeks it also reads a small news file from dayvu.app, at most one message a month ([`News.cs`](CalendarWidget/News.cs)); switch it off in Settings. Neither request carries anything about you.
- **For IT admins:** registry policy `HKLM\Software\Policies\Dayvu`, DWORD `DisableTelemetry` = `1` turns statistics off on every PC (nothing is sent at all), and Windows' own diagnostic-data policy at 0 ("Security") is honoured too. `DisableUpdateCheck` = `1` stops the daily update check and the news; `DisableNews` = `1` stops only the news. Silent install without statistics: `DayvuSetup-X.Y.Z.exe /VERYSILENT /MERGETASKS="!usagestats"`.

## 💳 Pricing

Dayvu is free to try for 30 days, with everything included and no card needed. After that it needs a licence: $2.99 a month, $19.99 a year, or $49 once.

<div align="center">

**[See the licences](https://dayvu.app/buy/)** · [Terms](https://dayvu.app/terms/)

</div>

## License & commercial use

© 2026 Mahdi Kazemiesfahani.

Dayvu's source code is public under the **[PolyForm Shield License 1.0.0](LICENSE)**. You may read the code, use it, change it and share it, as long as you don't offer a product that competes with Dayvu. The installer from dayvu.app is a 30-day trial that then needs a licence key ([terms](https://dayvu.app/terms/)).

Required Notice: Copyright (C) 2026 Mahdi Kazemiesfahani (https://dayvu.app)

Versions up to and including 1.7.0 were released under the GNU AGPL-3.0 and stay available under it (see the [`v1.7.0` tag](https://github.com/mkazemie/dayvu/tree/v1.7.0)).

**Want to use the code in a product of your own?** That needs a separate commercial license. To discuss it, reach out:

📧 **Mahdi Kazemiesfahani — [m.kazemi.esfahani@gmail.com](mailto:m.kazemi.esfahani@gmail.com)**

*This is an unofficial, independent project — not affiliated with or endorsed by Google. Google Calendar is a trademark of Google LLC.*
