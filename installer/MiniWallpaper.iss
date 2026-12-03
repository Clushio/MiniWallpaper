#ifndef AppVersion
  #error AppVersion must be passed by build.ps1.
#endif
#ifndef PublishDir
  #error PublishDir must point to the self-contained publish directory.
#endif

[Setup]
AppId={{9F28257D-D321-46B9-9C6A-52EA7F073ABE}
AppName=MiniWallpaper
AppVersion={#AppVersion}
AppPublisher=Clushio
AppPublisherURL=https://github.com/Clushio/MiniWallpaper
AppSupportURL=https://github.com/Clushio/MiniWallpaper/issues
DefaultDirName={localappdata}\Programs\MiniWallpaper
DefaultGroupName=MiniWallpaper
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
MinVersion=10.0.19045
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
WizardStyle=modern dynamic
SetupIconFile=..\src\MiniWallpaper\Assets\MiniWallpaper.ico
UninstallDisplayIcon={app}\MiniWallpaper.exe
VersionInfoVersion={#AppVersion}
VersionInfoDescription=MiniWallpaper Setup
OutputBaseFilename=MiniWallpaper-v{#AppVersion}-win-x64-setup
Compression=lzma2
SolidCompression=yes
CloseApplications=no
RestartApplications=no

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Icons]
Name: "{group}\MiniWallpaper"; Filename: "{app}\MiniWallpaper.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\MiniWallpaper"; Filename: "{app}\MiniWallpaper.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\MiniWallpaper.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,MiniWallpaper}"; Flags: postinstall skipifsilent nowait unchecked

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  CloseAppMessage = 'Choose Exit in the MiniWallpaper notification area menu, then retry.';

function CanReplaceApp: Boolean;
var
  FileName: String;
  Stream: TFileStream;
begin
  FileName := ExpandConstant('{app}\MiniWallpaper.exe');
  Result := True;
  if not FileExists(FileName) then
    Exit;

  { Test write access without modifying the installed executable. }
  try
    Stream := TFileStream.Create(FileName, fmOpenWrite or fmShareDenyNone);
    Stream.Free;
  except
    Result := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not CanReplaceApp then
    Result := CloseAppMessage;
end;

function InitializeUninstall: Boolean;
begin
  Result := CanReplaceApp;
  if not Result and not UninstallSilent then
    MsgBox(CloseAppMessage, mbError, MB_OK);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  RegisteredCommand: String;
  InstalledCommand: String;
begin
  if Step <> usPostUninstall then
    Exit;

  { Preserve an autostart entry that points to a portable or separate copy. }
  InstalledCommand := '"' + ExpandConstant('{app}\MiniWallpaper.exe') + '" --startup';
  if RegQueryStringValue(HKCU, RunKey, 'MiniWallpaper', RegisteredCommand) and
     (CompareText(InstalledCommand, RegisteredCommand) = 0) then
    RegDeleteValue(HKCU, RunKey, 'MiniWallpaper');
end;
