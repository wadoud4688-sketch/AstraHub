# Construit une version d'AstraHub sur cet ordinateur et la signe : setup, signature et zip. Rien n'est publié.
#   powershell -ExecutionPolicy Bypass -File tools\Preparer-Version.ps1            version à publier : le code doit être celui enregistré dans git
#   powershell -ExecutionPolicy Bypass -File tools\Preparer-Version.ps1 -Essai     essai, avec les changements en cours
param([switch]$Essai)
$ErrorActionPreference = 'Stop'
$racine = Split-Path $PSScriptRoot
Set-Location $racine
$version = [regex]::Match((Get-Content AstraHub\AstraHub.csproj -Raw), '<InformationalVersion>([^<]+)<').Groups[1].Value
if ((Get-Content installer\AstraHub.iss -Raw) -notmatch "AppVersion=$([regex]::Escape($version))\s") { throw "AstraHub.iss n'est pas en version $version" }
# Le setup signé doit correspondre au code publié, sans fichier oublié ni changement en cours.
$enCours = @(git status --porcelain)
if ($LASTEXITCODE) { throw 'git' }
if ($enCours.Count -and !$Essai) { throw "$($enCours.Count) fichier(s) modifié(s) : enregistrez-les dans git, ou lancez avec -Essai." }
$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (!$iscc) { throw 'Inno Setup 6 manque : winget install JRSoftware.InnoSetup' }
$node = (Get-Command node -ErrorAction Ignore).Source
if (!$node) { $node = "$env:LOCALAPPDATA\Programs\Microsoft VS Code\Code.exe"; $env:ELECTRON_RUN_AS_NODE = '1' }
if (!(Test-Path $node)) { throw 'Node.js ou Visual Studio Code est nécessaire pour signer.' }

if (Test-Path publish-setup) { Remove-Item publish-setup -Recurse -Force }   # un vieux fichier ne part jamais dans le setup
dotnet publish AstraHub\AstraHub.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile=false -p:DebugType=none -o publish-setup -nologo -v q
if ($LASTEXITCODE) { throw 'Compilation' }
if ((Get-Item publish-setup\AstraHub.exe).VersionInfo.ProductVersion -ne $version) { throw "AstraHub.exe n'est pas en $version" }
& $iscc /Q installer\AstraHub.iss
if ($LASTEXITCODE) { throw 'Inno Setup' }
$setup = "installer\Output\AstraHub-Setup-$version.exe"; $zip = "installer\Output\AstraHub-$version-portable.zip"
Compress-Archive -Path publish-setup\AstraHub.exe, publish-setup\*.dll, README.md -DestinationPath $zip -Force
if (Test-Path "$setup.sig") { Remove-Item "$setup.sig" }
& $node tools\AstraBlockerYouTube\signer.cjs maj $setup 2>&1 | Out-Host   # « | » : PowerShell attend la fin, même avec Code.exe
if (!(Test-Path "$setup.sig")) { throw "Le setup n'est pas signé." }
if ($Essai) { Write-Host "Essai : ce setup contient des changements non enregistrés, ne le publiez pas."; return }
Write-Host @"
Version $version prête. Une fois l'étiquette v$version envoyée et les tests de GitHub passés :
  gh release upload v$version "$setup" "$setup.sig" "$zip" --clobber
  gh release edit v$version --draft=false --latest
"@
