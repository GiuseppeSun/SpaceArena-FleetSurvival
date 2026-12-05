#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Player,
    [Parameter(Mandatory)] [string] $OutputPath,
    [switch] $Profile,
    [switch] $Memory,
    [ValidateRange(1, 8)] [int] $Monitor = 1
)

$ErrorActionPreference = 'Stop'
$executable = (Resolve-Path -LiteralPath $Player).Path
$output = (New-Item -ItemType Directory -Force -Path $OutputPath).FullName
$workingDirectory = Split-Path -Parent $executable
$baseArgs = "-fleet-hulls -fleet-combat-preview -monitor $Monitor -screen-fullscreen 0 -screen-width 1600 -screen-height 900"

function Invoke-PreviewPlayer {
    param([string] $Arguments, [string] $LogName, [int] $Seconds)

    $log = Join-Path $output $LogName
    $process = Start-Process -FilePath $executable -WorkingDirectory $workingDirectory -PassThru `
        -ArgumentList "$baseArgs $Arguments -logFile `"$log`""
    try {
        if (!$process.WaitForExit($Seconds * 1000)) {
            $process.Kill()
            throw "$LogName timed out after $Seconds seconds."
        }
        if ($process.ExitCode -ne 0) {
            throw "$LogName returned exit code $($process.ExitCode)."
        }
        if (Select-String -Quiet -LiteralPath $log -Pattern '(?i)\b(exception|error CS)\b|\w+Exception:|failed to load') {
            throw "Unexpected error in $LogName."
        }
    } finally {
        $process.Dispose()
    }
}

if ($Profile) {
    $configuration = if ($Memory) { 'Memory' } else { 'Release' }
    $mustBeDevelopment = $Memory.IsPresent.ToString()
    foreach ($count in 12, 50, 100, 200) {
        $stem = "$configuration-$count"
        $path = Join-Path $output "$stem.txt"
        Invoke-PreviewPlayer "-fleet-preview-profile $count `"$path`"" "$stem.log" 110
        $metrics = Get-Content -Raw -LiteralPath $path
        if ($metrics -notmatch "^ships=$count;" -or $metrics -notmatch 'ticks=([1-9][0-9]*);' -or
            $metrics -notmatch "development=$mustBeDevelopment") {
            throw "Invalid profile output in $path."
        }
        if ($Memory -and $metrics -match 'allocatedBytesPerFrame=unavailable') {
            throw "Expected the Development Player memory recorder to be available in $path."
        }
        $metrics.Trim()
    }
} else {
    $checkFile = Join-Path $output 'preview-check.txt'
    if (Test-Path -LiteralPath $checkFile) {
        Clear-Content -LiteralPath $checkFile
    }
    Invoke-PreviewPlayer "-fleet-preview-check `"$output`"" 'Player-Preview.log' 45
    $checks = Get-Content -LiteralPath $checkFile
    if ($checks -notcontains 'PASS Combat Preview lifecycle' -or $checks -match '^FAIL ') {
        throw 'Expected a successful run of all Preview lifecycle checks.'
    }
    foreach ($image in '01-setup', '02-tactical', '03-manual', '04-result') {
        if ((Get-Item -LiteralPath (Join-Path $output "$image.bmp")).Length -lt 10000) {
            throw "Missing Preview frame $image."
        }
    }
    $checks
}
