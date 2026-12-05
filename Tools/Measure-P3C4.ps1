param(
    [Parameter(Mandatory)] [string] $CandidatePlayer,
    [string] $BaselinePlayer,
    [string] $MemoryPlayer,
    [Parameter(Mandatory)] [string] $Results,
    [ValidateRange(1, 10)] [int] $Repeats = 3
)

$ErrorActionPreference = 'Stop'
$candidate = (Resolve-Path -LiteralPath $CandidatePlayer).Path
$baseline = if ($BaselinePlayer) { (Resolve-Path -LiteralPath $BaselinePlayer).Path }
$memory = if ($MemoryPlayer) { (Resolve-Path -LiteralPath $MemoryPlayer).Path }
if (!$baseline -and !$memory) { throw 'Supply a C3 baseline Player or a C4 Development Player.' }
$Results = (New-Item -Path $Results -ItemType Directory -Force).FullName

function Measure-Player([string] $Player, [string] $Name, [string] $Profile, [int] $Ships,
    [int] $Ticks, [string] $Shape = '', [switch] $Orders, [switch] $AllocationProfile) {
    $log = Join-Path $Results "$Name.log"
    $data = Join-Path $Results "$Name.txt"
    if ((Test-Path -LiteralPath $data) -or (Test-Path -LiteralPath $log)) { throw "Evidence already exists for $Name." }
    $flag = if ($Shape) { '-fleet-c4-benchmark' } elseif ($Orders) { '-fleet-c3-benchmark' } else { '-fleet-c2-benchmark' }
    $arguments = @('-batchmode', '-nographics', '-fleet-hulls', $flag, $Ships,
        '-fleet-c2-bench-profile', $Profile, '-fleet-c2-ticks', $Ticks,
        '-fleet-c2-results', ('"' + $data + '"'), '-logFile', ('"' + $log + '"'))
    if ($Shape) { $arguments += @('-fleet-c4-shape', $Shape) }
    if ($AllocationProfile) { $arguments += '-profiler-enable' }
    $process = Start-Process -FilePath $Player -WorkingDirectory (Split-Path -Parent $Player) -WindowStyle Hidden -ArgumentList $arguments -PassThru
    try {
        $limit = [DateTime]::UtcNow.AddSeconds(120)
        while (!$process.WaitForExit(1000)) {
            if ([DateTime]::UtcNow -gt $limit) { throw "$Name exceeded 120 seconds. See $log." }
        }
        if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $data)) { throw "$Name failed. See $log." }
        $report = Get-Content -LiteralPath $data -TotalCount 6
        if ($Shape -and !($report -match '^C4-PROFILE ')) { throw "Missing C4 measurements in $data." }
        $Name
        $report
    } finally {
        if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
        $process.Dispose()
    }
}

if ($baseline) {
  foreach ($test in @(@{ Profile = 'short'; Ships = 200; Ticks = 100 },
        @{ Profile = 'dense'; Ships = 50; Ticks = 600 }, @{ Profile = 'ordnance'; Ships = 50; Ticks = 600 })) {
    for ($i = 1; $i -le $Repeats; $i++) {
        $tag = "$($test.Profile)-$($test.Ships)-$i"
        if ($i % 2 -eq 0) {
            Measure-Player $candidate "control-c4-$tag" @test
            Measure-Player $baseline "control-c3-$tag" @test
        } else {
            Measure-Player $baseline "control-c3-$tag" @test
            Measure-Player $candidate "control-c4-$tag" @test
        }
    }
  }
  Measure-Player $baseline 'orders-c3-200' 'short' 200 100 -Orders
  Measure-Player $candidate 'orders-c4-200' 'short' 200 100 -Orders
  Measure-Player $candidate 'small-12' 'short' 12 300 -Shape 'small'
  Measure-Player $candidate 'mixed-50' 'long' 50 300 -Shape 'mixed'
  Measure-Player $candidate 'detached-100' 'short' 100 300 -Shape 'detached'
  Measure-Player $candidate 'large-200' 'short' 200 300 -Shape 'large'
  Measure-Player $candidate 'reserves-50' 'short' 50 300 -Shape 'reserves'
  Measure-Player $candidate 'churn-50' 'short' 50 500 -Shape 'churn'
}
if ($memory) {
    Measure-Player $memory 'memory-mixed-50' 'long' 50 300 -Shape 'mixed' -AllocationProfile
    Measure-Player $memory 'memory-large-200' 'short' 200 300 -Shape 'large' -AllocationProfile
    Measure-Player $memory 'memory-churn-50' 'short' 50 500 -Shape 'churn' -AllocationProfile
}
