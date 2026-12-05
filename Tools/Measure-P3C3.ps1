param(
    [Parameter(Mandatory)] [string] $CandidatePlayer,
    [string] $BaselinePlayer,
    [Parameter(Mandatory)] [string] $Results,
    [ValidateRange(1, 10)] [int] $Repeats = 3,
    [switch] $AllocationProfile
)

$ErrorActionPreference = 'Stop'
$CandidatePlayer = (Resolve-Path -LiteralPath $CandidatePlayer).Path
if ($BaselinePlayer) { $BaselinePlayer = (Resolve-Path -LiteralPath $BaselinePlayer).Path }
$Results = (New-Item -Path $Results -ItemType Directory -Force).FullName

function Measure-Player([string] $Player, [string] $Name, [string] $Profile, [int] $Ships,
    [int] $Ticks, [switch] $Orders, [switch] $Churn) {
    $log = Join-Path $Results "$Name.log"
    $data = Join-Path $Results "$Name.txt"
    foreach ($path in @($log, $data)) {
        if (Test-Path -LiteralPath $path) { throw "Evidence already exists at $path" }
    }
    $countFlag = if ($Orders) { '-fleet-c3-benchmark' } else { '-fleet-c2-benchmark' }
    $arguments = @('-batchmode', '-nographics', '-fleet-hulls', $countFlag, $Ships,
        '-fleet-c2-bench-profile', $Profile, '-fleet-c2-ticks', $Ticks,
        '-fleet-c2-results', ('"' + $data + '"'), '-logFile', ('"' + $log + '"'))
    if ($Churn) { $arguments += '-fleet-c3-churn' }
    if ($AllocationProfile) { $arguments += '-profiler-enable' }
    $process = Start-Process -FilePath $Player -WorkingDirectory (Split-Path -Parent $Player) -WindowStyle Hidden -ArgumentList $arguments -PassThru
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(120)
        while (!$process.WaitForExit(1000)) {
            if ([DateTime]::UtcNow -gt $deadline) { throw "Benchmark $Name exceeded its time budget. See $log." }
        }
        if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $data)) { throw "Benchmark $Name failed. See $log." }
        Write-Output $Name
        Get-Content -LiteralPath $data -TotalCount 4
    } finally {
        if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
        $process.Dispose()
    }
}

if ($BaselinePlayer) {
    $controls = @(
        @{ Profile = 'short'; Ships = 200; Ticks = 100 },
        @{ Profile = 'dense'; Ships = 50; Ticks = 600 },
        @{ Profile = 'ordnance'; Ships = 50; Ticks = 600 }
    )
    foreach ($item in $controls) {
        for ($run = 1; $run -le $Repeats; $run++) {
            $tag = "$($item.Profile)-$($item.Ships)-$run"
            $control = @{ Profile = $item.Profile; Ships = $item.Ships; Ticks = $item.Ticks }
            if ($run % 2 -eq 0) {
                Measure-Player $CandidatePlayer "verify-c3-$tag" @control
                Measure-Player $BaselinePlayer "verify-c2-$tag" @control
            } else {
                Measure-Player $BaselinePlayer "verify-c2-$tag" @control
                Measure-Player $CandidatePlayer "verify-c3-$tag" @control
            }
        }
    }
}

foreach ($ships in @(12, 50, 100, 200)) {
    Measure-Player $CandidatePlayer "orders-$ships" 'short' $ships 100 -Orders
}
Measure-Player $CandidatePlayer 'orders-churn-50' 'short' 50 500 -Orders -Churn
