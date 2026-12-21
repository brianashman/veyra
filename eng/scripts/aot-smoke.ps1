# Publishes Veyra.Cli with Native AOT and runs the Phase 0/1 smoke check.
[CmdletBinding()]
param(
    [Parameter()]
    [ValidateSet('win-x64', 'linux-x64', 'osx-arm64')]
    [string]$Rid = 'win-x64',

    [Parameter()]
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [Parameter()]
    [string]$ProjectPath = 'src/Veyra.Cli/Veyra.Cli.csproj',

    [Parameter()]
    [ValidateRange(1, 100)]
    [int]$WarmupRuns = 3,

    [Parameter()]
    [ValidateRange(1, 100)]
    [int]$MeasureRuns = 20
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$resolvedProject = Join-Path $repoRoot $ProjectPath
$outputDir = Join-Path $repoRoot "artifacts/aot/$Rid"
if (Test-Path $outputDir) {
    Remove-Item -Path $outputDir -Recurse -Force
}
New-Item -ItemType Directory -Path $outputDir -Force | Out-Null

$sdkVersion = (dotnet --version).Trim()
$restoreArgs = @('restore', $resolvedProject, '--locked-mode')
Write-Host "Restoring in locked mode: dotnet $($restoreArgs -join ' ')"
& dotnet @restoreArgs
if ($LASTEXITCODE -ne 0) {
    throw "Locked restore failed with exit code $LASTEXITCODE."
}

$publishArgs = @(
    'publish',
    $resolvedProject,
    '-c', $Configuration,
    '-r', $Rid,
    '--no-restore',
    '-p:PublishAot=true',
    '-p:TrimmerSingleWarn=false',
    '-o', $outputDir
)

Write-Host "Publishing Native AOT binary: dotnet $($publishArgs -join ' ')"
$publishOutput = & dotnet @publishArgs 2>&1
$publishExitCode = $LASTEXITCODE
$publishOutput | ForEach-Object { Write-Host $_ }
if ($publishExitCode -ne 0) {
    throw "Native AOT publish failed with exit code $publishExitCode."
}

$exeName = if ($Rid.StartsWith('win-', [System.StringComparison]::OrdinalIgnoreCase)) { 'veyra.exe' } else { 'veyra' }
$binaryPath = Join-Path $outputDir $exeName
if (-not (Test-Path $binaryPath)) {
    throw "Expected published binary not found at $binaryPath."
}

$binarySizeBytes = (Get-Item $binaryPath).Length
$nativeLibs = Get-ChildItem -Path $outputDir -File | Where-Object {
    $_.Extension -in @('.dll', '.so', '.dylib')
}
$nativeSizeBytes = ($nativeLibs | Measure-Object -Property Length -Sum).Sum
if ($null -eq $nativeSizeBytes) {
    $nativeSizeBytes = 0
}

for ($i = 0; $i -lt $WarmupRuns; $i++) {
    & $binaryPath version | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Smoke warmup run $($i + 1) exited with code $LASTEXITCODE."
    }
}

$smokeData = Join-Path $outputDir "smoke-data"
& $binaryPath --data-dir $smokeData generate -s admin-discovery-troubleshooting --days 3 --employees 8 --warm-up-days 0 --seed 1 --bundle learner | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "Phase 1 smoke: generate exited with code $LASTEXITCODE."
}
& $binaryPath --data-dir $smokeData validate last | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "Phase 1 smoke: validate exited with code $LASTEXITCODE."
}
Remove-Item -Path $smokeData -Recurse -Force

# Determinism (QA-2): the Native AOT binary must reproduce the pinned canonical digests.
$goldenFile = Join-Path $repoRoot "eng/determinism/golden-digests.txt"
foreach ($line in Get-Content $goldenFile) {
    if ($line.Length -eq 0 -or $line.StartsWith("#")) { continue }
    $p = $line.Split(" ")
    $detData = Join-Path $outputDir "determinism-data"
    $json = & $binaryPath --data-dir $detData --output json --progress none generate -s $p[0] --seed $p[1] --employees $p[2] --days $p[3] --warm-up-days $p[4] --export native:evtx-xml | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $json.data.canonicalDigest -ne $p[5]) {
        throw "Determinism check failed for $($p[0]): expected $($p[5]) but got $($json.data.canonicalDigest)."
    }
    Remove-Item -Path $detData -Recurse -Force
}

$samplesMs = [System.Collections.Generic.List[double]]::new($MeasureRuns)
for ($i = 0; $i -lt $MeasureRuns; $i++) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    & $binaryPath version | Out-Null
    $sw.Stop()
    if ($LASTEXITCODE -ne 0) {
        throw "Smoke timed run $($i + 1) exited with code $LASTEXITCODE."
    }
    $samplesMs.Add($sw.Elapsed.TotalMilliseconds)
}

$samplesMs.Sort()
$mid = [int][Math]::Floor($samplesMs.Count / 2)
$medianMs = if ($samplesMs.Count % 2 -eq 1) {
    $samplesMs[$mid]
} else {
    ($samplesMs[$mid - 1] + $samplesMs[$mid]) / 2.0
}

$summaryLines = @(
    "rid: $Rid",
    "sdk: $sdkVersion",
    "configuration: $Configuration",
    "project: $ProjectPath",
    "binary: $exeName",
    "binary_bytes: $binarySizeBytes",
    "native_libs_bytes: $nativeSizeBytes",
    "cold_start_median_ms: $([Math]::Round($medianMs, 2))",
    "samples: $MeasureRuns",
    "phase1_smoke: passed (version, generate, validate, golden digests)"
)

$summaryPath = Join-Path $outputDir 'summary.txt'
Set-Content -Path $summaryPath -Value ($summaryLines -join "`n") -NoNewline
Add-Content -Path $summaryPath -Value "`n" -NoNewline

$summaryLines | ForEach-Object { Write-Host $_ }
