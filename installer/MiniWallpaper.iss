#ifndef AppVersion
  #error AppVersion must be passed by build.ps1.
#endif
#ifndef PublishDir
  #error PublishDir must point to the self-contained publish directory.
#endif

[Setup]
#ifdef HomePreview
AppId={{40D853DE-EFA1-4F8B-B82D-AADAF8C5707A}
AppName=MiniWallpaper Home Preview
DefaultDirName={localappdata}\Programs\MiniWallpaper Home Preview
DefaultGroupName=MiniWallpaper Home Preview
#else
AppId={{9F28257D-D321-46B9-9C6A-52EA7F073ABE}
AppName=MiniWallpaper
DefaultDirName={localappdata}\Programs\MiniWallpaper
DefaultGroupName=MiniWallpaper
#endif
AppVersion={#AppVersion}
AppPublisher=Clushio
AppPublisherURL=https://github.com/Clushio/MiniWallpaper
AppSupportURL=https://github.com/Clushio/MiniWallpaper/issues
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
#ifdef HomePreview
Name: "{group}\MiniWallpaper Home Preview"; Filename: "{app}\MiniWallpaper.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\MiniWallpaper Home Preview"; Filename: "{app}\MiniWallpaper.exe"; WorkingDir: "{app}"; Tasks: desktopicon
#else
Name: "{group}\MiniWallpaper"; Filename: "{app}\MiniWallpaper.exe"; WorkingDir: "{app}"; AppUserModelID: "Clushio.MiniWallpaper"; AppUserModelToastActivatorCLSID: "C0DBB415-1EB3-4A70-A560-B21BB1E88757"
Name: "{userdesktop}\MiniWallpaper"; Filename: "{app}\MiniWallpaper.exe"; WorkingDir: "{app}"; Tasks: desktopicon
#endif

[Run]
Filename: "{app}\MiniWallpaper.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,MiniWallpaper}"; Flags: postinstall skipifsilent nowait unchecked

#ifndef HomePreview
[Registry]
Root: HKCU; Subkey: "Software\Classes\CLSID\{{C0DBB415-1EB3-4A70-A560-B21BB1E88757}\LocalServer32"; ValueType: string; ValueName: ""; ValueData: """{app}\MiniWallpaper.exe"" --toast-activated"
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\Clushio.MiniWallpaper"; ValueType: string; ValueName: "DisplayName"; ValueData: "MiniWallpaper"
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\Clushio.MiniWallpaper"; ValueType: string; ValueName: "CustomActivator"; ValueData: "{{C0DBB415-1EB3-4A70-A560-B21BB1E88757}"

#endif

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ReminderActivator = 'Software\Classes\CLSID\{C0DBB415-1EB3-4A70-A560-B21BB1E88757}';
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
  InstalledCommand := '"' + ExpandConstant('{app}\MiniWallpaper.exe') + '" --toast-activated';
  if RegQueryStringValue(HKCU, ReminderActivator + '\LocalServer32', '', RegisteredCommand) and
     (CompareText(RegisteredCommand, InstalledCommand) = 0) then
  begin
    RegDeleteKeyIncludingSubkeys(HKCU, ReminderActivator);
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\AppUserModelId\Clushio.MiniWallpaper');
    DeleteFile(ExpandConstant('{userprograms}\MiniWallpaper Notifications\MiniWallpaper.lnk'));
    RemoveDir(ExpandConstant('{userprograms}\MiniWallpaper Notifications'));
  end;
end;
