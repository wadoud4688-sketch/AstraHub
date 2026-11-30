# Compile AstraHub en un seul fichier .exe dans .\publish
#
#   powershell -ExecutionPolicy Bypass -File build.ps1                  -> AstraHub.exe léger (nécessite le runtime .NET 10 Desktop)
#   powershell -ExecutionPolicy Bypass -File build.ps1 -SelfContained   -> AstraHub.exe autonome (~70 Mo, aucun prérequis ; télécharge le runtime via NuGet)
param([switch]$SelfContained)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$out = Join-Path $root "publish"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "Le SDK .NET 10 est introuvable. Installez-le : winget install Microsoft.DotNet.SDK.10"
}
if (-not (Test-Path (Join-Path $root "AstraHub\Assets\app.ico"))) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "tools\make-icon.ps1")
}

# AstraHub se réduit dans la zone de notification : on lui demande de quitter complètement, puis on attend sa fermeture.
$running = Get-Process AstraHub -ErrorAction SilentlyContinue | Select-Object -First 1
if ($running) { $exe = $running.Path; if (-not $exe) { $exe = Join-Path $PSScriptRoot "publish\AstraHub.exe" }; if (Test-Path $exe) { Start-Process $exe -ArgumentList "--quitter" -Wait }; Get-Process AstraHub -ErrorAction SilentlyContinue | ForEach-Object { $_.WaitForExit(15000) | Out-Null } }
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

$sc = if ($SelfContained) { "true" } else { "false" }
$publishArgs = @(
    "publish", (Join-Path $root "AstraHub\AstraHub.csproj"),
    "-c", "Release", "-r", "win-x64", "--self-contained", $sc,
    "-p:PublishSingleFile=true", "-p:DebugType=none", "-o", $out, "-nologo", "-v", "q"
)
if ($SelfContained) { $publishArgs += @("-p:IncludeNativeLibrariesForSelfExtract=true", "-p:EnableCompressionInSingleFile=true") }
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "La compilation a échoué." }

$exe = Join-Path $out "AstraHub.exe"
"OK : $exe ($([math]::Round((Get-Item $exe).Length / 1MB, 1)) Mo)"
"Installer : powershell -ExecutionPolicy Bypass -File install.ps1"
