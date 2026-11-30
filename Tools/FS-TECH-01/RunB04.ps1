param(
    [Parameter(Mandatory)][string]$Player,
    [Parameter(Mandatory)][string]$Results,
    [ValidateSet(100, 200, 500, 1000)][int[]]$Ships = @(100, 200, 500, 1000),
    [int]$Seed = 41,
    [int]$Steps = 0,
    [switch]$Profile,
    [switch]$Audit,
    [switch]$Development
)

$ErrorActionPreference = 'Stop'
$Player = (Resolve-Path -LiteralPath $Player).Path
$Results = [System.IO.Path]::GetFullPath($Results)
$nvmlAvailable = Test-Path -LiteralPath (Join-Path ([Environment]::SystemDirectory) 'nvml.dll')
if ($nvmlAvailable -and !('FleetBenchmarkNvml' -as [type])) {
    Add-Type @'
using System;
using System.Runtime.InteropServices;

public static class FleetBenchmarkNvml
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Utilization { public uint Gpu, Memory; }

    [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization value);
    [DllImport("nvml.dll")] public static extern int nvmlShutdown();

    public static bool Open(out IntPtr device)
    {
        device = IntPtr.Zero;
        if (nvmlInit_v2() != 0) return false;
        if (nvmlDeviceGetHandleByIndex_v2(0, out device) == 0) return true;
        nvmlShutdown();
        return false;
    }

    public static int ReadGpu(IntPtr device)
    {
        return nvmlDeviceGetUtilizationRates(device, out Utilization value) == 0 ? (int)value.Gpu : -1;
    }
}
'@
}

foreach ($count in $Ships) {
    $directory = Join-Path $Results "Load-$count"
    if (Test-Path -LiteralPath $directory) {
        throw "Results already exist at $directory"
    }
    New-Item -ItemType Directory -Path $directory -Force | Out-Null

    $playerArgs = @('-force-d3d12', '-screen-fullscreen', '0', '-screen-width', '1920',
        '-screen-height', '1080', '-fleet-benchmark', "Load-$count", '-fleet-seed', "$Seed",
        '-fleet-results', "`"$directory`"", '-logFile', ('"' + (Join-Path $directory 'Player.log') + '"'))
    if ($Steps) { $playerArgs += @('-fleet-tech-steps', "$Steps") }
    if ($Profile) { $playerArgs += '-fleet-tech-profile' }
    if ($Audit) { $playerArgs += '-fleet-tech-audit' }

    $gpuWriter = $null
    $gpuDevice = [IntPtr]::Zero
    $hasGpu = $nvmlAvailable -and [FleetBenchmarkNvml]::Open([ref]$gpuDevice)
    $cpuWriter = [IO.StreamWriter]::new((Join-Path $directory 'cpu.csv'))
    $cpuWriter.WriteLine('elapsed_s,player_cpu_s,logical_cpus')
    $cpuWriter.AutoFlush = $true
    try {
        if ($hasGpu) {
            $gpuWriter = [IO.StreamWriter]::new((Join-Path $directory 'gpu-system.csv'))
            $gpuWriter.WriteLine('elapsed_s,utilization.gpu [%]')
            $gpuWriter.AutoFlush = $true
        }
        $clock = [Diagnostics.Stopwatch]::StartNew()
        # The interactive window supplies the same rendered workload as the P2-11 protocol.
        $playerProcess = Start-Process -FilePath $Player -ArgumentList $playerArgs -PassThru
        while (!$playerProcess.HasExited) {
            $playerProcess.Refresh()
            try {
                $cpuWriter.WriteLine([string]::Format([Globalization.CultureInfo]::InvariantCulture,
                    '{0:F3},{1:F6},{2}', $clock.Elapsed.TotalSeconds,
                    $playerProcess.TotalProcessorTime.TotalSeconds, [Environment]::ProcessorCount))
                if ($hasGpu) {
                    $gpuWriter.WriteLine([string]::Format([Globalization.CultureInfo]::InvariantCulture,
                        '{0:F3},{1}', $clock.Elapsed.TotalSeconds, [FleetBenchmarkNvml]::ReadGpu($gpuDevice)))
                }
            } catch [System.InvalidOperationException] {
                if (!$playerProcess.HasExited) { throw }
            }
            $null = $playerProcess.WaitForExit(1000)
        }
        if ($playerProcess.ExitCode -ne 0) {
            throw "Load-$count exited with code $($playerProcess.ExitCode). See $directory"
        }
        $run = Get-Content -Raw -LiteralPath (Join-Path $directory 'run.json') | ConvertFrom-Json
        $expectedSteps = if ($Steps) { $Steps } else { 15000 }
        if ($run.status -ne 'complete' -or $run.lastStep -ne $expectedSteps -or $run.seed -ne $Seed -or
            $run.ships -ne $count -or $run.width -ne 1920 -or $run.height -ne 1080 -or
            $run.graphicsApi -ne 'Direct3D12' -or $run.development -ne [bool]$Development -or
            $run.vSync -ne 0 -or $run.frameLimit -ne -1 -or
            $run.cameraPosition -ne '(2600.000, 6600.000, 0.000)' -or
            $run.cameraRotation -ne '(0.38357, -0.59960, 0.39686, 0.57953)') {
            throw "Unexpected B04 status or settings. See $directory"
        }
        if (($Profile -and !(Test-Path -LiteralPath (Join-Path $directory 'profile.csv'))) -or
            ($Audit -and !(Test-Path -LiteralPath (Join-Path $directory 'audit.csv'))) -or
            ($Development -and !(Test-Path -LiteralPath (Join-Path $directory 'allocations.csv')))) {
            throw "Requested instrumentation output is missing. See $directory"
        }
        Write-Output "Load-$count completed ($($run.lastStep) ticks)."
    }
    finally {
        $cpuWriter.Dispose()
        if ($hasGpu) {
            if ($gpuWriter) { $gpuWriter.Dispose() }
            $null = [FleetBenchmarkNvml]::nvmlShutdown()
        }
    }
}
