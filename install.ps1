# Installe AstraHub pour l'utilisateur courant (aucun droit administrateur requis) :
#   - copie .\publish dans %LOCALAPPDATA%\Programs\AstraHub
#   - crée les raccourcis du menu Démarrer et du Bureau
# Désinstallation : powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
param([switch]$Uninstall, [switch]$NoDesktopShortcut)

$ErrorActionPreference = "Stop"
$target = Join-Path $env:LOCALAPPDATA "Programs\AstraHub"
$startMenu = Join-Path ([Environment]::GetFolderPath("Programs")) "AstraHub.lnk"
$desktop = Join-Path ([Environment]::GetFolderPath("DesktopDirectory")) "AstraHub.lnk"

# AstraHub se réduit dans la zone de notification : on lui demande de quitter complètement, puis on attend sa fermeture.
$running = Get-Process AstraHub -ErrorAction SilentlyContinue | Select-Object -First 1
if ($running) { $exe = $running.Path; if (-not $exe) { $exe = Join-Path $PSScriptRoot "publish\AstraHub.exe" }; if (Test-Path $exe) { Start-Process $exe -ArgumentList "--quitter" -Wait }; Get-Process AstraHub -ErrorAction SilentlyContinue | ForEach-Object { $_.WaitForExit(15000) | Out-Null } }

if ($Uninstall) {
    foreach ($p in $startMenu, $desktop) { if (Test-Path $p) { Remove-Item $p -Force } }
    if (Test-Path $target) { Remove-Item $target -Recurse -Force }
    "AstraHub désinstallé. Vos données (réglages, mods, listes) restent dans $env:LOCALAPPDATA\AstraHub ; supprimez ce dossier pour tout effacer."
    "Pensez à désactiver l'anti-pub et les protections anti pop-up DANS l'application avant de désinstaller."
    exit 0
}

$source = Join-Path $PSScriptRoot "publish"
if (-not (Test-Path (Join-Path $source "AstraHub.exe"))) { throw "Lancez d'abord build.ps1 (dossier .\publish introuvable)." }

New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $source "*") $target -Recurse -Force

$shell = New-Object -ComObject WScript.Shell
$links = @($startMenu)
if (-not $NoDesktopShortcut) { $links += $desktop }
foreach ($link in $links) {
    $s = $shell.CreateShortcut($link)
    $s.TargetPath = Join-Path $target "AstraHub.exe"
    $s.WorkingDirectory = $target
    $s.Description = "AstraHub - centre de jeu"
    $s.Save()
}
"AstraHub installé dans $target"
"Raccourcis créés : menu Démarrer" + $(if (-not $NoDesktopShortcut) { " et Bureau" } else { "" })
