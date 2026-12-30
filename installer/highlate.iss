; The file people download: one double click installs for this user, without administrator rights and
; without questions, and starts the program. Made by build.ps1, which passes ProgramName and ProgramVersion.

[Setup]
AppId={{6B0E0B0E-52B5-4B7C-9B53-7C3D3E1A5F42}
AppName={#ProgramName}
AppVersion={#ProgramVersion}
AppPublisher={#ProgramName}
VersionInfoVersion={#ProgramVersion}
DefaultDirName={autopf}\{#ProgramName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 1903: the first with .NET Framework 4.8 inside.
MinVersion=10.0.18362
DisableWelcomePage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableFinishedPage=yes
ShowLanguageDialog=no
CloseApplications=no
WizardStyle=modern
SetupIconFile=icon.ico
UninstallDisplayIcon={app}\{#ProgramName}.exe
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\dist
OutputBaseFilename={#ProgramName}-setup

[Languages]
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"

[Files]
Source: "..\dist\{#ProgramName}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\{#ProgramName}"; Filename: "{app}\{#ProgramName}.exe"

[Registry]
; Written by the program when the user asks for it: here only so that uninstalling takes it away.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#ProgramName}"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#ProgramName}.exe"; Flags: nowait; Check: not WizardSilent

[UninstallRun]
Filename: "{app}\{#ProgramName}.exe"; Parameters: "--quit"; RunOnceId: "Quit"

[UninstallDelete]
; The settings, with the keys: nothing of the user's is left behind.
Type: filesandordirs; Name: "{localappdata}\{#ProgramName}"

[Code]
// An update: the program that is running lets its files go.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Program_: String;
  Code: Integer;
begin
  Program_ := ExpandConstant('{app}\{#ProgramName}.exe');
  if FileExists(Program_) then
    Exec(Program_, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := '';
end;

// Without any other page Inno Setup still stops at "Ready to install": the double click was the answer.
// The button does nothing until the window is on screen, so it is pressed a moment later.
function SetTimer(Window: HWND; Id, Ms: Cardinal; Proc: NativeInt): Cardinal; external 'SetTimer@user32.dll stdcall';
function KillTimer(Window: HWND; Id: Cardinal): BOOL; external 'KillTimer@user32.dll stdcall';

var
  Waiting: Cardinal;

procedure GoOn(Window: HWND; Message: Cardinal; Id: Cardinal; Time: Cardinal);
begin
  KillTimer(0, Waiting);
  if WizardForm.CurPageID = wpReady then
    WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

procedure CurPageChanged(Page: Integer);
begin
  if (Page = wpReady) and not WizardSilent then
    Waiting := SetTimer(0, 0, 100, CreateCallback(@GoOn));
end;
