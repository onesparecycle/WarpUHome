[Setup]
AppId=WarpUHomeNative
AppName=WarpU Home
AppVersion=2026.1227.4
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
SetupLogging=yes

[Files]
Source: "payload\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "WarpU Home"; Flags: dontcreatekey uninstalldeletevalue

[Icons]
Name: "{autoprograms}\WarpU Home"; Filename: "{app}\WarpUHome.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\WarpUHome.exe"; Parameters: "--firewall"; StatusMsg: "Allowing private LAN streaming on this subnet..."; Flags: waituntilterminated
Filename: "{app}\WarpUHome.exe"; WorkingDir: "{app}"; Description: "Start WarpU Home"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{app}\WarpUHome.exe"; Parameters: "--remove-firewall"; Flags: waituntilterminated; RunOnceId: "WarpUHomeRules"
