# Test externe de l'exécutable sur une machine Windows éphémère, sans profil utilisateur existant.
param([Parameter(Mandatory)][string]$Executable)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Ce scénario nécessite une machine GitHub hébergée et jetable.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$dir = Join-Path $env:LOCALAPPDATA 'AstraHub'
if ((Test-Path "$dir/settings.json") -or (Get-Process AstraHub -ErrorAction SilentlyContinue)) {
    throw 'Profil ou instance existante'
}
New-Item -ItemType Directory -Force $dir | Out-Null
$settings = @{
    FirstRunDone=$true; AutoElevate=$false; CloseToTray=$false; TrayHint=$false; DownloadCovers=$false
    ScanSteam=$false; ScanStores=$false; Updates=@{Check=$false}; Emu=@{AutoManage=$false}
}
$settings | ConvertTo-Json | Set-Content "$dir/settings.json" -Encoding UTF8

function Find-ElementById([string]$Id) {
    $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}
function Wait-ForElement([string]$Id) {
    $deadline = [DateTime]::UtcNow.AddSeconds(12)
    do {
        if ($app.HasExited) { throw "Process stopped before $Id" }
        $element = Find-ElementById $Id
        if ($element -and -not $element.Current.IsOffscreen) { return $element }
        Start-Sleep -Milliseconds 80
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "UI element missing: $Id"
}
function Confirm-CleanExit {
    if (-not $app.WaitForExit(20000) -or $app.ExitCode -ne 0) { throw 'Unclean exit' }
    if (Select-String -Quiet -Encoding UTF8 -Path "$dir/astrahub.log" -Pattern 'Exception non g.r.e|Erreur fatale') { throw 'Unhandled exception recorded' }
}
function Send-InstanceRequest([string]$Argument) {
    $request = Start-Process -FilePath (Resolve-Path $Executable).Path -ArgumentList $Argument -PassThru
    try {
        if (-not $request.WaitForExit(15000) -or $request.ExitCode -ne 0) {
            throw "Secondary process failed: $Argument"
        }
    } finally {
        if (-not $request.HasExited) { $request.Kill(); $request.WaitForExit() }
        $request.Dispose()
    }
}
function Wait-ForWindowState([bool]$Visible) {
    $wait = [Diagnostics.Stopwatch]::StartNew()
    do {
        $app.Refresh()
        if ($app.HasExited) { throw 'Original process exited during tray test' }
        if (($app.MainWindowHandle -ne [IntPtr]::Zero) -eq $Visible) { return }
        Start-Sleep -Milliseconds 100
    } while ($wait.Elapsed.TotalSeconds -lt 12)
    throw "Unexpected window visibility, expected visible=$Visible"
}
function Test-RenderingSetting([bool]$Expected) {
    $button = Wait-ForElement 'SettingsIcon'
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    # L'option peut se trouver plus bas dans la page, hors de la zone visible.
    $deadline = [DateTime]::UtcNow.AddSeconds(12)
    do {
        Start-Sleep -Milliseconds 100
        $toggle = Find-ElementById 'SoftwareToggle'
    } until ($toggle -or [DateTime]::UtcNow -gt $deadline)
    if (-not $toggle) { throw 'Software rendering option missing' }
    $control = $toggle.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    if (($control.Current.ToggleState -eq [Windows.Automation.ToggleState]::On) -ne $Expected) {
        throw 'Unexpected rendering setting at startup'
    }
    $control.Toggle()
}
function Test-DesktopLaunch([switch]$Relaunch, [switch]$Tray, [switch]$Software, [switch]$ColdQuit) {
    $ready = 'Moteur pr.t sans tableau de bord'
    if ($Tray) { $previous = @(Select-String -Path "$dir/astrahub.log" -Pattern $ready -Encoding UTF8).Count }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $launchArgs = if ($Tray) { '--no-elevate --background' } else { '--no-elevate' }
    $app = Start-Process -FilePath (Resolve-Path $Executable).Path -ArgumentList $launchArgs -PassThru
    try {
        if ($Tray) {
            # Ne pas confondre un démarrage lent avec une session prête sans fenêtre.
            do {
                Start-Sleep -Milliseconds 200
                $app.Refresh()
                if ($app.HasExited -or $app.MainWindowHandle -ne [IntPtr]::Zero -or $clock.Elapsed.TotalSeconds -gt 40) {
                    throw 'Background engine failed to start without a dashboard'
                }
            } until (@(Select-String -Path "$dir/astrahub.log" -Pattern $ready -Encoding UTF8).Count -gt $previous)
            if ($ColdQuit) {
                Send-InstanceRequest '--quitter'
                Confirm-CleanExit
                Write-Host 'Background exit without dashboard passed'
                return
            }
            Send-InstanceRequest '--no-elevate --background'
            Start-Sleep -Seconds 2
            $app.Refresh()
            if ($app.HasExited -or $app.MainWindowHandle -ne [IntPtr]::Zero) { throw 'Duplicate background launch opened a window' }
            Write-Host ("Engine: resident {0:N1} MiB, private {1:N1} MiB" -f ($app.WorkingSet64/1MB),($app.PrivateMemorySize64/1MB))
            $clock.Restart()
            Send-InstanceRequest '--no-elevate'
        }
        do {
            Start-Sleep -Milliseconds 100
            $app.Refresh()
            if ($app.HasExited -or $clock.Elapsed.TotalSeconds -gt 40) { throw 'Main window not ready' }
        } until ($app.MainWindowHandle -ne [IntPtr]::Zero)
        $window = [Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $null = Wait-ForElement 'HomeState'
        Write-Host "Startup to accessible dashboard: $($clock.ElapsedMilliseconds) ms"
        $pattern = $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern)
        if ($Tray) {
            foreach ($cycle in 1..2) {
                $pattern.Close()
                Wait-ForWindowState $false
                Start-Sleep -Seconds 5
                $app.Refresh()
                if ($app.HasExited -or $app.MainWindowHandle -ne [IntPtr]::Zero) {
                    throw 'Application did not stay hidden in tray'
                }
                Write-Host ("Tray {0}: resident {1:N1} MiB, private {2:N1} MiB" -f $cycle,($app.WorkingSet64/1MB),($app.PrivateMemorySize64/1MB))
                Send-InstanceRequest '--no-elevate'
                Wait-ForWindowState $true
                $window = [Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
                $null = Wait-ForElement 'HomeState'
                $pattern = $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern)
            }
            Send-InstanceRequest '--quitter'
            Confirm-CleanExit
            Write-Host 'AstraHub.exe tray cycles and explicit exit passed'
            return
        }
        if ($Relaunch -or $Software) {
            Test-RenderingSetting $Software.IsPresent
            $pattern.Close()
            Confirm-CleanExit
            $saved = (Get-Content "$dir/settings.json" -Raw -Encoding UTF8 | ConvertFrom-Json).SoftwareRendering
            if ($saved -ne (-not $Software.IsPresent)) { throw 'Rendering setting not persisted' }
            Write-Host "AstraHub.exe relaunch passed, software rendering next launch: $saved"
            return
        }
        $times = @()
        foreach ($round in 1..8) {
            foreach ($route in @('NavGames:Tab-bibliotheque','NavPerf:Tab-boost','NavHome:HomeState')) {
                $id, $target = $route.Split(':')
                $button = Wait-ForElement $id
                $selection = $button.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)
                $clock.Restart()
                $selection.Select()
                $null = Wait-ForElement $target
                if (-not $selection.Current.IsSelected) { throw "Selection failed: $id" }
                $times += [pscustomobject]@{round=$round;page=$id;ms=$clock.ElapsedMilliseconds}
                Start-Sleep -Milliseconds 450
            }
            $app.Refresh()
            Write-Host ("Round {0}: resident {1:N1} MiB, private {2:N1} MiB" -f $round,($app.WorkingSet64/1MB),($app.PrivateMemorySize64/1MB))
        }
        $times | Format-Table | Out-String | Write-Host
        $pattern.SetWindowVisualState([Windows.Automation.WindowVisualState]::Minimized)
        Start-Sleep -Seconds 1
        if ($pattern.Current.WindowVisualState -ne [Windows.Automation.WindowVisualState]::Minimized) { throw 'Minimize failed' }
        foreach ($sample in 1..3) {
            $app.Refresh()
            $cpu = $app.TotalProcessorTime
            $clock.Restart()
            Start-Sleep -Seconds 5
            $app.Refresh()
            if ($app.HasExited -or $pattern.Current.WindowVisualState -ne [Windows.Automation.WindowVisualState]::Minimized) {
                throw 'Unexpected window state during measurement'
            }
            Write-Host ("Minimized: {0:N2}% CPU, resident {1:N1} MiB, private {2:N1} MiB, sample {3}" -f (100*($app.TotalProcessorTime-$cpu).TotalMilliseconds/$clock.ElapsedMilliseconds/[Environment]::ProcessorCount),($app.WorkingSet64/1MB),($app.PrivateMemorySize64/1MB),$sample)
        }
        $pattern.SetWindowVisualState([Windows.Automation.WindowVisualState]::Normal)
        $null = Wait-ForElement 'HomeState'
        $pattern.Close()
        Confirm-CleanExit
        Write-Host 'AstraHub.exe desktop smoke test passed'
    } finally {
        if (-not $app.HasExited) { $app.Kill(); $app.WaitForExit() }
        $app.Dispose()
    }
}

Test-DesktopLaunch
Test-DesktopLaunch -Relaunch
Test-DesktopLaunch -Software

# Profil jetable uniquement, après le contrôle de persistance des réglages.
$settings.CloseToTray = $true
$settings | ConvertTo-Json | Set-Content "$dir/settings.json" -Encoding UTF8
Test-DesktopLaunch -Tray
Test-DesktopLaunch -Tray -ColdQuit

# Un démarrage refusé ne doit réécrire aucun des deux fichiers, même à la sortie WPF.
function Test-InvalidProfile([string]$File, [string]$Json, [switch]$Locked) {
    $path = Join-Path $dir $File
    $original = [IO.File]::ReadAllBytes($path)
    $handle = $null
    try {
        if (!$Locked) { [IO.File]::WriteAllText($path, $Json) }
        $paths = @("$dir/settings.json", "$dir/library.json")
        $before = (Get-FileHash -Path $paths).Hash -join ','
        if ($Locked) { $handle = [IO.File]::Open($path, 'Open', 'ReadWrite', 'None') }
        $probe = Start-Process -FilePath (Resolve-Path $Executable).Path -ArgumentList '--background --no-elevate' -PassThru -WindowStyle Hidden
        try {
            # L'avis non modal se ferme seul après 30 s. Vérifier également la fermeture manuelle.
            $deadline = [DateTime]::UtcNow.AddSeconds(12)
            do {
                Start-Sleep -Milliseconds 100
                $probe.Refresh()
                if ($probe.HasExited -or [DateTime]::UtcNow -gt $deadline) { throw "Missing startup notice for $File" }
            } until ($probe.MainWindowHandle -ne [IntPtr]::Zero)
            $window = [Windows.Automation.AutomationElement]::FromHandle($probe.MainWindowHandle)
            $texts = $window.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)
            if (!($texts | Where-Object { $_.Current.Name -like "*$File*" })) { throw "Missing file name in notice for $File" }
            if (!$Locked) {
                $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
            }
            $timeout = if ($Locked) { 40000 } else { 15000 }
            if (!$probe.WaitForExit($timeout) -or $probe.ExitCode -ne 2) { throw "Expected profile rejection for $File" }
        } finally {
            if (!$probe.HasExited) { $probe.Kill(); $probe.WaitForExit() }
            $probe.Dispose()
        }
        if ($handle) { $handle.Dispose() }
        if (((Get-FileHash -Path $paths).Hash -join ',') -ne $before) { throw "Profile overwritten for $File" }
    } finally {
        if ($handle) { $handle.Dispose() }
        [IO.File]::WriteAllBytes($path, $original)
    }
}
Test-InvalidProfile settings.json '{"Boost":null}'
Test-InvalidProfile settings.json '{'
Test-InvalidProfile library.json '[null]'
Test-InvalidProfile library.json '[{"Id":"x"},{"Id":"x"}]'
Test-InvalidProfile library.json -Locked
Write-Host 'Invalid and locked profiles preserved'
