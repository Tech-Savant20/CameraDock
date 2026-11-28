#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef AppFileVersion
  #define AppFileVersion "1.0.0.0"
#endif
#define RepoURL "https://github.com/Tech-Savant20/CameraDock"

[Setup]
AppId={{AAACB7F7-A258-4DC2-A53A-44ED34E84BA4}
AppName=CameraDock
AppVersion={#AppVersion}
VersionInfoVersion={#AppFileVersion}
AppPublisher=Tech-Savant20
AppPublisherURL={#RepoURL}
AppSupportURL={#RepoURL}/issues
AppUpdatesURL={#RepoURL}/releases
DefaultDirName={localappdata}\Programs\CameraDock
DefaultGroupName=CameraDock
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22621
AppMutex=Local\CameraDock-{username}
CloseApplications=yes
RestartApplications=no
UninstallDisplayIcon={app}\CameraDock.exe
SetupIconFile=..\assets\CameraDock.ico
OutputDir=..\artifacts
OutputBaseFilename=CameraDock-Setup-{#AppVersion}-win-x64
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "..\artifacts\CameraDock\CameraDock.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\CameraDock"; Filename: "{app}\CameraDock.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\CameraDock"; Filename: "{app}\CameraDock.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\CameraDock.exe"; Description: "Open CameraDock"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  StartupValue: String;
begin
  if CurUninstallStep = usUninstall then
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'CameraDock', StartupValue) then
      if CompareText(StartupValue, '"' + ExpandConstant('{app}\CameraDock.exe') + '" --background') = 0 then
        RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'CameraDock');
end;
