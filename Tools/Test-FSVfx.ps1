# Run from the repository root with a built Win64 player. Always create a new, isolated profile tree.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Player,
    [string]$OutputPath = 'TestResults/FS-VFX',
    [int]$TimeoutSeconds = 900
)
$ErrorActionPreference = 'Stop'
$Player = (Resolve-Path -LiteralPath $Player).Path
$root = Join-Path ([IO.Path]::GetFullPath($OutputPath)) ([Guid]::NewGuid().ToString('N'))
$fixture = Join-Path $root 'fixture'
[IO.Directory]::CreateDirectory($fixture) | Out-Null
[IO.File]::WriteAllText((Join-Path $fixture 'G1-test-only'),'')
Write-Host "FS-VFX results $root"

function Invoke-FleetVfxCheck([string]$Name,[string]$Folder,[string]$Flags,[string]$Marker) {
    $log = Join-Path $root "$Name.log"
    $arguments = "-fleet-hulls -fleet-profile-dir `"$Folder`" $Flags -logFile `"$log`""
    $process = Start-Process -FilePath $Player -ArgumentList $arguments -PassThru
    if (!$process.WaitForExit($TimeoutSeconds*1000)) {
        $process.Kill()
        throw "$Name timeout. See $log"
    }
    if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $log) -or
        !(Select-String -LiteralPath $log -SimpleMatch $Marker -Quiet) -or
        (Select-String -LiteralPath $log -Pattern 'Exception:|G56-FAIL|missing(Beams)?=[1-9]' -Quiet)) {
        throw "$Name failed. See $log"
    }
    Write-Host "$Name PASS"
}

$window = '-screen-fullscreen 0 -screen-width 1440 -screen-height 810'
$range = Join-Path $root 'range'
[IO.Directory]::CreateDirectory($range) | Out-Null
[IO.File]::WriteAllText((Join-Path $range 'G1-test-only'),'')
Invoke-FleetVfxCheck 'range' $range "-fleet-range -range-check $window" 'RANGE-PASS'
Invoke-FleetVfxCheck 'fixture' $fixture '-fleet-e-demo -fleet-g1-verify -g1-fleet -g234 -batchmode -nographics' 'G1-PASS'
foreach ($name in 'reference','low','high','tiny','cycle') {
    $dest = Join-Path $root $name
    Copy-Item -LiteralPath $fixture -Destination $dest -Recurse
    $flags = if ($name -eq 'reference') {'-fleet-no-media -batchmode -nographics'} else {"-g56-$name $window"}
    Invoke-FleetVfxCheck $name $dest "-fleet-e-demo -g56-check $flags" 'G56-PASS'
    $trace = Join-Path $dest 'combat.txt'
    if ((Get-Item -LiteralPath $trace).Length -eq 0) { throw "Empty trace $name" }
    $hash = (Get-FileHash -LiteralPath $trace -Algorithm SHA256).Hash
    if ($name -eq 'reference') { $reference = $hash }
    if ($hash -ne $reference) { throw "combat.txt mismatch $name $hash vs $reference" }
    Write-Host "$name combat.txt $hash"
}
Copy-Item -LiteralPath $fixture -Destination (Join-Path $root 'mass') -Recurse
Write-Host "Use -mass-view with the copy in $root\mass"
