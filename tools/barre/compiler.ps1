# Recompile AstraHub\Assets\barre\AstraBarre.dll (module de la barre des tâches). Demande les outils C++ de Visual Studio.
param([string]$Sortie = (Join-Path $PSScriptRoot '..\..\AstraHub\Assets\barre'), [string]$Travail = (Join-Path $env:TEMP 'astrabarre'))
$ErrorActionPreference = 'Stop'
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'Outils C++ de Visual Studio introuvables.' }
New-Item -ItemType Directory -Force $Travail, $Sortie | Out-Null
$Sortie = (Resolve-Path $Sortie).Path
$bat = Join-Path $Travail 'compiler.cmd'
@"
@call "$vs\VC\Auxiliary\Build\vcvars64.bat" >nul
@cd /d "$Travail"
cl /nologo /std:c++20 /EHsc /O1 /MT /W4 /wd4100 /guard:cf /utf-8 /DUNICODE /D_UNICODE /LD "$PSScriptRoot\barre.cpp" /Fe:"$Sortie\AstraBarre.dll" /link /DEF:"$PSScriptRoot\barre.def" /IMPLIB:"$Travail\barre.lib" /guard:cf /Brepro windowsapp.lib dxguid.lib ole32.lib oleaut32.lib user32.lib
"@ | Set-Content -Encoding ascii $bat
& cmd /c $bat
if ($LASTEXITCODE -ne 0) { throw 'Compilation impossible.' }
Get-Item "$Sortie\AstraBarre.dll" | Select-Object Name, Length
