; Joruvo installer (Inno Setup 6+).
; Build the portable folder first:  powershell -File ..\publish.ps1 -NoZip
; Then compile this file:           iscc Joruvo.iss
; The result is dist\installer\Joruvo-<version>-setup.exe
; Nightly builds override the version: iscc /DAppVersion=0.7.2-nightly.20261208.42 Joruvo.iss

#define AppName "Joruvo"
#ifndef AppVersion
  #define AppVersion "0.7.3"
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

[Code]
function HasBundledAdb(AppDir: String): Boolean;
begin
  Result :=
    FileExists(AppDir + '\tools\adb\adb.exe') or
    FileExists(AppDir + '\tools\platform-tools\adb.exe') or
    FileExists(AppDir + '\platform-tools\adb.exe');
end;

function StopBundledAdb(AppDir: String): Boolean;
var
  ScriptPath: String;
  StopAdbScript: String;
  ResultCode: Integer;
begin
  Result := False;
  { Stops adb processes whose executable lives under the app folder. The bundled adb server keeps
    tools\adb\adb.exe open and blocks replacing the program folder; adb from an Android SDK
    elsewhere does not lock it and is left alone. }
  StopAdbScript :=
    'param([string]$Root); ' +
    '$r = $Root.TrimEnd([char]92) + [char]92; ' +
    '$d = (Get-Date).AddSeconds(8); ' +
    'while ($true) { ' +
    '$p = @(Get-Process -Name adb -ErrorAction SilentlyContinue | Where-Object { ' +
    '$x = $null; try { $x = $_.Path } catch {}; ' +
    '$x -and $x.StartsWith($r, [System.StringComparison]::OrdinalIgnoreCase) }); ' +
    'if ($p.Count -eq 0) { exit 0 }; ' +
    '$p | ForEach-Object { Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }; ' +
    'if ((Get-Date) -ge $d) { exit 1 }; ' +
    'Start-Sleep -Milliseconds 250 }';

  ScriptPath := ExpandConstant('{tmp}\joruvo-stop-adb.ps1');
  if not SaveStringToFile(ScriptPath, StopAdbScript, False) then
    exit;

  if Exec(
      'powershell.exe',
      '-NoProfile -ExecutionPolicy Bypass -File "' + ScriptPath + '" "' + AppDir + '"',
      ExpandConstant('{tmp}'),
      SW_HIDE,
      ewWaitUntilTerminated,
      ResultCode) then
    Result := ResultCode = 0;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  AppDir: String;
begin
  Result := '';
  AppDir := ExpandConstant('{app}');
  if HasBundledAdb(AppDir) and (not StopBundledAdb(AppDir)) then
    Result := '安装程序无法结束 Joruvo 使用的 adb，程序文件可能仍被占用。请关闭 Joruvo（包括以管理员身份运行的实例）以及正在使用 adb 的程序后重试。';
end;
