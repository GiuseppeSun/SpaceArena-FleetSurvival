param(
    [Parameter(Mandatory)] [string] $CandidatePlayer,
    [Parameter(Mandatory)] [string] $BaselinePlayer,
    [string] $MemoryPlayer,
    [Parameter(Mandatory)] [string] $Results,
    [ValidateRange(1, 10)] [int] $Repeats = 3
)

$ErrorActionPreference = 'Stop'
$candidate = (Resolve-Path -LiteralPath $CandidatePlayer).Path
$baseline = (Resolve-Path -LiteralPath $BaselinePlayer).Path
$memory = if ($MemoryPlayer) { (Resolve-Path -LiteralPath $MemoryPlayer).Path }
$Results = (New-Item -Path $Results -ItemType Directory -Force).FullName

function Invoke-Profile([string] $Player, [string] $Name, [string[]] $Arguments, [switch] $Visual) {
    $log = Join-Path $Results "$Name.log"
    $data = Join-Path $Results "$Name.txt"
    if ((Test-Path -LiteralPath $data) -or (Test-Path -LiteralPath $log)) { throw "Evidence already exists for $Name." }
    $Arguments += '"' + $data + '"'
    $Arguments += @('-logFile', ('"' + $log + '"'))
    $style = if ($Visual) { 'Normal' } else { 'Hidden' }
    $process = Start-Process -FilePath $Player -WorkingDirectory (Split-Path -Parent $Player) -WindowStyle $style -ArgumentList $Arguments -PassThru
    try {
        if (!$process.WaitForExit(120000)) { throw "$Name exceeded 120 seconds. See $log." }
        if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $data)) { throw "$Name failed. See $log." }
        $Name
        Get-Content -LiteralPath $data | Where-Object { $_ -match '^(C[245]-PROFILE |c1MeanMs=)' }
    } finally {
        if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
        $process.Dispose()
    }
}

function Profile-Arguments([string] $Profile, [int] $Ships, [int] $Ticks, [switch] $Large, [switch] $Manual) {
    $flag = if ($Large) { '-fleet-c4-benchmark' } else { '-fleet-c2-benchmark' }
    $result = @('-batchmode', '-nographics', '-fleet-hulls', $flag, $Ships,
        '-fleet-c2-bench-profile', $Profile, '-fleet-c2-ticks', $Ticks)
    if ($Large) { $result += @('-fleet-c4-shape', 'large') }
    if ($Manual) { $result += '-fleet-c5-bench-manual' }
    $result + '-fleet-c2-results'
}

Get-CimInstance Win32_Processor | Select-Object Name, NumberOfCores, NumberOfLogicalProcessors |
    Out-String | Set-Content -LiteralPath (Join-Path $Results 'Hardware.txt')
$cases = @(
    @{Name='short-200'; Arguments=(Profile-Arguments 'short' 200 100)},
    @{Name='dense-50'; Arguments=(Profile-Arguments 'dense' 50 600)},
    @{Name='ordnance-50'; Arguments=(Profile-Arguments 'ordnance' 50 600)},
    @{Name='large-200'; Arguments=(Profile-Arguments 'short' 200 300 -Large)}
)
foreach ($case in $cases) {
    for ($i = 1; $i -le $Repeats; $i++) {
        $tag = "$($case.Name)-$i"
        if ($i % 2 -eq 1) {
            Invoke-Profile $baseline "baseline-$tag" $case.Arguments
            Invoke-Profile $candidate "candidate-$tag" $case.Arguments
        } else {
            Invoke-Profile $candidate "candidate-$tag" $case.Arguments
            Invoke-Profile $baseline "baseline-$tag" $case.Arguments
        }
    }
}
Invoke-Profile $candidate 'manual-large-200' (Profile-Arguments 'short' 200 300 -Large -Manual)
$visual = @('-fleet-hulls','-fleet-c5-demo','flight','-screen-fullscreen','0',
    '-screen-width','1600','-screen-height','900','-fleet-c5-visual-profile')
Invoke-Profile $candidate 'visual-pilot' $visual -Visual
if ($memory) {
    Invoke-Profile $memory 'memory-manual-large-200' (@('-profiler-enable') + (Profile-Arguments 'short' 200 300 -Large -Manual))
    Invoke-Profile $memory 'memory-visual-pilot' (@('-profiler-enable') + $visual) -Visual
}
