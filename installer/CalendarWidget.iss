; Inno Setup script for Dayvu, a desktop widget for Google Calendar.
; Internal names (exe, install folder, AppId, data folder) keep "CalendarWidget" so
; upgrades from the "Google Calendar Desktop Widget" era keep settings and sign-in.
; Ships the small framework-dependent build; if the machine lacks the .NET 8
; Desktop Runtime or the WebView2 runtime, they are downloaded and installed
; during setup instead of being bundled into the exe.

#define MyAppName "Dayvu"
#define MyAppVersion "1.5.0"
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
Compression=lzma2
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
  // aka.ms link always resolves to the latest 8.0.x desktop runtime
  DotNetURL = 'https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe';
  // Evergreen WebView2 bootstrapper (tiny; itself downloads the runtime)
  WebView2URL = 'https://go.microsoft.com/fwlink/p/?LinkId=2124703';

var
  DownloadPage: TDownloadWizardPage;

function IsDotNet8DesktopInstalled: Boolean;
var
  FindRec: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\8.*'), FindRec);
  if Result then
    FindClose(FindRec);
end;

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
  NeedDotNet, NeedWebView: Boolean;
begin
  Result := True;
  if CurPageID <> wpReady then
    Exit;

  NeedDotNet := not IsDotNet8DesktopInstalled;
  NeedWebView := not IsWebView2Installed;
  if not (NeedDotNet or NeedWebView) then
    Exit;

  DownloadPage.Clear;
  if NeedDotNet then
    DownloadPage.Add(DotNetURL, 'dotnet8-desktop-runtime.exe', '');
  if NeedWebView then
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

    if NeedDotNet and not RunInstaller('dotnet8-desktop-runtime.exe',
        '/install /quiet /norestart', '.NET 8 Desktop Runtime') then
    begin
      Result := False;
      Exit;
    end;

    if NeedWebView and not RunInstaller('webview2-bootstrapper.exe',
        '/silent /install', 'WebView2 Runtime') then
    begin
      Result := False;
      Exit;
    end;
  finally
    DownloadPage.Hide;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  // user data (settings + Google session in the WebView2 profile) lives in
  // %LOCALAPPDATA%\CalendarWidget, outside {app}; offer to wipe it on uninstall.
  // Suppressible: a silent uninstall (/SUPPRESSMSGBOXES, e.g. IT tools or winget) must not
  // wait on a question nobody sees; it takes the safe answer and keeps the data.
  if CurUninstallStep = usPostUninstall then
    if SuppressibleMsgBox('Also remove saved settings and the Google sign-in data?',
        mbConfirmation, MB_YESNO, IDNO) = IDYES then
      DelTree(ExpandConstant('{localappdata}\CalendarWidget'), True, True, True);
end;
