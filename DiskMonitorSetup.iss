#define MyAppPublisher "DgLogiQ"
#ifdef TestSetup
  ; Compiled by tests/run_setup_tests.ps1 only: other names everywhere, so a real installation is never touched.
  #define MyAppName "DiskMonitorSetupTest"
  #define SetupId "7C1B0E52-3D0B-4B7E-9A5E-1F2D6C8A9B10"
  #define SharedName "DiskMonitorSetupTest-4DDA3865-5FD4-47F2-AB90-4803BCE34DB1"
  #define SettingsKey "Software\DgLogiQ\DiskMonitorSetupTestSettings"
  #define WindowsKey "Software\DgLogiQ\DiskMonitorSetupTest"
  #define StartupDir "{localappdata}\DgLogiQ\DiskMonitorSetupTest_Startup"
#else
  #define MyAppName "DiskMonitor"
  #define SetupId "4DDA3865-5FD4-47F2-AB90-4803BCE34DB1"
  #define SharedName "DiskMonitor-4DDA3865-5FD4-47F2-AB90-4803BCE34DB1"
  #define SettingsKey "Software\DgLogiQ\DiskMonitor"
  #define WindowsKey "Software\Microsoft\Windows\CurrentVersion"
  #define StartupDir "{userstartup}"
#endif
#define MyAppExeName MyAppName + ".exe"
#ifndef SourceExe
  #define SourceExe "bin\Release\DiskMonitor.exe"
#endif
; The version comes from the program (set in DiskMonitor.csproj).
#define FullVersion GetVersionNumbersString(SourceExe)
#define MyAppVersion Copy(FullVersion, 1, RPos(".", FullVersion) - 1)

[Setup]
AppId={{{#SetupId}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} v{#MyAppVersion}
AppPublisher={#MyAppPublisher}

DefaultDirName={localappdata}\DgLogiQ\{#MyAppName}
DefaultGroupName={#MyAppName}

PrivilegesRequired=lowest
DisableProgramGroupPage=yes

OutputDir=bin\Installer
OutputBaseFilename={#MyAppName}-Setup-v{#MyAppVersion}
VersionInfoVersion={#FullVersion}

SetupIconFile=DiskMonitor.ico

Compression=lzma2
SolidCompression=yes
WizardStyle=modern

CloseApplications=no
RestartApplications=no

UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}

[Tasks]
Name: "desktopicon"; Description: "Create a Desktop shortcut"; GroupDescription: "Additional options:"
Name: "startup"; Description: "Start DiskMonitor with Windows"; GroupDescription: "Additional options:"; Flags: checkedonce
Name: "launchapp"; Description: "Launch DiskMonitor after installation"; GroupDescription: "Additional options:"

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "{#MyAppExeName}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[InstallDelete]
; Versions 1.0.4 to 1.0.7 also started from here.
Type: files; Name: "{#StartupDir}\{#MyAppName}.lnk"

[UninstallDelete]
Type: files; Name: "{app}\crash.log"

[Run]
Filename: "{app}\{#MyAppExeName}"; Tasks: launchapp; Flags: nowait skipifsilent

[Code]
// Names shared with Program.cs.
const
  AppMutexName = 'Local\{#SharedName}';
  EntryName = '{#MyAppName}';
  RunKey = '{#WindowsKey}\Run';
  ApprovedRun = '{#WindowsKey}\Explorer\StartupApproved\Run';
  ApprovedFolder = '{#WindowsKey}\Explorer\StartupApproved\StartupFolder';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{' + '{#SetupId}' + '}_is1';

var
  IsUpgrade, StartupWasOn, TasksPrepared, ClosedApp, Installed: Boolean;

function AppRunning: Boolean;
begin
  Result := CheckForMutexes(AppMutexName);
end;

function Run(const Exe, Params: String): Integer;
begin
  if not Exec(ExpandConstant('{sys}\') + Exe, Params, '', SW_HIDE, ewWaitUntilTerminated, Result) then
    Result := -1;
end;

// Asks only when closing the app could lose a power timer.
function MayClose: Boolean;
var
  Text: String;
begin
  Result := True;
  if not AppRunning then Exit;
  if CheckForMutexes(AppMutexName + '-TimerActive') then
    Text := 'A DiskMonitor power timer is running. Continuing closes DiskMonitor and cancels the timer.'
  else if not CheckForMutexes(AppMutexName + '-ReportsTimer') then
    Text := 'DiskMonitor is running and will be closed. If a power timer is set, it will be cancelled.'
  else
    Exit;
  Result := SuppressibleMsgBox(Text + #13#10#13#10 + 'Continue?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
end;

procedure WaitForExit;
var
  I: Integer;
begin
  for I := 1 to 50 do
  begin
    if not AppRunning then Exit;
    Sleep(100);
  end;
end;

procedure CloseApp;
begin
  if not AppRunning then Exit;
  if CheckForMutexes(AppMutexName + '-ReportsTimer') then
    PostBroadcastMessage(RegisterWindowMessage('{#SharedName}-Close'), 0, 0)
  else
    Run('taskkill.exe', '/im {#MyAppExeName}');
  WaitForExit;
  if AppRunning then
  begin
    Run('taskkill.exe', '/f /im {#MyAppExeName}');
    WaitForExit;
  end;
end;

// Task Manager stores its switch as a binary value; an odd first byte means disabled.
function DisabledByUser(const Key, Name: String): Boolean;
var
  Data: AnsiString;
begin
  Result := RegQueryBinaryValue(HKCU, Key, Name, Data) and (Length(Data) > 0) and ((Ord(Data[1]) and 1) = 1);
end;

function StartupIsOn: Boolean;
begin
  Result := (RegValueExists(HKCU, RunKey, EntryName) or
             FileExists(ExpandConstant('{#StartupDir}\{#MyAppName}.lnk')) or
             (Run('schtasks.exe', '/query /tn "{#MyAppName}"') = 0)) and
            not DisabledByUser(ApprovedRun, EntryName) and
            not DisabledByUser(ApprovedFolder, EntryName + '.lnk');
end;

// "Start with Windows" belongs to a portable copy in another folder.
function StartsOtherCopy: Boolean;
var
  Path: String;
begin
  Result := RegQueryStringValue(HKCU, RunKey, EntryName, Path);
  if not Result then Exit;
  Path := RemoveQuotes(Path);
  Result := (CompareText(Path, ExpandConstant('{app}\{#MyAppExeName}')) <> 0) and FileExists(Path);
end;

// Windows does not let anyone write to a program file that is running.
function InstalledCopyRuns: Boolean;
var
  Exe: String;
  F: TFileStream;
begin
  Result := False;
  Exe := ExpandConstant('{app}\{#MyAppExeName}');
  if not AppRunning or not FileExists(Exe) then Exit;
  try
    F := TFileStream.Create(Exe, fmOpenReadWrite);
    F.Free;
  except
    Result := True;
  end;
end;

procedure RemoveStartup;
begin
  RegDeleteValue(HKCU, RunKey, EntryName);
  RegDeleteValue(HKCU, ApprovedRun, EntryName);
  RegDeleteValue(HKCU, ApprovedFolder, EntryName + '.lnk');
  DeleteFile(ExpandConstant('{#StartupDir}\{#MyAppName}.lnk'));
  Run('schtasks.exe', '/delete /tn "{#MyAppName}" /f');
end;

function InitializeSetup: Boolean;
begin
  IsUpgrade := RegKeyExists(HKCU, UninstallKey);
  StartupWasOn := StartupIsOn;
  Result := True;
end;

// On an upgrade the box shows the user's current setting, not the choice made at the first installation.
procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID <> wpSelectTasks) or TasksPrepared or not IsUpgrade then Exit;
  TasksPrepared := True;
  if StartupWasOn then WizardSelectTasks('startup') else WizardSelectTasks('!startup');
  if AppRunning then WizardSelectTasks('launchapp'); // an update must not make the bar disappear
end;

// Runs after the user pressed Install. Opening or cancelling setup never touches the running app.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if MayClose then
  begin
    ClosedApp := AppRunning;
    CloseApp;
  end
  else
    Result := 'DiskMonitor is still running and nothing was changed.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  WantStartup: Boolean;
begin
  if CurStep <> ssPostInstall then Exit;
  Installed := True;
  WantStartup := WizardIsTaskSelected('startup');
  if WizardSilent and IsUpgrade then WantStartup := StartupWasOn;
  RemoveStartup;
  if WantStartup then
    RegWriteStringValue(HKCU, RunKey, EntryName, '"' + ExpandConstant('{app}\{#MyAppExeName}') + '"');
end;

// Setup closed the running app: start it again when setup was cancelled or failed after that,
// and after a silent update.
procedure DeinitializeSetup;
var
  Exe: String;
  Code: Integer;
begin
  if not ClosedApp or (Installed and not WizardSilent) then Exit;
  Exe := ExpandConstant('{app}\{#MyAppExeName}');
  if FileExists(Exe) then Exec(Exe, '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

function InitializeUninstall: Boolean;
begin
  Result := not InstalledCopyRuns or MayClose;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep <> usUninstall then Exit;
  if InstalledCopyRuns then CloseApp;
  if StartsOtherCopy then Exit; // the portable copy keeps its entry and the settings
  RemoveStartup;
  RegDeleteKeyIncludingSubkeys(HKCU, '{#SettingsKey}');
  RegDeleteKeyIfEmpty(HKCU, 'Software\DgLogiQ');
end;
