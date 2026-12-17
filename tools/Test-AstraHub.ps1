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
@{
    FirstRunDone=$true; AutoElevate=$false; CloseToTray=$false; DownloadCovers=$false
    ScanSteam=$false; ScanStores=$false; Updates=@{Check=$false}; Emu=@{AutoManage=$false}
} | ConvertTo-Json | Set-Content "$dir/settings.json" -Encoding UTF8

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
    if (Select-String -Quiet -Path "$dir/astrahub.log" -Pattern 'Exception non g.r.e|Erreur fatale') { throw 'Unhandled exception recorded' }
}
function Test-DesktopLaunch([switch]$Relaunch) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $app = Start-Process -FilePath (Resolve-Path $Executable).Path -ArgumentList '--no-elevate' -PassThru
    try {
        do {
            Start-Sleep -Milliseconds 100
            $app.Refresh()
            if ($app.HasExited -or $clock.Elapsed.TotalSeconds -gt 40) { throw 'Main window not ready' }
        } until ($app.MainWindowHandle -ne [IntPtr]::Zero)
        $window = [Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $null = Wait-ForElement 'Greeting'
        Write-Host "Startup to accessible dashboard: $($clock.ElapsedMilliseconds) ms"
        $pattern = $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern)
        if ($Relaunch) {
            $pattern.Close()
            Confirm-CleanExit
            Write-Host 'AstraHub.exe relaunch passed'
            return
        }
        $times = @()
        foreach ($round in 1..8) {
            foreach ($route in @('NavGames:Tab-bibliotheque','NavPerf:Tab-boost','NavHome:Greeting')) {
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
        $null = Wait-ForElement 'Greeting'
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
