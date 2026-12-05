; Script Inno Setup : produit installer\Output\AstraHub-Setup-<version>.exe (installeur public, sans prérequis)
; 1) Publier en autonome (runtime .NET inclus) dans ..\publish-setup :
;    dotnet publish AstraHub -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
;      -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish-setup
; 2) Installer Inno Setup :  winget install JRSoftware.InnoSetup
; 3) Compiler :              iscc installer\AstraHub.iss

[Setup]
AppId={{6F0B7C1E-5B7A-4E0E-9B1B-A57A4B0C2D11}
AppName=AstraHub
AppVersion=1.65
AppPublisher=AstraHub
DefaultDirName={autopf}\AstraHub
DefaultGroupName=AstraHub
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=AstraHub-Setup-{#SetupSetting("AppVersion")}
VersionInfoVersion=1.6.5
UninstallDisplayName=AstraHub
SetupIconFile=..\AstraHub\Assets\app.ico
UninstallDisplayIcon={app}\AstraHub.exe
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
WizardStyle=modern

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\publish-setup\AstraHub.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\AstraHub"; Filename: "{app}\AstraHub.exe"
Name: "{autodesktop}\AstraHub"; Filename: "{app}\AstraHub.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\AstraHub.exe"; Description: "{cm:LaunchProgram,AstraHub}"; Flags: nowait postinstall skipifsilent shellexec
; Mise à jour depuis AstraHub (installation silencieuse) : AstraHub se rouvre de lui-même.
Filename: "{app}\AstraHub.exe"; Flags: nowait runasoriginaluser; Check: WizardSilent
