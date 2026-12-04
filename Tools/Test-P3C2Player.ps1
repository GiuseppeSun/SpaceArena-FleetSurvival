param(
    [Parameter(Mandatory)] [string] $RunDirectory,
    [switch] $Screenshots
)

$ErrorActionPreference = 'Stop'
$RunDirectory = (Resolve-Path -LiteralPath $RunDirectory).Path
$player = Join-Path $RunDirectory 'Windows-x64/FleetSurvival.exe'
$cases = [ordered]@{
    'attack-run' = 'mode=Combat, priority=\w+, threat=0'
    'attack-edge' = 'mode=Combat, priority=\w+, threat=0'
    'orbit' = 'mode=Combat, priority=\w+, threat=0'
    'retreat' = 'mode=Retreat, priority=\w+, threat=0'
    'avoidance' = 'mode=Combat, priority=Navigation, threat=0'
    'evasion' = 'mode=Combat, priority=Evasion, threat=[1-9]\d*'
    'evasion-control' = 'mode=Combat, priority=Tactical, threat=0'
    'evasion-safe' = 'mode=Combat, priority=Tactical, threat=0'
    'evasion-late' = 'mode=Combat, priority=Tactical, threat=0'
    'guided' = 'mode=Combat, priority=\w+, threat=[1-9]\d*'
    'mixed' = 'mode=\w+, priority=\w+, threat=\d+'
}

$results = foreach ($scenario in $cases.Keys) {
    $log = Join-Path $RunDirectory "Player-c2-$scenario.log"
    $image = Join-Path $RunDirectory "C2-$scenario.bmp"
    $arguments = @('-screen-fullscreen', '0', '-screen-width', '1600', '-screen-height', '900',
        '-fleet-hulls', '-fleet-c2-demo', $scenario, '-logFile', ('"' + $log + '"'))
    if ($Screenshots) { $arguments += @('-fleet-c2-screenshot', ('"' + $image + '"')) }
    foreach ($path in @($log, $image)) {
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    $windowStyle = if ($Screenshots) { 'Normal' } else { 'Hidden' }
    $process = Start-Process -FilePath $player -WorkingDirectory (Split-Path -Parent $player) -WindowStyle $windowStyle `
        -ArgumentList $arguments -PassThru
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(35)
        $marker = "FS-P3-C2 $scenario ready: participants=[1-9]\d*, tick=[1-9]\d*, " +
            $cases[$scenario] + ', plans=[1-9]\d*, queries=[1-9]\d*\.'
        do {
            Start-Sleep -Milliseconds 250
            $process.Refresh()
            $line = $null
            if (Test-Path -LiteralPath $log) {
                $failure = Select-String -LiteralPath $log -Pattern '^\S+Exception:|\[ERROR\]|Crash!!!' | Select-Object -First 1
                if ($failure) { throw "Player check $scenario reported $($failure.Line). See $log." }
                $line = Select-String -LiteralPath $log -Pattern $marker | Select-Object -First 1
            }
            $imageReady = !$Screenshots -or ((Test-Path -LiteralPath $image) -and (Get-Item -LiteralPath $image).Length -eq 5760054)
        } until (($line -and $imageReady) -or $process.HasExited -or [DateTime]::UtcNow -gt $deadline)
        if (!$line -or !$imageReady -or $process.HasExited) { throw "Player check $scenario did not complete. See $log." }
        "PASS $scenario $($line.Line)"
    } finally {
        if (!$process.HasExited) {
            if (!$process.CloseMainWindow() -or !$process.WaitForExit(3000)) { $process.Kill() }
            $process.WaitForExit()
        }
        $process.Dispose()
    }
}
$results | Tee-Object -FilePath (Join-Path $RunDirectory 'Player-c2-smoke.txt')
