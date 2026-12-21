<#
.SYNOPSIS
Removes a Veyra installation made by install.ps1 and its user PATH entry. No administrator rights needed. User data is never touched.
.PARAMETER InstallDir
Install folder. Default: %LOCALAPPDATA%\Programs\Veyra.
.PARAMETER PathStoreFile
Test hook: keep the "user PATH" in this text file instead of the registry.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param([string]$InstallDir, [string]$PathStoreFile)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'VeyraInstall.Common.ps1')
$sw = [Diagnostics.Stopwatch]::StartNew()
$warnings = [System.Collections.Generic.List[string]]::new(); $errors = [System.Collections.Generic.List[string]]::new()
$files = 0; $bytes = 0L; $pathUpdated = 'No'; $found = 'No'; $version = 'unknown'; $status = 'FAILED'
if (-not $InstallDir) { $InstallDir = Get-DefaultInstallDir }
$InstallDir = ConvertTo-NormalDir $InstallDir
try {
    $m = Read-Manifest $InstallDir
    if ($m) { $found = 'Yes'; $version = "$($m.version)" }
    elseif (Test-Path -LiteralPath $InstallDir) { $warnings.Add('No install manifest found; no files were removed because they cannot be attributed to the installer.') }
    else { $warnings.Add('No installation found at this location.') }
    if ($m) {
        foreach ($n in @($m.files)) {
            if ($n -ne (Split-Path $n -Leaf)) { $warnings.Add("Skipped unexpected manifest entry: $n"); continue }   # only plain file names directly inside the install folder
            $p = Join-Path $InstallDir $n
            if (-not (Test-Path -LiteralPath $p -PathType Leaf)) { $warnings.Add("Already missing: $n"); continue }
            $len = (Get-Item -LiteralPath $p).Length
            if ($PSCmdlet.ShouldProcess($p, 'Remove file')) { try { Remove-Item -LiteralPath $p -Force; $files++; $bytes += $len; Write-Verbose "Removed $n" } catch { $errors.Add("Could not remove ${n}: $($_.Exception.Message)") } } else { $files++; $bytes += $len }
        }
        $mp = Join-Path $InstallDir $script:ManifestName
        if ($errors.Count -eq 0 -and $PSCmdlet.ShouldProcess($mp, 'Remove manifest')) { Remove-Item -LiteralPath $mp -Force }
        if ($PSCmdlet.ShouldProcess($InstallDir, 'Remove folder if empty') -and (Test-Path -LiteralPath $InstallDir) -and -not (Get-ChildItem -LiteralPath $InstallDir -Force)) { Remove-Item -LiteralPath $InstallDir }
        elseif (Test-Path -LiteralPath $InstallDir) { $left = @(Get-ChildItem -LiteralPath $InstallDir -Force).Count; if ($left -gt 0 -and -not $WhatIfPreference) { $warnings.Add("The install folder still contains $left item(s) that were not installed by Veyra; they were left alone.") } }
    }
    $cur = Get-UserPath $PathStoreFile
    if (Test-PathContains $cur $InstallDir) { if ($PSCmdlet.ShouldProcess('user PATH', "Remove $InstallDir")) { Set-UserPath (Remove-PathEntry $cur $InstallDir) $PathStoreFile; $pathUpdated = 'Yes (entry removed)' } else { $pathUpdated = 'Not changed (WhatIf)' } } else { $pathUpdated = 'No (entry not present)' }
    $status = if ($errors.Count -gt 0) { 'FAILED' } elseif ($WhatIfPreference) { 'WHATIF (no changes made)' } elseif ($warnings.Count -gt 0) { 'PARTIAL' } else { 'SUCCESS' }
} catch { $errors.Add($_.Exception.Message); $status = 'FAILED' }
$sw.Stop()
Write-Summary 'VEYRA UNINSTALL SUMMARY' ([ordered]@{ 'Status' = $status; 'Version' = $version; 'Installation' = $InstallDir; 'Install detected' = $found; 'Files removed' = $files; 'Data removed' = (Format-Bytes $bytes); 'PATH updated' = $pathUpdated; 'User data' = 'Preserved (never touched)'; 'Warnings' = $warnings.Count; 'Errors' = $errors.Count; 'Duration' = ('{0:N2} seconds' -f $sw.Elapsed.TotalSeconds) })
foreach ($w in $warnings) { Write-Host "WARNING: $w" -ForegroundColor Yellow }
foreach ($e in $errors) { Write-Host "ERROR: $e" -ForegroundColor Red }
if ($status -eq 'FAILED') { exit 1 } elseif ($status -eq 'PARTIAL') { exit 2 } else { exit 0 }
