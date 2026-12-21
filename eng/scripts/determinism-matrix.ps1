# Runs the determinism test suite across culture and TZ environment perturbations.
[CmdletBinding()]
param(
    [Parameter()]
    [string]$Rid = 'win-x64',

    [Parameter()]
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$testProject = Join-Path $repoRoot 'tests/Veyra.Tests/Veyra.Tests.csproj'
$cultures = @('en-US', 'tr-TR', 'de-DE', 'ja-JP')
$timeZones = @('UTC', 'America/New_York', 'Asia/Tokyo')

$outputDir = Join-Path $repoRoot 'artifacts/determinism'
New-Item -ItemType Directory -Path $outputDir -Force | Out-Null

$results = [System.Collections.Generic.List[hashtable]]::new()

$origCulture = $env:LC_ALL
$origLang = $env:LANG
$origTz = $env:TZ

try {
    foreach ($culture in $cultures) {
        foreach ($tz in $timeZones) {
            $env:LC_ALL = $culture
            $env:LANG = $culture
            $env:TZ = $tz

            Write-Host "Determinism run: rid=$Rid culture=$culture tz=$tz"
            & dotnet test --project $testProject --no-build -c $Configuration -- --filter-trait 'Category=Determinism'
            $exitCode = $LASTEXITCODE
            $results.Add(@{
                culture = $culture
                tz = $tz
                exitCode = $exitCode
            })
            if ($exitCode -ne 0) {
                throw "Determinism test failed for culture=$culture tz=$tz (exit code $exitCode)."
            }
        }
    }
}
finally {
    $env:LC_ALL = $origCulture
    $env:LANG = $origLang
    $env:TZ = $origTz
}

$report = @{
    rid = $Rid
    configuration = $Configuration
    sdk = (dotnet --version).Trim()
    runs = $results
}
$reportPath = Join-Path $outputDir "$Rid.json"
$json = $report | ConvertTo-Json -Depth 4
Set-Content -Path $reportPath -Value ($json.Replace("`r`n", "`n") + "`n") -NoNewline
Write-Host "Wrote determinism matrix report to $reportPath"
