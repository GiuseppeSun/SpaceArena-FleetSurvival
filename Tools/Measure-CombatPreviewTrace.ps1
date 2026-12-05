#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $BaselinePlayer,
    [string] $CandidatePlayer,
    [Parameter(Mandatory)] [string] $Results,
    [int[]] $Counts = @(12, 50, 100, 200),
    [ValidateRange(1, 10)] [int] $Repeats = 1,
    [ValidateRange(1, 8)] [int] $Monitor = 1,
    [switch] $Diagnostics,
    [switch] $Unattended
)

$ErrorActionPreference = 'Stop'
$baseline = (Resolve-Path -LiteralPath $BaselinePlayer).Path
$candidate = if ($CandidatePlayer) { (Resolve-Path -LiteralPath $CandidatePlayer).Path }
$output = (New-Item -ItemType Directory -Force -Path $Results).FullName

if (-not ('PreviewWindowProbe' -as [type])) {
    Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PreviewWindowProbe
{
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SendMessageTimeout(IntPtr window, uint message, UIntPtr w, IntPtr l,
        uint flags, uint timeout, out UIntPtr result);
}
'@
}

function Invoke-Trace([string] $Player, [string] $Name, [int] $Count) {
    $folder = Join-Path $output $Name
    if (Test-Path -LiteralPath $folder) { throw "Results already exist in $folder" }
    $null = New-Item -ItemType Directory -Path $folder
    $flag = if ($Diagnostics) { '-fleet-preview-trace-hud' } else { '' }
    if ($Unattended) { $flag += ' -fleet-preview-trace-unattended' }
    $process = Start-Process -FilePath $Player -WorkingDirectory (Split-Path -Parent $Player) -WindowStyle Normal -PassThru `
        -ArgumentList "-fleet-hulls -fleet-combat-preview -monitor $Monitor -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -fleet-preview-trace $Count `"$folder`" $flag -logFile `"$folder/Player.log`""
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $samples = [Collections.Generic.List[object]]::new()
    $activated = $false
    try {
        while (!$process.WaitForExit(90) -and $timer.Elapsed.TotalSeconds -lt 115) {
            $process.Refresh()
            $window = $process.MainWindowHandle
            if ($window -eq [IntPtr]::Zero) { continue }
            if (!$activated) {
                $shell = New-Object -ComObject WScript.Shell
                $activated = $shell.AppActivate($process.Id)
            }
            $hung = [PreviewWindowProbe]::IsHungAppWindow($window)
            $result = [UIntPtr]::Zero
            $responded = [PreviewWindowProbe]::SendMessageTimeout($window, 0, [UIntPtr]::Zero, [IntPtr]::Zero,
                2, 45, [ref] $result) -ne [IntPtr]::Zero
            $samples.Add([pscustomobject] @{
                elapsedMs = $timer.ElapsedMilliseconds; hung = $hung; responded = $responded
                workingSet = $process.WorkingSet64; privateBytes = $process.PrivateMemorySize64
            })
        }
        if (!$process.HasExited) { throw "$Name timed out" }
        if ($process.ExitCode -ne 0) { throw "$Name exited with $($process.ExitCode). See $folder/Player.log" }
        "$Name $(Get-Content -Raw -LiteralPath (Join-Path $folder 'summary.txt'))".Trim()
    }
    finally {
        if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
        $process.Dispose()
        $samples | Export-Csv -NoTypeInformation -Encoding UTF8 (Join-Path $folder 'windows.csv')
    }
}

foreach ($count in $Counts) {
    foreach ($repeat in 1..$Repeats) {
        if ($candidate -and ($repeat % 2 -eq 0)) { Invoke-Trace $candidate "candidate-$count-$repeat" $count }
        Invoke-Trace $baseline "baseline-$count-$repeat" $count
        if ($candidate -and ($repeat % 2 -eq 1)) { Invoke-Trace $candidate "candidate-$count-$repeat" $count }
    }
}
