; Inno Setup script for Dayvu, a desktop widget for Google Calendar.
; Internal names (exe, install folder, AppId, data folder) keep "CalendarWidget" so
; upgrades from the "Google Calendar Desktop Widget" era keep settings and sign-in.
; Ships a self-contained build (.NET 8 bundled, no separate runtime install: fast and
; reliable first installs). Only the WebView2 runtime is downloaded during setup, and
; only when missing (it is built into Windows 11 and most Windows 10 PCs).

#define MyAppName "Dayvu"
#define MyAppVersion "1.9.0"
#define MyAppExeName "CalendarWidget.exe"

[Setup]
AppId={{7B2E9C41-5A83-4F1D-9E6B-D3C8A0F47E21}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
DefaultDirName={autopf}\CalendarWidget
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
; a fresh group named after the new app name, not the one remembered from older installs
UsePreviousGroup=no
OutputDir=Output
OutputBaseFilename=DayvuSetup-{#MyAppVersion}
AppPublisher=Mahdi Kazemiesfahani
AppPublisherURL=https://dayvu.app/
AppSupportURL=https://github.com/mkazemie/dayvu/issues
Compression=lzma2/ultra64
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible
; admin rights: the runtime installers are machine-wide anyway
PrivilegesRequired=admin
UninstallDisplayIcon={app}\{#MyAppExeName}
SetupIconFile=..\CalendarWidget\app.ico
WizardStyle=modern
; signed with Azure Artifact Signing; the "azsign" tool is defined by build.ps1 (ISCC /Sazsign=...)
SignTool=azsign
SignedUninstaller=yes

[Tasks]
; checked by default; IT can skip it with /MERGETASKS="!usagestats" or the DisableTelemetry policy.
; One calm line and no heading: a long explanation under "Privacy:" read like a warning (about
; 4 in 10 installs unticked it). The details are in Settings and on the website.
Name: "usagestats"; Description: "Help improve Dayvu with anonymous usage statistics"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Registry]
; the app reads the checkbox from here (Telemetry.cs); a new InstallStamp per run so it's applied once
Root: HKLM; Subkey: "Software\Dayvu"; Flags: uninsdeletekey
; not when the app updates itself: nobody saw the checkbox, so the choice in Settings stands
Root: HKLM; Subkey: "Software\Dayvu"; ValueType: dword; ValueName: "UsageStatistics"; ValueData: 1; Tasks: usagestats; Check: not IsAppUpdate
Root: HKLM; Subkey: "Software\Dayvu"; ValueType: dword; ValueName: "UsageStatistics"; ValueData: 0; Tasks: not usagestats; Check: not IsAppUpdate
Root: HKLM; Subkey: "Software\Dayvu"; ValueType: string; ValueName: "InstallStamp"; ValueData: "{code:InstallStamp}"; Check: not IsAppUpdate

[InstallDelete]
; shortcuts from before the rename (1.3.x and earlier were "Google Calendar Desktop Widget")
Type: filesandordirs; Name: "{autoprograms}\Google Calendar Desktop Widget"
Type: files; Name: "{autodesktop}\Google Calendar Desktop Widget.lnk"

[Files]
; keep BOTH WebView2Loader.dll copies (root and runtimes\win-x64\native): the WebView2 WinForms
; control loads the ROOT one; without it a clean PC fails with "Unable to load DLL
; WebView2Loader.dll" (caught by the sandbox test, 2026-11-28; a dev PC may find another copy)
Source: "..\CalendarWidget\bin\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
; the app updated itself (UpdateInstaller.cs runs this installer with /SILENT /DAYVUUPDATE=1):
; start it again, as the signed-in user and not with the installer's administrator rights
Filename: "{app}\{#MyAppExeName}"; Flags: nowait runasoriginaluser; Check: IsAppUpdate

[Code]
const
  // Evergreen WebView2 bootstrapper (tiny; itself downloads the runtime)
  WebView2URL = 'https://go.microsoft.com/fwlink/p/?LinkId=2124703';

var
  DownloadPage: TDownloadWizardPage;

function IsWebView2Installed: Boolean;
var
  Version: string;
begin
  // per-machine, then per-user registration of the Evergreen runtime
  Result := (RegQueryStringValue(HKLM,
      'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}',
      'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'))
    or (RegQueryStringValue(HKCU,
      'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}',
      'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'));
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing),
    SetupMessage(msgPreparingDesc), nil);
end;

function RunInstaller(const FileName, Args, Name: string): Boolean;
var
  ResultCode: Integer;
begin
  Result := Exec(ExpandConstant('{tmp}\' + FileName), Args, '', SW_SHOW,
    ewWaitUntilTerminated, ResultCode)
    and ((ResultCode = 0) or (ResultCode = 3010));  // 3010 = success, reboot required
  if not Result then
    MsgBox(Name + ' installation failed (exit code ' + IntToStr(ResultCode) + ').',
      mbCriticalError, MB_OK);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  NeedWebView: Boolean;
begin
  Result := True;
  if CurPageID <> wpReady then
    Exit;

  NeedWebView := not IsWebView2Installed;
  if not NeedWebView then
    Exit;

  DownloadPage.Clear;
  DownloadPage.Add(WebView2URL, 'webview2-bootstrapper.exe', '');

  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
    except
      if not DownloadPage.AbortedByUser then
        SuppressibleMsgBox(AddPeriod(GetExceptionMessage), mbCriticalError, MB_OK, IDOK);
      Result := False;
      Exit;
    end;

    if not RunInstaller('webview2-bootstrapper.exe',
        '/silent /install', 'WebView2 Runtime') then
    begin
      Result := False;
      Exit;
    end;
  finally
    DownloadPage.Hide;
  end;
end;

// Close a running Dayvu before its files are replaced or removed. Restart Manager's close
// request isn't enough: the app (WebView2 teardown) lets go of its files too slowly, so an
// upgrade while it runs (the usual case, it starts with Windows) failed on a locked DLL.
// Ask nicely first, like the Close button, then make sure it's gone.
procedure StopDayvu;
var
  Code: Integer;
begin
  if Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM {#MyAppExeName}', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0) then
    Sleep(3000);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#MyAppExeName}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(800);
end;

// started by the app's own one-click update (UpdateInstaller.cs)
function IsAppUpdate: Boolean;
begin
  Result := ExpandConstant('{param:DAYVUUPDATE|0}') = '1';
end;

function InstallStamp(Param: String): String;
begin
  Result := GetDateTimeString('yyyy-mm-dd hh:nn:ss', '-', ':');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopDayvu;
  Result := '';
end;

// ---- optional "why are you leaving?" question, sent anonymously to t.dayvu.app ----
// One record per uninstall: the ticked reason ids, the note if one was typed, roughly how long
// Dayvu was on this PC, and the version. No ID. Nothing when nothing is ticked or typed, when
// the uninstall is silent, or when IT turned statistics off by policy.

function TelemetryOffByPolicy: Boolean;
var
  V: Cardinal;
begin
  Result := (RegQueryDWordValue(HKLM, 'Software\Policies\Dayvu', 'DisableTelemetry', V) and (V <> 0))
    or (RegQueryDWordValue(HKCU, 'Software\Policies\Dayvu', 'DisableTelemetry', V) and (V <> 0))
    or (RegQueryDWordValue(HKLM, 'SOFTWARE\Policies\Microsoft\Windows\DataCollection', 'AllowTelemetry', V) and (V = 0));
end;

// typed text as a JSON string: quotes, backslashes, control and non-ASCII characters escaped
function JsonText(const S: String): String;
var
  I, C: Integer;
begin
  Result := '';
  for I := 1 to Length(S) do
  begin
    C := Ord(S[I]);
    if (C < 32) or (C > 126) or (C = 34) or (C = 92) then
      Result := Result + '\u' + Format('%.4x', [C])
    else
      Result := Result + S[I];
  end;
end;

// days since a fixed point, for subtracting two dates
function DayNumber(Y, M, D: Integer): Integer;
var
  A: Integer;
begin
  A := (14 - M) div 12;
  Y := Y + 4800 - A;
  M := M + 12 * A - 3;
  Result := D + (153 * M + 2) div 5 + 365 * Y + Y div 4 - Y div 100 + Y div 400 - 32045;
end;

// roughly how long Dayvu was on this PC ('0' = same day, '1-6', '7-29', '30+'), from the
// first-use day the app keeps in its settings; '' when unknown (installs from before 1.7)
function UsedRange: String;
var
  Raw: AnsiString;
  S, First, Today: String;
  P, Days: Integer;
begin
  Result := '';
  try
    if not LoadStringFromFile(ExpandConstant('{localappdata}\CalendarWidget\settings.json'), Raw) then
      Exit;
    S := String(Raw);
    P := Pos('"FirstSeenDay"', S);
    if P = 0 then
      Exit;
    S := Copy(S, P + Length('"FirstSeenDay"'), 20);
    P := Pos('"', S);
    if P = 0 then
      Exit;
    First := Copy(S, P + 1, 10);   // yyyy-MM-dd
    Today := GetDateTimeString('yyyy/mm/dd', '-', ':');
    Days := DayNumber(StrToInt(Copy(Today, 1, 4)), StrToInt(Copy(Today, 6, 2)), StrToInt(Copy(Today, 9, 2)))
          - DayNumber(StrToInt(Copy(First, 1, 4)), StrToInt(Copy(First, 6, 2)), StrToInt(Copy(First, 9, 2)));
    if Days <= 0 then Result := '0'
    else if Days < 7 then Result := '1-6'
    else if Days < 30 then Result := '7-29'
    else Result := '30+';
  except
    Result := '';
  end;
end;

procedure SendUninstallFeedback(const Reasons, Note: String);
var
  Http: Variant;
  Body, Used: String;
begin
  try
    Body := '{"e":"uninstall","v":"{#MyAppVersion}"';
    if Reasons <> '' then
      Body := Body + ',"reason":"' + Reasons + '"';
    Used := UsedRange;
    if Used <> '' then
      Body := Body + ',"used":"' + Used + '"';
    if Note <> '' then
      Body := Body + ',"note":"' + JsonText(Note) + '"';
    Body := Body + '}';
    Http := CreateOleObject('WinHttp.WinHttpRequest.5.1');
    Http.SetTimeouts(5000, 5000, 5000, 5000);
    Http.Open('POST', 'https://t.dayvu.app/event.php', False);
    Http.SetRequestHeader('Content-Type', 'application/json');
    Http.Send(Body);
  except
    // offline or blocked: never hold up the uninstall
  end;
end;

procedure AskWhyLeaving;
var
  Form: TSetupForm;
  Info: TNewStaticText;
  Boxes: array of TNewCheckBox;
  NoteLabel: TNewStaticText;
  NoteEdit: TNewEdit;
  SendBtn, SkipBtn: TNewButton;
  Ids, Texts: array of String;
  Reasons: String;
  I, Y: Integer;
begin
  // specific answers, each one something that can be acted on; the text line replaces "Something else"
  Ids := ['trying', 'price', 'other-calendar', 'sign-in', 'bug', 'look', 'in-the-way', 'slow', 'missing-feature', 'reinstall'];
  Texts := ['I was just trying it', 'I don''t want to pay for it', 'I use another calendar (Outlook, Apple...)', 'I couldn''t sign in to Google',
    'Something didn''t work', 'It didn''t look right on my desktop', 'It got in my way', 'It slowed my PC down',
    'A feature I need is missing', 'I''m reinstalling it'];
  // the height is set below, once the rows are laid out
  Form := CreateCustomForm(ScaleX(400), ScaleY(300), False, True);
  try
    Form.Caption := 'Uninstall Dayvu';
    Info := TNewStaticText.Create(Form);
    Info.Parent := Form;
    Info.Left := ScaleX(18);
    Info.Top := ScaleY(16);
    Info.Width := ScaleX(364);
    Info.WordWrap := True;
    Info.Caption := 'Why are you leaving? Optional and anonymous.';
    Y := Info.Top + Info.Height + ScaleY(14);
    SetArrayLength(Boxes, GetArrayLength(Ids));
    for I := 0 to GetArrayLength(Ids) - 1 do
    begin
      Boxes[I] := TNewCheckBox.Create(Form);
      Boxes[I].Parent := Form;
      Boxes[I].Left := ScaleX(18);
      Boxes[I].Top := Y;
      Boxes[I].Width := ScaleX(364);
      Boxes[I].Height := ScaleY(20);
      Boxes[I].Caption := Texts[I];
      Y := Y + ScaleY(24);
    end;
    NoteLabel := TNewStaticText.Create(Form);
    NoteLabel.Parent := Form;
    NoteLabel.Left := ScaleX(18);
    NoteLabel.Top := Y + ScaleY(8);
    NoteLabel.Caption := 'Anything to add?';
    NoteEdit := TNewEdit.Create(Form);
    NoteEdit.Parent := Form;
    NoteEdit.Left := ScaleX(18);
    NoteEdit.Top := NoteLabel.Top + NoteLabel.Height + ScaleY(6);
    NoteEdit.Width := ScaleX(364);
    NoteEdit.MaxLength := 300;
    Y := NoteEdit.Top + NoteEdit.Height;
    SkipBtn := TNewButton.Create(Form);
    SkipBtn.Parent := Form;
    SkipBtn.Caption := 'Skip';
    SkipBtn.Width := ScaleX(90);
    SkipBtn.Height := ScaleY(26);
    SkipBtn.Left := Form.ClientWidth - ScaleX(18) - SkipBtn.Width;
    SkipBtn.Top := Y + ScaleY(12);
    SkipBtn.ModalResult := mrCancel;
    SkipBtn.Cancel := True;
    SendBtn := TNewButton.Create(Form);
    SendBtn.Parent := Form;
    SendBtn.Caption := 'Send';
    SendBtn.Width := ScaleX(90);
    SendBtn.Height := ScaleY(26);
    SendBtn.Left := SkipBtn.Left - ScaleX(10) - SendBtn.Width;
    SendBtn.Top := SkipBtn.Top;
    SendBtn.ModalResult := mrOk;
    SendBtn.Default := True;
    Form.ClientHeight := SkipBtn.Top + SkipBtn.Height + ScaleY(16);
    Form.FlipAndCenterIfNeeded(False, nil, False);
    if Form.ShowModal = mrOk then
    begin
      Reasons := '';
      for I := 0 to GetArrayLength(Ids) - 1 do
        if Boxes[I].Checked then
        begin
          if Reasons <> '' then
            Reasons := Reasons + ',';
          Reasons := Reasons + Ids[I];
        end;
      if (Reasons <> '') or (Trim(NoteEdit.Text) <> '') then
        SendUninstallFeedback(Reasons, Trim(NoteEdit.Text));
    end;
  finally
    Form.Free;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    // asked after the "are you sure?" confirmation, so a cancelled uninstall sends nothing
    if not UninstallSilent and not TelemetryOffByPolicy then
      AskWhyLeaving;
    StopDayvu;
    // "Start with Windows" (on by default since 1.7) must not outlive the app
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'CalendarWidget');
    // the click handler the app registered for its notifications (the ID is in Notifications.cs).
    // The app's NAME for notifications (HKCU\Software\Classes\AppUserModelId\Dayvu.CalendarWidget)
    // stays on purpose: Windows remembers every app that ever notified and reads its name at
    // sign-in. With the name gone, a later reinstall shows "Dayvu.CalendarWidget" instead of
    // "Dayvu" on notifications until the next sign-in (measured on the lab PC, 2026-12-03).
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\CLSID\{4E010A8E-B6BD-4EA3-8693-D522E8F4D5E8}');
  end;
  // user data (settings + Google session in the WebView2 profile) lives in
  // %LOCALAPPDATA%\CalendarWidget, outside {app}; offer to wipe it on uninstall.
  // Suppressible: a silent uninstall (/SUPPRESSMSGBOXES, e.g. IT tools or winget) must not
  // wait on a question nobody sees; it takes the safe answer and keeps the data.
  if CurUninstallStep = usPostUninstall then
  begin
    if SuppressibleMsgBox('Also remove saved settings and the Google sign-in data?',
        mbConfirmation, MB_YESNO, IDNO) = IDYES then
      DelTree(ExpandConstant('{localappdata}\CalendarWidget'), True, True, True);
  end;
end;
