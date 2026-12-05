param(
    [Parameter(Mandatory)] [string] $RunDirectory,
    [switch] $Screenshots
)

$ErrorActionPreference = 'Stop'
$RunDirectory = (Resolve-Path -LiteralPath $RunDirectory).Path
$player = Join-Path $RunDirectory 'Windows-x64/FleetSurvival.exe'
$checks = [ordered]@{
    formation = 'members=4, leader=(?<flag>[1-9]\d*), flagship=\k<flag>, speed=150\.0, queue=1, retreat=False, reserve=0'
    orders = 'members=4, leader=(?<flag>[1-9]\d*), flagship=\k<flag>, speed=150\.0, queue=3, retreat=False, reserve=0'
    flagship = 'members=3, leader=(?<flag>[1-9]\d*), flagship=\k<flag>, speed=350\.0, queue=1, retreat=False, reserve=1'
    individual = 'members=4, leader=(?<acting>[1-9]\d*), flagship=(?!\k<acting>,)[1-9]\d*, speed=350\.0, queue=1, retreat=False, reserve=0'
    retreat = 'members=4, leader=(?<flag>[1-9]\d*), flagship=\k<flag>, speed=150\.0, queue=1, retreat=True, reserve=0'
    replenishment = 'members=3, leader=(?<flag>[1-9]\d*), flagship=\k<flag>, speed=150\.0, queue=1, retreat=False, reserve=1'
    mixed = 'members=5, leader=[1-9]\d*, flagship=[1-9]\d*, speed=\d+\.\d, queue=1, retreat=(True|False), reserve=0'
}

$results = foreach ($scenario in $checks.Keys) {
    $log = Join-Path $RunDirectory "Player-c4-$scenario.log"
    $image = Join-Path $RunDirectory "C4-$scenario.bmp"
    foreach ($path in @($log, $image)) {
        if (Test-Path -LiteralPath $path) { throw "Evidence already exists at $path" }
    }
    $arguments = @('-screen-fullscreen', '0', '-screen-width', '1600', '-screen-height', '900',
        '-fleet-hulls', '-fleet-c4-demo', $scenario, '-logFile', ('"' + $log + '"'))
    if ($Screenshots) { $arguments += @('-fleet-c4-screenshot', ('"' + $image + '"')) }
    $style = if ($Screenshots) { 'Normal' } else { 'Hidden' }
    $process = Start-Process -FilePath $player -WorkingDirectory (Split-Path -Parent $player) -WindowStyle $style -ArgumentList $arguments -PassThru
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(35)
        $marker = "^FS-P3-C4 $scenario ready: tick=[1-9]\d*, groups=2, $($checks[$scenario])\."
        do {
            Start-Sleep -Milliseconds 250
            $process.Refresh()
            $line = $null
            if (Test-Path -LiteralPath $log) {
                $failure = Select-String -LiteralPath $log -Pattern '^\S+Exception:|\[ERROR\]|Crash!!!' | Select-Object -First 1
                if ($failure) { throw "$scenario reported $($failure.Line). See $log." }
                $line = Select-String -LiteralPath $log -Pattern $marker | Select-Object -First 1
            }
            $imageReady = !$Screenshots -or ((Test-Path -LiteralPath $image) -and (Get-Item -LiteralPath $image).Length -eq 5760054)
        } until (($line -and $imageReady) -or $process.HasExited -or [DateTime]::UtcNow -gt $deadline)
        if (!$line -or !$imageReady -or $process.HasExited) { throw "Player check $scenario did not complete. See $log." }
        "PASS c4-$scenario $($line.Line)"
    } finally {
        if (!$process.HasExited) {
            if (!$process.CloseMainWindow() -or !$process.WaitForExit(3000)) { $process.Kill() }
            $process.WaitForExit()
        }
        $process.Dispose()
    }
}
$results | Tee-Object -FilePath (Join-Path $RunDirectory 'Player-c4-smoke.txt')
