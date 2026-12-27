# Recompile AstraHub\Assets\son\AstraSon.dll (moteur de son). Demande les outils C++ de Visual Studio et le SDK de Windows.
# -Essais : compile et lance aussi essai.exe, qui contrôle le moteur sans toucher au son du PC.
param([string]$Sortie = (Join-Path $PSScriptRoot '..\..\AstraHub\Assets\son'), [string]$Travail = (Join-Path $env:TEMP 'astrason'), [switch]$Essais)
$ErrorActionPreference = 'Stop'
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'Outils C++ de Visual Studio introuvables.' }
New-Item -ItemType Directory -Force $Travail, $Sortie | Out-Null
$Sortie = (Resolve-Path $Sortie).Path
$bat = Join-Path $Travail 'compiler.cmd'
$drapeaux = '/nologo /std:c++20 /EHsc /O2 /MT /W4 /wd4100 /wd4324 /wd4815 /guard:cf /utf-8 /DUNICODE /D_UNICODE /DNOMINMAX'
$lignes = @("@call `"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul 2>nul", "@cd /d `"$Travail`"",
  "cl $drapeaux /LD `"$PSScriptRoot\son.cpp`" /Fe:`"$Sortie\AstraSon.dll`" /link /DEF:`"$PSScriptRoot\son.def`" /IMPLIB:`"$Travail\son.lib`" /guard:cf /Brepro /NODEFAULTLIB:atls.lib audiobaseprocessingobject.lib audiomediatypecrt.lib ole32.lib advapi32.lib user32.lib propsys.lib",
  '@if errorlevel 1 exit /b 1')
if ($Essais) { $lignes += @("cl $drapeaux `"$PSScriptRoot\essai.cpp`" /Fe:`"$Travail\essai.exe`" /link /NODEFAULTLIB:atls.lib audiomediatypecrt.lib ole32.lib user32.lib", '@if errorlevel 1 exit /b 1', "`"$Travail\essai.exe`" `"$Sortie\AstraSon.dll`"") }
$lignes | Set-Content -Encoding ascii $bat
& cmd /c $bat
if ($LASTEXITCODE -ne 0) { throw 'Compilation ou essais en erreur.' }
Get-Item "$Sortie\AstraSon.dll" | Select-Object Name, Length
