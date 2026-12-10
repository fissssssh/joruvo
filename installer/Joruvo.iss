; Joruvo installer (Inno Setup 6+).
; Build the portable folder first:  powershell -File ..\publish.ps1 -NoZip
; Then compile this file:           iscc Joruvo.iss
; The result is dist\installer\Joruvo-<version>-setup.exe
; Nightly builds override the version: iscc /DAppVersion=0.7.2-nightly.20261208.42 Joruvo.iss

#define AppName "Joruvo"
#ifndef AppVersion
  #define AppVersion "0.7.2"
#endif
#define AppPublisher "Joruvo"
#define AppExeName "Joruvo.exe"
#define SourceDir "..\dist\Joruvo"

[Setup]
AppId={{7E3C0F0E-6D0B-4A5A-9C62-D0B2B8A3F1C4}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=..\dist\installer
OutputBaseFilename={#AppName}-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
SetupIconFile=..\src\Joruvo.App\Assets\joruvo.ico
UninstallDisplayIcon={app}\{#AppExeName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
LicenseFile=..\LICENSE

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(AppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
