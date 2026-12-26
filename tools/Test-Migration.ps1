# Deux révisions épinglées par checks.yml, sur une machine jetable uniquement.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'Machine Windows GitHub hébergée requise'
}
$dir = Join-Path $env:ProgramFiles AstraHub
$data = Join-Path $env:LOCALAPPDATA AstraHub
$key = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F0B7C1E-5B7A-4E0E-9B1B-A57A4B0C2D11}_is1'
if ((Test-Path $dir) -or (Test-Path $data) -or (Test-Path $key) -or (Get-Process AstraHub -ErrorAction Ignore)) {
    throw 'Installation ou profil existant'
}
$iscc = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Inno Setup 6\ISCC.exe'
if (!(Test-Path $iscc)) {
    choco install innosetup --no-progress -y
    if ($LASTEXITCODE) { throw 'Inno Setup' }
}
function Invoke-Setup([string]$File) {
    $proc = Start-Process -FilePath $File -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -WindowStyle Hidden -PassThru
    if (!$proc.WaitForExit(120000) -or $proc.ExitCode -ne 0) { throw "Échec de $File ($($proc.ExitCode))" }
}
function Confirm-Profile {
    $settings = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json
    if ($settings.CloseToTray -ne $false -or $settings.DownloadCovers -ne $false -or $settings.Journal -ne $false) {
        throw 'Réglages perdus'
    }
}
function Test-Install([string]$Source, [string]$Version) {
    Write-Host "Compilation et installation $Version"
    dotnet publish "$Source/AstraHub/AstraHub.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile=false -p:DebugType=none -o "$Source/publish-setup" -nologo
    if ($LASTEXITCODE) { throw 'Publication locale' }
    & $iscc /Q "$Source/installer/AstraHub.iss"
    if ($LASTEXITCODE) { throw 'Compilation Inno Setup' }
    Invoke-Setup "$Source/installer/Output/AstraHub-Setup-$Version.exe"
    $exe = "$dir\AstraHub.exe"
    if ((Get-Item $exe).VersionInfo.ProductVersion -ne $Version -or (Get-ItemProperty $key).DisplayVersion -ne $Version) {
        throw "Version installée incorrecte ($Version)"
    }
    $files = Get-ChildItem "$Source/publish-setup" -File | Where-Object Extension -In '.exe','.dll'
    foreach ($file in $files) {
        $target = Join-Path $dir $file.Name
        if ((Get-FileHash $target).Hash -ne (Get-FileHash $file.FullName).Hash) { throw "Contenu incorrect $target" }
        $acl = Get-Acl $target
        $users = $acl.GetAccessRules($true,$true,[System.Security.Principal.SecurityIdentifier]) |
            Where-Object { $_.IdentityReference.Value -eq 'S-1-5-32-545' -and $_.AccessControlType -eq 'Allow' }
        if (!$acl.AreAccessRulesProtected -or !$users -or ($users | Where-Object { $_.FileSystemRights -band [System.Security.AccessControl.FileSystemRights]::WriteData })) {
            throw "Permissions incorrectes $target"
        }
    }
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    do {
        Start-Sleep -Milliseconds 400
        $app = Get-Process AstraHub -ErrorAction Ignore | Where-Object { $_.Path -eq $exe -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1
    } until ($app -or [DateTime]::UtcNow -gt $deadline)
    if (!$app) { throw 'Relance automatique absente' }
    # L'installeur a créé le processus. Garder son handle ouvert avant de demander
    # la fermeture pour pouvoir lire son code de sortie après sa disparition.
    $null = $app.Handle
    Write-Host "Processus $($app.Id), fenêtre $($app.MainWindowHandle), version $Version"
    if (!$app.WaitForInputIdle(30000)) { throw "Fenêtre non prête en $Version" }
    if (!$app.CloseMainWindow()) { throw "Fermeture refusée en $Version" }
    if (!$app.WaitForExit(45000)) { throw "Délai de fermeture dépassé en $Version" }
    if ($app.ExitCode -ne 0) { throw "Sortie de $Version avec le code [$($app.ExitCode)]" }
    Confirm-Profile
    Write-Host "$Version validée, $($files.Count) fichiers contrôlés, relance et fermeture réussies"
}
New-Item -ItemType Directory -Path $data | Out-Null
@{
    FirstRunDone=$true; AutoElevate=$false; CloseToTray=$false; TrayHint=$false; DownloadCovers=$false
    Journal=$false; ScanSteam=$false; ScanStores=$false
    Updates=@{Check=$false}; Emu=@{AutoManage=$false}
} | ConvertTo-Json | Set-Content "$data\settings.json" -Encoding utf8
Test-Install before '2.32.1'
# Icône du Bureau restée sur une ancienne copie, comme après le passage de C:\AstraHub à Program Files.
# Un autre raccourci, vers un programme qui n'est pas AstraHub, ne doit pas bouger.
$old = Join-Path $env:SystemDrive 'AstraHub'
if (Test-Path $old) { throw 'Ancienne copie déjà présente' }
New-Item -ItemType Directory -Path $old | Out-Null
Copy-Item "$dir\AstraHub.exe" $old
$shell = New-Object -ComObject WScript.Shell
$icon = Join-Path ([Environment]::GetFolderPath('Desktop')) 'AstraHub.lnk'
$link = $shell.CreateShortcut($icon)
$link.TargetPath = "$old\AstraHub.exe"
$link.WorkingDirectory = $old
$link.Save()
$otherIcon = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Bloc-notes.lnk'
$link = $shell.CreateShortcut($otherIcon)
$link.TargetPath = "$env:SystemRoot\System32\notepad.exe"
$link.Save()
Test-Install candidate '2.32.2'
$target = $shell.CreateShortcut($icon).TargetPath
if ($target -ne "$dir\AstraHub.exe") { throw "Icône du Bureau toujours sur une ancienne copie : $target" }
if ($shell.CreateShortcut($otherIcon).TargetPath -ne "$env:SystemRoot\System32\notepad.exe") { throw 'Raccourci étranger modifié' }
if (!(Test-Path "$old\AstraHub.exe")) { throw 'Ancienne copie supprimée' }
Write-Host 'Icône du Bureau redirigée vers la version installée'
Invoke-Setup "$dir\unins000.exe"
if ((Test-Path $key) -or (Test-Path "$dir\AstraHub.exe") -or (Test-Path "$dir\*.dll")) { throw 'Désinstallation incomplète' }
Confirm-Profile
Write-Host 'Migration et désinstallation validées, profil conservé'
