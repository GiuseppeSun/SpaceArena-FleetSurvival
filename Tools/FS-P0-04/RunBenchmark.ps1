[CmdletBinding()]
param(
    [ValidateSet('calibrate','matrix','long','confirm')][string]$Stage,
    [string]$Results,
    [int]$Cell
)
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if (-not $Results) { $Results = Join-Path $project 'TestResults/FS-P0-04' }
$Results = [IO.Path]::GetFullPath($Results)
$logDir = Join-Path $project 'Logs/FS-P0-04'
$null = New-Item -ItemType Directory -Force -Path $Results,$logDir
$player = Join-Path $project 'Builds/FS-P0-04/Windows-x64/FleetSurvival.exe'
if ($Stage -eq 'calibrate') { $Cell = 32 }
elseif (-not $Cell) { $Cell = [int](Get-Content -LiteralPath (Join-Path $Results 'SelectedCell.txt')) }
$log = Join-Path $logDir "$Stage.log"
$arguments = @('-screen-fullscreen','0','-screen-width','1920','-screen-height','1080',
    '-fs-stage',$Stage,'-fs-cell',$Cell,'-fs-out',('"{0}"' -f $Results),'-logFile',('"{0}"' -f $log))
$run = Start-Process -FilePath $player -ArgumentList $arguments -WorkingDirectory $project -PassThru -Wait
if ($run.ExitCode -ne 0 -or -not (Select-String -LiteralPath $log -SimpleMatch "FS-P0-04 completed $Stage" -Quiet)) {
    throw "Player did not complete $Stage. See $log"
}
