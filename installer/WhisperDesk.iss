#ifndef AppVersion
  #error AppVersion must be provided by scripts/build-installer.ps1
#endif

#ifndef AppVersionNumeric
  #error AppVersionNumeric must be provided by scripts/build-installer.ps1
#endif

#ifndef SourceDir
  #error SourceDir must be provided by scripts/build-installer.ps1
#endif

[Setup]
AppId={{E67E694A-20F1-4870-9F20-529EE6904C04}
AppName=WhisperDesk
AppVersion={#AppVersion}
AppPublisher=WhisperDesk
AppMutex=WhisperDesk.SingleInstance.v1
VersionInfoVersion={#AppVersionNumeric}
DefaultDirName={autopf}\WhisperDesk
DefaultGroupName=WhisperDesk
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputBaseFilename=WhisperDesk-Setup-{#AppVersion}
SetupIconFile=..\src\WhisperDesk.App\Assets\whisperdesk.ico
UninstallDisplayIcon={app}\WhisperDesk.App.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\WhisperDesk"; Filename: "{app}\WhisperDesk.App.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\WhisperDesk"; Filename: "{app}\WhisperDesk.App.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\WhisperDesk.App.exe"; Description: "Launch WhisperDesk"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Deliberately empty. User recordings, transcripts, models, settings, and logs live under
; %LOCALAPPDATA%\WhisperDesk and must survive application uninstall and upgrade.
