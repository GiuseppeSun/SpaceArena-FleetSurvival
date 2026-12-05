#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('All', 'Tests', 'EditMode', 'PlayMode', 'Build', 'Catalogs')]
    [string]$Mode = 'All',
    [string]$UnityPath,
    [string]$OutputPath,
    [ValidateRange(1, 120)]
    [int]$TimeoutMinutes = 30
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$testModes = @('EditMode', 'PlayMode')
$selectedStages = switch ($Mode) {
    'All' { 'Catalogs'; 'EditMode'; 'PlayMode'; 'Build' }
    'Tests' { $testModes }
    default { $Mode }
}

function Invoke-Unity {
    param([string[]]$Arguments)

    $argsLine = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $process = Start-Process -FilePath $unity -WorkingDirectory $project -WindowStyle Hidden -ArgumentList $argsLine -PassThru
    try {
        if (!$process.WaitForExit($TimeoutMinutes * 60000)) {
            try {
                $process.Kill()
                $process.WaitForExit()
            } catch [InvalidOperationException] {
                if (!$process.HasExited) { throw }
            }
            throw "Unity exceeded the ${TimeoutMinutes}-minute stage timeout."
        }
        return $process.ExitCode
    } finally {
        $process.Dispose()
    }
}

function Read-TestResult {
    param([string]$Path, [string]$Platform)

    [xml]$xml = Get-Content -Raw -LiteralPath $Path
    $root = $xml.SelectSingleNode('/test-run')
    if (!$root -or !$root.SelectSingleNode("./test-suite/properties/property[@name='platform' and @value='$Platform']")) {
        throw "Expected a Unity $Platform test-run in $Path."
    }
    $assembly = $root.SelectSingleNode(".//test-suite[@type='Assembly' and @name='FleetSurvival.$Platform.Tests.dll']")
    if (!$assembly) { throw "The project $Platform test assembly did not run." }

    $cases = $root.SelectNodes('.//test-case')
    $ignored = @($root.SelectNodes(".//test-case[@result='Skipped' and @runstate='Ignored']") |
        ForEach-Object {
            [ordered]@{
                name = $_.GetAttribute('fullname')
                reason = $_.SelectSingleNode('reason/message').InnerText
            }
        })
    $counts = [ordered]@{
        result = $root.GetAttribute('result')
        total = $cases.Count
        passed = $root.SelectNodes(".//test-case[@result='Passed']").Count
        failed = $root.SelectNodes(".//test-case[@result='Failed']").Count
        skipped = $root.SelectNodes(".//test-case[@result='Skipped']").Count
        inconclusive = $root.SelectNodes(".//test-case[@result='Inconclusive']").Count
        projectTotal = $assembly.SelectNodes('.//test-case').Count
        projectPassed = $assembly.SelectNodes(".//test-case[@result='Passed']").Count
        ignored = $ignored
    }
    $headings = @('passed', 'failed', 'skipped', 'inconclusive', 'total')
    foreach ($heading in $headings) {
        if ($root.GetAttribute($heading) -ne [string]$counts[$heading]) {
            throw "Unity XML has inconsistent '$heading' for $Platform."
        }
    }
    return $counts
}

$run = $null
$exitCode = 1
$stage = 'Environment'
$report = [ordered]@{
    status = 'FAIL'
    gitSha = $null
    dirty = $null
    unityRequired = $null
    unityVersion = $null
    unityPath = $null
    project = $project
    mode = $Mode
    started = [DateTimeOffset]::Now.ToString('o')
    finished = $null
    failedStage = $null
    error = $null
    stages = [ordered]@{}
}
foreach ($name in @('Environment', 'Catalogs', 'EditMode', 'PlayMode', 'Build')) {
    $status = if ($name -eq 'Environment' -or $name -in $selectedStages) { 'NOT_RUN' } else { 'NOT_REQUESTED' }
    $report.stages[$name] = [ordered]@{ status = $status }
}

try {
    if (!$OutputPath) { $OutputPath = Join-Path $project 'TestResults/ProjectChecks' }
    $output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
    $id = '{0:yyyyMMdd-HHmmss}-{1}' -f (Get-Date), [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $run = Join-Path $output $id
    [IO.Directory]::CreateDirectory($output) | Out-Null
    New-Item -ItemType Directory -Path $run | Out-Null
    Write-Host "Run directory: $run"

    if ($env:OS -ne 'Windows_NT' -or ![Environment]::Is64BitOperatingSystem) {
        throw 'Project checks require 64-bit Windows.'
    }

    $git = (Get-Command git -CommandType Application).Source
    $sha = & $git -C $project rev-parse --verify HEAD
    if ($LASTEXITCODE -ne 0 -or $sha -notmatch '^[0-9a-f]{40,64}$') { throw 'Cannot determine Git HEAD.' }
    $report.gitSha = $sha
    $changes = & $git -C $project status --porcelain --untracked-files=normal
    if ($LASTEXITCODE -ne 0) { throw 'Cannot read Git working-tree status.' }
    # A user-selected output directory inside the project may itself be untracked.
    $report.dirty = [bool]$changes

    $projectVersion = Get-Content -Raw -LiteralPath (Join-Path $project 'ProjectSettings/ProjectVersion.txt')
    if ($projectVersion -notmatch '(?m)^m_EditorVersionWithRevision: ([^\s]+) \(([0-9a-f]+)\)\s*$') {
        throw 'Cannot determine the Unity version and revision from ProjectVersion.txt.'
    }
    $requiredVersion = $Matches[1]
    $requiredRevision = $Matches[2]
    $report.unityRequired = "$requiredVersion ($requiredRevision)"
    if (!$UnityPath) {
        $UnityPath = Join-Path $env:ProgramFiles "Unity/Hub/Editor/$requiredVersion/Editor/Unity.exe"
    }
    $candidate = Get-Item -LiteralPath $UnityPath
    if ($candidate.PSIsContainer -or $candidate.Extension -ne '.exe') {
        throw "Expected a Unity Editor executable at $UnityPath."
    }
    $unity = $candidate.FullName
    $report.unityPath = $unity
    $report.unityVersion = $candidate.VersionInfo.ProductVersion
    if ($report.unityVersion -ne "${requiredVersion}_${requiredRevision}") {
        throw "Unity version '$($report.unityVersion)' does not match '$($report.unityRequired)'."
    }
    $report.stages.Environment.status = 'PASS'

    $commonArgs = @('-batchmode', '-nographics', '-projectPath', $project, '-buildTarget', 'Win64')
    foreach ($stage in $selectedStages) {
        $details = $report.stages[$stage]
        $details.log = Join-Path $run "$stage.log"
        $unityArgs = $commonArgs + @('-logFile', $details.log)
        Write-Host "Running $stage"
        if ($stage -eq 'Catalogs') {
            $unityArgs += @('-quit', '-executeMethod', 'FleetSurvival.Editor.GunWindowsBuild.ValidateCatalogs')
        } elseif ($stage -eq 'Build') {
            $player = Join-Path $run 'Windows-x64/FleetSurvival.exe'
            $unityArgs += @('-quit', '-executeMethod', 'FleetSurvival.Editor.GunWindowsBuild.BuildCombatPreview',
                '-fleet-build-output', $player)
        } else {
            $details.xml = Join-Path $run "$stage.xml"
            $unityArgs += @('-runTests', '-testPlatform', $stage, '-testResults', $details.xml)
        }

        $details.unityExitCode = Invoke-Unity -Arguments $unityArgs
        if ($stage -in $testModes -and (Test-Path -LiteralPath $details.xml -PathType Leaf)) {
            $details.tests = Read-TestResult -Path $details.xml -Platform $stage
        }
        if ($details.unityExitCode -ne 0) { throw "Unity returned exit code $($details.unityExitCode)." }
        if (!(Test-Path -LiteralPath $details.log -PathType Leaf)) { throw 'Unity did not produce its log.' }

        if ($stage -eq 'Build') {
            foreach ($file in @($player, (Join-Path $run 'Windows-x64/UnityPlayer.dll'),
                    (Join-Path $run 'Windows-x64/FleetSurvival_Data/Managed/FleetSurvival.Combat.dll'),
                    (Join-Path $run 'Windows-x64/MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll'))) {
                if (!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -eq 0) {
                    throw "Build output missing or empty: $file"
                }
            }
            $details.player = $player
        } elseif ($stage -in $testModes) {
            $tests = $details.tests
            if (!$tests -or $tests.projectPassed -eq 0 -or $tests.failed -or $tests.inconclusive -or
                $tests.skipped -ne $tests.ignored.Count -or $tests.total -ne ($tests.passed + $tests.skipped) -or
                $tests.result -notin @('Passed', 'Skipped:Ignored')) {
                throw 'Tests failed, were incomplete, or contain an unexpected skip. See the XML and Unity log.'
            }
        }
        $details.status = 'PASS'
    }
    $report.status = 'PASS'
    $exitCode = 0
} catch {
    $report.failedStage = $stage
    $report.stages[$stage].status = 'FAIL'
    $report.error = $_.Exception.Message
    [Console]::Error.WriteLine("$stage failed: $($report.error)")
}

if ($run -and (Test-Path -LiteralPath $run -PathType Container)) {
    $report.finished = [DateTimeOffset]::Now.ToString('o')
    $jsonPath = Join-Path $run 'Summary.json'
    $markdownPath = Join-Path $run 'Summary.md'
    try {
        $summary = @(
            "# Fleet Survival project checks ($($report.status))", '',
            "- Git SHA: $($report.gitSha)",
            "- Dirty working tree: $($report.dirty)",
            "- Unity: $($report.unityVersion) (expected $($report.unityRequired))",
            "- Mode: $Mode",
            "- Started: $($report.started)",
            "- Finished: $($report.finished)"
        )
        if ($report.failedStage) { $summary += "- $($report.failedStage) failed. $($report.error)" }
        foreach ($entry in $report.stages.GetEnumerator()) {
            $detail = $entry.Value
            $summary += @('', "## $($entry.Key) ($($detail.status))", '')
            if ($detail.log) { $summary += "- Log: $($detail.log)" }
            if ($detail.xml) { $summary += "- XML: $($detail.xml)" }
            if ($detail.Contains('unityExitCode')) { $summary += "- Unity exit: $($detail.unityExitCode)" }
            if ($detail.tests) {
                $t = $detail.tests
                $summary += "- Project tests passed: $($t.projectPassed)/$($t.projectTotal)"
                $summary += "- All suites: $($t.passed) passed, $($t.failed) failed, $($t.inconclusive) inconclusive, $($t.skipped) skipped"
                foreach ($ignored in $t.ignored) { $summary += "  - $($ignored.name) (ignored). $($ignored.reason)" }
            }
            if ($detail.player) { $summary += "- Player: $($detail.player)" }
        }
        $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $jsonPath -Encoding UTF8
        $summary | Set-Content -LiteralPath $markdownPath -Encoding UTF8
    } catch {
        Remove-Item -LiteralPath $jsonPath, $markdownPath -ErrorAction SilentlyContinue
        [Console]::Error.WriteLine("Could not save the run report: $($_.Exception.Message)")
        $exitCode = 1
    }
}
exit $exitCode
