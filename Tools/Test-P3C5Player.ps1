param(
    [Parameter(Mandatory)] [string] $RunDirectory,
    [switch] $Screenshots
)

$ErrorActionPreference = 'Stop'
$RunDirectory = (Resolve-Path -LiteralPath $RunDirectory).Path
$player = Join-Path $RunDirectory 'Windows-x64/FleetSurvival.exe'
$scenarios = [ordered]@{
    flight = 'ships=7, groups=0'
    weapons = 'ships=10, groups=0'
    transitions = 'ships=7, groups=0'
    retreat = 'ships=10, groups=2'
    groups = 'ships=10, groups=2'
    focus = 'ships=8, groups=0'
    mixed = 'ships=10, groups=2'
}
$results = foreach ($scenario in $scenarios.Keys) {
    $log = Join-Path $RunDirectory "Player-c5-$scenario.log"
    $image = Join-Path $RunDirectory "C5-$scenario.bmp"
    foreach ($path in @($log, $image)) {
        if (Test-Path -LiteralPath $path) { throw "Evidence already exists at $path" }
    }
    $arguments = @('-screen-fullscreen', '0', '-screen-width', '1600', '-screen-height', '900',
        '-fleet-hulls', '-fleet-c5-demo', $scenario, '-logFile', ('"' + $log + '"'))
    if ($Screenshots) { $arguments += @('-fleet-c5-screenshot', ('"' + $image + '"')) }
    if ($scenario -eq 'mixed') { $arguments += '-fleet-c5-verify' }
    $style = if ($Screenshots -or $scenario -eq 'mixed') { 'Normal' } else { 'Hidden' }
    $process = Start-Process -FilePath $player -WorkingDirectory (Split-Path -Parent $player) -WindowStyle $style -ArgumentList $arguments -PassThru
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(35)
        $marker = "^FS-P3-C5 $scenario ready: seed=41, $($scenarios[$scenario]), mode=TacticalObserver, paused=(True|False)\."
        do {
            Start-Sleep -Milliseconds 250
            $process.Refresh()
            $line = $null
            if (Test-Path -LiteralPath $log) {
                $failure = Select-String -LiteralPath $log -Pattern '^\S+Exception:|\[ERROR\]|Crash!!!' | Select-Object -First 1
                if ($failure) { throw "$scenario reported $($failure.Line). See $log." }
                $line = Select-String -LiteralPath $log -Pattern $marker | Select-Object -First 1
                if ($line -and $scenario -eq 'mixed') {
                    $line = Select-String -LiteralPath $log -Pattern '^FS-P3-C5 mixed verified: tick=[1-9]\d*, manualVolleys=[1-9]\d*, slot=[1-9]\d*, refilled=True\.' | Select-Object -First 1
                }
            }
            $imageReady = !$Screenshots -or ((Test-Path -LiteralPath $image) -and (Get-Item -LiteralPath $image).Length -eq 5760054)
        } until (($line -and $imageReady) -or $process.HasExited -or [DateTime]::UtcNow -gt $deadline)
        if (!$line -or !$imageReady -or $process.HasExited) { throw "Player check $scenario did not complete. See $log." }
    } finally {
        if (!$process.HasExited) {
            if (!$process.CloseMainWindow() -or !$process.WaitForExit(3000)) { $process.Kill() }
            $process.WaitForExit()
        }
        $process.Dispose()
    }
    $failure = Select-String -LiteralPath $log -Pattern '^\S+Exception:|\[ERROR\]|Crash!!!' | Select-Object -First 1
    if ($failure) { throw "$scenario reported $($failure.Line). See $log." }
    "PASS c5-$scenario $($line.Line)"
}
$results | Tee-Object -FilePath (Join-Path $RunDirectory 'Player-c5-smoke.txt')
