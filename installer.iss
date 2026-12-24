; The setup window (made with Inno Setup, by publish.ps1). It only asks where to install; Velopack's own installer,
; which has no window for that, is inside it and does the rest: the files, the shortcut, updates and uninstalling.
;
; Velopack empties the folder it installs to, and deletes it when uninstalling. So the checks below make sure that
; it's always a folder of the app's own, and never one with someone's files in it.

; publish.ps1 passes AppVersion, VelopackSetup (a path) and IconImages (a folder).
#ifndef PackId
  #define PackId "SimpleMALClientApp"
#endif
#define AppName "Simple MALClient"
#define MainExe "current\SimpleMALClient.exe"

[Setup]
AppId={#PackId}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName}
AppPublisher=kli885
VersionInfoVersion={#AppVersion}
SetupIconFile=src\SimpleMALClient\Assets\AppIcon.ico
; The picture in the top right corner. Setup picks the size that fits the screen best. Dark mode has a setting of its own.
WizardSmallImageFile={#IconImages}\icon-*.png
WizardSmallImageFileDynamicDark={#IconImages}\icon-*.png
WizardStyle=modern dynamic
OutputBaseFilename=SimpleMALClient-Setup
ArchitecturesAllowed=x64compatible
MinVersion=10.0.17763
; Just for this user, so no administrator is needed, also not for updates
PrivilegesRequired=lowest
DefaultDirName={code:DefaultDir}
UsePreviousAppDir=no
DirExistsWarning=no
DisableProgramGroupPage=yes
; Velopack does the uninstalling
Uninstallable=no
; Velopack's installer is already compressed
Compression=none
ExtraDiskSpaceRequired=160000000

[Files]
Source: "{#VelopackSetup}"; DestName: "VelopackSetup.exe"; Flags: dontcopy

[Run]
Filename: "{app}\{#MainExe}"; Description: "Open {#AppName}"; Flags: postinstall nowait skipifsilent

[Code]
{ A little space around the icon, which otherwise touches the edges of the window. }
procedure InitializeWizard;
begin
  with WizardForm.WizardSmallBitmapImage do
    SetBounds(Left + ScaleX(6), Top + ScaleY(6), Width - ScaleX(12), Height - ScaleY(12));
end;

{ Where the app is installed now, or '' if it isn't. }
function InstalledDir: String;
begin
  if not RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#PackId}', 'InstallLocation', Result)
    or not FileExists(AddBackslash(Result) + 'Update.exe') then
    Result := '';
end;

function DefaultDir(Param: String): String;
begin
  Result := InstalledDir;
  if Result = '' then
    Result := ExpandConstant('{localappdata}\Programs\{#AppName}');
end;

{ Installing again repairs or updates the app where it is. }
function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = wpSelectDir) and (InstalledDir <> '');
end;

function IsEmptyOrMissing(Dir: String): Boolean;
var
  Item: TFindRec;
begin
  Result := True;
  if FindFirst(AddBackslash(Dir) + '*', Item) then
  try
    repeat
      if (Item.Name <> '.') and (Item.Name <> '..') then
        Result := False;
    until not Result or not FindNext(Item);
  finally
    FindClose(Item);
  end;
end;

{ Whether folders can be made here without an administrator. Otherwise the app couldn't update itself. }
function CanWriteTo(Dir: String): Boolean;
var
  Test: String;
begin
  while not DirExists(Dir) and (ExtractFileDir(Dir) <> Dir) do
    Dir := ExtractFileDir(Dir);
  Test := AddBackslash(Dir) + '{#PackId}-test';
  Result := CreateDir(Test);
  if Result then
    RemoveDir(Test);
end;

{ What's wrong with installing to this folder, or '' if it's fine. }
function ProblemWith(Dir: String): String;
begin
  Result := '';
  if FileExists(Dir) or not IsEmptyOrMissing(Dir) then
    Result := 'This folder already has files in it:' + #13#10#13#10 + Dir + #13#10#13#10 + 'Please choose another one.'
  else if not CanWriteTo(Dir) then
    Result := 'Windows doesn''t allow installing here without an administrator:' + #13#10#13#10 + Dir + #13#10#13#10 +
      'Please choose another folder.';
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Dir, Problem: String;
begin
  Result := True;
  if CurPageID <> wpSelectDir then
    Exit;
  { Always a folder of its own: D:\Games becomes D:\Games\Simple MALClient. }
  Dir := RemoveBackslashUnlessRoot(WizardDirValue);
  if CompareText(ExtractFileName(Dir), '{#AppName}') <> 0 then
    Dir := AddBackslash(Dir) + '{#AppName}';
  WizardForm.DirEdit.Text := Dir;
  Problem := ProblemWith(Dir);
  if Problem <> '' then
  begin
    SuppressibleMsgBox(Problem, mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

{ Runs Velopack's installer. A text returned from here is shown as the error, and nothing is installed. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Dir: String;
  ExitCode: Integer;
begin
  Dir := InstalledDir;
  if Dir = '' then
  begin
    Dir := WizardDirValue;
    Result := ProblemWith(Dir);
    if Result <> '' then
      Exit;
  end;
  ExtractTemporaryFile('VelopackSetup.exe');
  if not Exec(ExpandConstant('{tmp}\VelopackSetup.exe'), '--silent --installto "' + Dir + '"', '', SW_SHOWNORMAL,
    ewWaitUntilTerminated, ExitCode) then
    Result := SysErrorMessage(ExitCode)
  else if (ExitCode <> 0) or not FileExists(AddBackslash(Dir) + '{#MainExe}') then
    Result := '{#AppName} could not be installed (error ' + IntToStr(ExitCode) + ').';
end;
