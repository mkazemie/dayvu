; Inno Setup script for Dayvu, a desktop widget for Google Calendar.
; Internal names (exe, install folder, AppId, data folder) keep "CalendarWidget" so
; upgrades from the "Google Calendar Desktop Widget" era keep settings and sign-in.
; Ships a self-contained build (.NET 8 bundled, no separate runtime install: fast and
; reliable first installs). Only the WebView2 runtime is downloaded during setup, and
; only when missing (it is built into Windows 11 and most Windows 10 PCs).

#define MyAppName "Dayvu"
#define MyAppVersion "1.6.0"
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
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
; checked by default; IT can skip it with /MERGETASKS="!usagestats" or the DisableTelemetry policy
Name: "usagestats"; Description: "Send anonymous usage statistics: app and Windows version, settings and errors, never your calendar. (Unchecking sends one last anonymous ""off"" signal, then nothing.)"; GroupDescription: "Privacy:"

[Registry]
; the app reads the checkbox from here (Telemetry.cs); a new InstallStamp per run so it's applied once
Root: HKLM; Subkey: "Software\Dayvu"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\Dayvu"; ValueType: dword; ValueName: "UsageStatistics"; ValueData: 1; Tasks: usagestats
Root: HKLM; Subkey: "Software\Dayvu"; ValueType: dword; ValueName: "UsageStatistics"; ValueData: 0; Tasks: not usagestats
Root: HKLM; Subkey: "Software\Dayvu"; ValueType: string; ValueName: "InstallStamp"; ValueData: "{code:InstallStamp}"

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

function InstallStamp(Param: String): String;
begin
  Result := GetDateTimeString('yyyy-mm-dd hh:nn:ss', '-', ':');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopDayvu;
  Result := '';
end;

// ---- optional "why are you uninstalling?" ticks, sent anonymously to t.dayvu.app ----
// Only the ticked reason ids and the version are sent; nothing when nothing is ticked, when
// the uninstall is silent, or when IT turned statistics off by policy.

function TelemetryOffByPolicy: Boolean;
var
  V: Cardinal;
begin
  Result := (RegQueryDWordValue(HKLM, 'Software\Policies\Dayvu', 'DisableTelemetry', V) and (V <> 0))
    or (RegQueryDWordValue(HKCU, 'Software\Policies\Dayvu', 'DisableTelemetry', V) and (V <> 0))
    or (RegQueryDWordValue(HKLM, 'SOFTWARE\Policies\Microsoft\Windows\DataCollection', 'AllowTelemetry', V) and (V = 0));
end;

procedure SendUninstallReason(const Reason: String);
var
  Http: Variant;
begin
  try
    Http := CreateOleObject('WinHttp.WinHttpRequest.5.1');
    Http.SetTimeouts(5000, 5000, 5000, 5000);
    Http.Open('POST', 'https://t.dayvu.app/event.php', False);
    Http.SetRequestHeader('Content-Type', 'application/json');
    Http.Send('{"e":"uninstall","reason":"' + Reason + '","v":"{#MyAppVersion}"}');
  except
    // offline or blocked: never hold up the uninstall
  end;
end;

procedure AskWhyLeaving;
var
  Form: TSetupForm;
  Info: TNewStaticText;
  Boxes: array of TNewCheckBox;
  SendBtn, SkipBtn: TNewButton;
  Ids, Texts: array of String;
  I, Y: Integer;
begin
  Ids := ['not-needed', 'bug', 'sign-in', 'look', 'in-the-way', 'missing-feature', 'other'];
  Texts := ['I didn''t need it after all', 'Something didn''t work', 'I couldn''t sign in to Google',
    'It didn''t look right on my desktop', 'It got in my way', 'A feature I need is missing', 'Something else'];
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
    Info.Caption := 'Why are you uninstalling Dayvu? Tick any that apply. It''s optional and anonymous: only your ticks are sent.';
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
      for I := 0 to GetArrayLength(Ids) - 1 do
        if Boxes[I].Checked then
          SendUninstallReason(Ids[I]);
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
