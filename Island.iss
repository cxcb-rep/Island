#define AppVersion "1.3.0"
[Setup]
AppId={{4B2D04F0-7268-4F86-9DF6-6841D087C4AE}
AppName=Island
AppVersion={#AppVersion}
AppPublisher=cxcb-rep
VersionInfoDescription=Island {#AppVersion} — установка виджетов для Windows
AppSupportURL=https://github.com/cxcb-rep/Island/issues
AppPublisherURL=https://github.com/cxcb-rep/Island
DefaultDirName={localappdata}\Programs\Island
DefaultGroupName=Island
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0.17763
OutputDir=bin
OutputBaseFilename=Island-Setup
SetupIconFile=assets\Island.ico
UninstallDisplayIcon={app}\Island.exe
VersionInfoVersion={#AppVersion}.0
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
UsePreviousTasks=no

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; Flags: unchecked
Name: "autostart"; Description: "Запускать Island при входе в Windows"; Flags: unchecked

[Files]
Source: "examples\Example-Widget.json"; DestDir: "{app}\examples"; Flags: ignoreversion
Source: "examples\Set-IslandAgent.ps1"; DestDir: "{app}\examples"; Flags: ignoreversion
Source: "bin\Island.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "assets\fonts\LICENSE.txt"; DestDir: "{app}"; DestName: "Inter-LICENSE.txt"; Flags: ignoreversion
Source: "LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Island"; Filename: "{app}\Island.exe"
Name: "{autodesktop}\Island"; Filename: "{app}\Island.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "IslandDesktop"; ValueData: """{app}\Island.exe"""; Tasks: autostart

[Run]
Filename: "{app}\Island.exe"; Description: "Открыть настройки Island"; Parameters: "--settings"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Value: String;
begin
  if CurUninstallStep = usUninstall then
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'IslandDesktop', Value) then
      if CompareText(Value, '"' + ExpandConstant('{app}\Island.exe') + '"') = 0 then
        RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'IslandDesktop');
end;
