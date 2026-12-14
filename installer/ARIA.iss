; ARIA -- Windows installer (Inno Setup 7; backward-compatible with 6)
; Build on Windows: scripts\build-windows-installer.ps1 (see installer\README.md)
; Compiles the stage produced by `dotnet publish -r win-x64 --self-contained`
; (publish\win-x64\ARIA\) into ARIA-Setup-win-x64-<version>.exe.

#ifndef AppVersion
  #define AppVersion "0.5.1"
#endif
#ifndef StageDir
  #define StageDir "..\publish\win-x64\ARIA"
#endif

#define MyAppName "ARIA"
#define MyAppExeName "ARIA.App.exe"

[Setup]
AppId={{B7E3F2A1-9C4D-4E85-A6F0-3D2C1B0A9E87}
AppName={#MyAppName}
AppVersion={#AppVersion}
AppPublisher=ARIA
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern dynamic
Compression=lzma2
SolidCompression=yes
LicenseFile=..\LICENSE
OutputDir=..\publish\win-x64\installer
OutputBaseFilename=ARIA-Setup-win-x64-{#AppVersion}
UninstallDisplayIcon={app}\{#MyAppExeName}
CloseApplications=yes
VersionInfoVersion={#AppVersion}
VersionInfoProductVersion={#AppVersion}
VersionInfoCompany=ARIA
VersionInfoDescription=ARIA Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#StageDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
