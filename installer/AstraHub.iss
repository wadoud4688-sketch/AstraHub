; Script Inno Setup : produit installer\Output\AstraHub-Setup-<version>.exe (installeur public, sans prérequis)
; 1) Publier en autonome (runtime .NET inclus) dans ..\publish-setup :
;    dotnet publish AstraHub -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
;      -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile=false -p:DebugType=none -o publish-setup
;    (bibliothèques natives à part, à côté de l'exe : jamais extraites dans %TEMP%)
; 2) Installer Inno Setup :  winget install JRSoftware.InnoSetup
; 3) Compiler :              iscc installer\AstraHub.iss

[Setup]
AppId={{6F0B7C1E-5B7A-4E0E-9B1B-A57A4B0C2D11}
AppName=AstraHub
AppVersion=2.40
AppPublisher=AstraHub
DefaultDirName={autopf}\AstraHub
DefaultGroupName=AstraHub
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=AstraHub-Setup-{#SetupSetting("AppVersion")}
VersionInfoVersion=2.4.0.0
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
Source: "..\publish-setup\AstraHub.exe"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: LockFile
; Bibliothèques natives de WPF, à côté d'AstraHub.exe et verrouillées comme lui. Jusqu'à la 2.22, elles étaient extraites
; dans %TEMP%\.net\AstraHub, où n'importe quel programme pouvait les remplacer avant qu'AstraHub (administrateur) les charge.
Source: "..\publish-setup\*.dll"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: LockFile
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\AstraHub"; Filename: "{app}\AstraHub.exe"
Name: "{group}\AstraHub en arrière-plan"; Filename: "{app}\AstraHub.exe"; Parameters: "--background"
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

[UninstallRun]
; Moteur de son : débranché de toutes les sorties, valeurs d'origine de Windows remises, module effacé.
Filename: "{app}\AstraHub.exe"; Parameters: "--son-retirer"; Flags: runhidden waituntilterminated; RunOnceId: "MoteurDeSon"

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

// Une mise à jour peut changer de dossier (C:\AstraHub vers Program Files depuis la 2.23). Les raccourcis déjà posés
// ouvraient alors l'ancienne copie, qui proposait la même mise à jour à chaque lancement. Un raccourci AstraHub vers une
// copie absente ou plus ancienne est redirigé ; une copie égale ou plus récente, ou un autre programme, n'est pas touché.
function OldCopy(Target, Installed: String): Boolean;
var
  OldMS, OldLS, NewMS, NewLS: Cardinal;
begin
  Result := False;
  if (CompareText(ExtractFileName(Target), 'AstraHub.exe') <> 0) or (CompareText(Target, Installed) = 0) then
    Exit;
  if not FileExists(Target) then
    Result := True
  else if GetVersionNumbers(Target, OldMS, OldLS) and GetVersionNumbers(Installed, NewMS, NewLS) then
    Result := (OldMS < NewMS) or ((OldMS = NewMS) and (OldLS < NewLS));
end;

procedure RedirectShortcut(Link, Installed: String);
var
  Shell, Shortcut: Variant;
  Target: String;
begin
  if not FileExists(Link) then
    Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Shortcut := Shell.CreateShortcut(Link);
    Target := Shortcut.TargetPath;
    if not OldCopy(Target, Installed) then
      Exit;
    Shortcut.TargetPath := Installed;
    Shortcut.WorkingDirectory := ExtractFileDir(Installed);
    Shortcut.Save;
    Log('Raccourci redirigé : ' + Link + ' (avant : ' + Target + ')');
  except
    Log('Raccourci non redirigé : ' + Link + ' (' + GetExceptionMessage + ')');
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Installed: String;
begin
  if CurStep <> ssPostInstall then
    Exit;
  Installed := ExpandConstant('{app}\AstraHub.exe');
  RedirectShortcut(ExpandConstant('{userdesktop}\AstraHub.lnk'), Installed);
  RedirectShortcut(ExpandConstant('{commondesktop}\AstraHub.lnk'), Installed);
  RedirectShortcut(ExpandConstant('{userappdata}\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar\AstraHub.lnk'), Installed);
end;

// AstraHub tourne en administrateur : son exécutable et ses bibliothèques ne doivent être modifiables que par les
// administrateurs. Sinon, dans un dossier ouvert en écriture à tous (C:\AstraHub hérite des droits de C:\), n'importe
// quel programme sans droits pourrait les remplacer et obtenir l'administrateur au lancement suivant. Seuls les fichiers
// sont verrouillés : le dossier et ses autres sous-dossiers gardent leurs droits (AstraHub signale un tel dossier, et sa
// mise à jour suivante s'installe dans Program Files). icacls est l'outil de Windows (System32).
procedure LockFile();
var
  Code: Integer;
  Exe: String;
begin
  Exe := '"' + ExpandConstant(CurrentFileName) + '"';
  // 1) droits remis à ceux hérités (efface tout droit nominatif) ; 2) héritage coupé : administrateurs et système en
  // contrôle total, utilisateurs en lecture et exécution seulement.
  Exec(ExpandConstant('{sys}\icacls.exe'), Exe + ' /reset', '', SW_HIDE, ewWaitUntilTerminated, Code);
  if not Exec(ExpandConstant('{sys}\icacls.exe'),
    Exe + ' /inheritance:r /grant:r *S-1-5-32-544:F *S-1-5-18:F *S-1-5-32-545:RX',
    '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    Log('Verrouillage de ' + Exe + ' impossible (code ' + IntToStr(Code) + ')');
end;
