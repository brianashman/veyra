# Verifies that checked-in JSON Schemas under schemas/ match the schema exporter output.
# Phase 0 provides the script skeleton; the CLI schema export command lands in Phase 1.
[CmdletBinding()]
param(
    [Parameter()]
    [switch]$Check
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$schemasDir = Join-Path $repoRoot 'schemas'
if (-not (Test-Path $schemasDir)) {
    Write-Host 'schemas/ does not exist yet (Phase 0 skeleton; schema export CLI command lands in Phase 1).'
    exit 0
}

if ($Check) {
    $status = & git -C $repoRoot status --porcelain -- schemas/
    if ($LASTEXITCODE -ne 0) {
        throw "git status failed with exit code $LASTEXITCODE."
    }
    if (-not [string]::IsNullOrWhiteSpace($status)) {
        Write-Error "schemas/ has uncommitted changes:`n$status"
        exit 1
    }
    Write-Host 'schemas/ is clean.'
}
else {
    Write-Host 'Phase 0: schema regeneration command is not yet wired in Veyra.Cli (lands in Phase 1).'
}
