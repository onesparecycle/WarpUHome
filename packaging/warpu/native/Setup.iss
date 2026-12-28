[Setup]
AppId=WarpUHomeNative
AppName=WarpU Home
AppVersion=2026.1228.11
DefaultDirName={autopf}\WarpU Home
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
AllowNoIcons=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
UninstallDisplayIcon={app}\WarpUHome.exe
OutputBaseFilename=WarpU-Home-Setup-x64
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
DisableWelcomePage=yes
DisableReadyPage=yes
SetupLogging=yes

[Files]
Source: "payload\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "WarpU Home"; Flags: dontcreatekey uninsdeletevalue

[Icons]
Name: "{autoprograms}\WarpU Home"; Filename: "{app}\WarpUHome.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\WarpUHome.exe"; Parameters: "--firewall"; StatusMsg: "Allowing private LAN streaming on this subnet..."; Flags: waituntilterminated
Filename: "{app}\WarpUHome.exe"; WorkingDir: "{app}"; Parameters: "--setup={code:StartTime}"; Description: "Start WarpU Home"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{app}\WarpUHome.exe"; Parameters: "--remove-firewall"; Flags: waituntilterminated; RunOnceId: "WarpUHomeRules"

[Code]
var
  Started: Cardinal;

function ReadTick: Cardinal;
  external 'GetTickCount@kernel32.dll stdcall';

function InitializeSetup(): Boolean;
begin
  Started := ReadTick();
  Result := True;
end;

function StartTime(Param: String): String;
begin
  Result := IntToStr(Int64(Started));
end;
