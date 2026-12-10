; Script Inno Setup : produit installer\Output\AstraHub-Setup-<version>.exe (installeur public, sans prérequis)
; 1) Publier en autonome (runtime .NET inclus) dans ..\publish-setup :
;    dotnet publish AstraHub -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
;      -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=false -p:DebugType=none -o publish-setup
; 2) Installer Inno Setup :  winget install JRSoftware.InnoSetup
; 3) Compiler :              iscc installer\AstraHub.iss

[Setup]
AppId={{6F0B7C1E-5B7A-4E0E-9B1B-A57A4B0C2D11}
AppName=AstraHub
AppVersion=2.17
AppPublisher=AstraHub
DefaultDirName={autopf}\AstraHub
DefaultGroupName=AstraHub
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=AstraHub-Setup-{#SetupSetting("AppVersion")}
VersionInfoVersion=2.1.7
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
Source: "..\publish-setup\AstraHub.exe"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: LockExe
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\AstraHub"; Filename: "{app}\AstraHub.exe"
Name: "{autodesktop}\AstraHub"; Filename: "{app}\AstraHub.exe"; Tasks: desktopicon; Check: WantDesktopIcon

[Registry]
; Pont AstraBlocker : AstraHub le déclare lui-même aux navigateurs (registre de l'utilisateur) ; retiré à la désinstallation.
Root: HKCU; Subkey: "Software\Google\Chrome\NativeMessagingHosts\com.astrahub.astrablocker"; Flags: uninsdeletekey dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Edge\NativeMessagingHosts\com.astrahub.astrablocker"; Flags: uninsdeletekey dontcreatekey
Root: HKCU; Subkey: "Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\com.astrahub.astrablocker"; Flags: uninsdeletekey dontcreatekey

[Run]
Filename: "{app}\AstraHub.exe"; Description: "{cm:LaunchProgram,AstraHub}"; Flags: nowait postinstall skipifsilent shellexec
; Mise à jour depuis AstraHub (installation silencieuse) : AstraHub se rouvre de lui-même.
Filename: "{app}\AstraHub.exe"; Flags: nowait runasoriginaluser; Check: WizardSilent

[Code]
// Un seul raccourci sur le Bureau. Une ancienne installation (install.ps1) en a mis un sur le Bureau de l'utilisateur :
// on n'en ajoute pas un second sur le Bureau commun (avant, chaque mise à jour le recréait : deux icônes AstraHub).
// Et une mise à jour automatique ne recrée pas un raccourci que l'utilisateur a supprimé.
function DesktopIconWanted(UserLink, CommonLink: String; Silent: Boolean): Boolean;
var
  Uninstall: String;
begin
  if FileExists(UserLink) then
    Result := False
  else if Silent and RegQueryStringValue(HKLM,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F0B7C1E-5B7A-4E0E-9B1B-A57A4B0C2D11}_is1', 'UninstallString', Uninstall) then
    Result := FileExists(CommonLink)
  else
    Result := True;
end;

function WantDesktopIcon(): Boolean;
begin
  Result := DesktopIconWanted(ExpandConstant('{userdesktop}\AstraHub.lnk'), ExpandConstant('{commondesktop}\AstraHub.lnk'), WizardSilent());
end;

// AstraHub tourne en administrateur : son exécutable ne doit être modifiable que par les administrateurs. Sinon, dans
// un dossier ouvert en écriture à tous (C:\AstraHub hérite des droits de C:\), n'importe quel programme sans droits
// pourrait le remplacer et obtenir l'administrateur au lancement suivant. Seul le fichier est verrouillé : le dossier
// et ses autres sous-dossiers gardent leurs droits. icacls est l'outil de Windows (System32).
procedure LockExe();
var
  Code: Integer;
  Exe: String;
begin
  Exe := '"' + ExpandConstant('{app}\AstraHub.exe') + '"';
  // 1) droits remis à ceux hérités (efface tout droit nominatif) ; 2) héritage coupé : administrateurs et système en
  // contrôle total, utilisateurs en lecture et exécution seulement.
  Exec(ExpandConstant('{sys}\icacls.exe'), Exe + ' /reset', '', SW_HIDE, ewWaitUntilTerminated, Code);
  if not Exec(ExpandConstant('{sys}\icacls.exe'),
    Exe + ' /inheritance:r /grant:r *S-1-5-32-544:F *S-1-5-18:F *S-1-5-32-545:RX',
    '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    Log('Verrouillage de AstraHub.exe impossible (code ' + IntToStr(Code) + ')');
end;
