#define AppExe "MultiCodexPets.exe"
#define X64 "..\dist\windows-x64\" + AppExe
#define Arm "..\dist\windows-arm64\" + AppExe
#define Version GetVersionNumbersString(X64)
#if Version != GetVersionNumbersString(Arm)
  #error "Publish matching x64 and ARM64 versions before packaging."
#endif

[Setup]
AppId=MultiCodexPets
AppName=Multi Codex Pets
AppVersion={#Version}
VersionInfoVersion={#Version}
DefaultDirName={localappdata}\Programs\Multi Codex Pets
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible or arm64
ArchitecturesInstallIn64BitMode=x64compatible or arm64
MinVersion=10.0
WizardStyle=modern
DisableProgramGroupPage=yes
SetupIconFile=App\app.ico
UninstallDisplayIcon={app}\{#AppExe}
OutputDir=..\dist
OutputBaseFilename=MultiCodexPets-Setup
; Both self-contained .NET executables are already compressed.
Compression=none

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#X64}"; DestDir: "{app}"; Check: not IsArm64
Source: "{#Arm}"; DestDir: "{app}"; Check: IsArm64
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Multi Codex Pets"; Filename: "{app}\{#AppExe}"
Name: "{userdesktop}\Multi Codex Pets"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,Multi Codex Pets}"; Flags: nowait postinstall skipifsilent
