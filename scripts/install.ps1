<#
.SYNOPSIS
Installs Veyra for the current user and adds it to the user PATH. No administrator rights needed.
.PARAMETER Source
Path to veyra.exe (its folder is copied: veyra.exe, *.dll, *.runtimeconfig.json, *.deps.json). Default: the AOT build in artifacts, then the Release build.
.PARAMETER InstallDir
Install folder. Default: %LOCALAPPDATA%\Programs\Veyra. User data (%LOCALAPPDATA%\Veyra) is never touched.
.PARAMETER PathStoreFile
Test hook: keep the "user PATH" in this text file instead of the registry.
.EXAMPLE
.\scripts\install.ps1 -WhatIf -Verbose
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param([string]$Source, [string]$InstallDir, [string]$PathStoreFile)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'VeyraInstall.Common.ps1')
$sw = [Diagnostics.Stopwatch]::StartNew()
$warnings = [System.Collections.Generic.List[string]]::new(); $errors = [System.Collections.Generic.List[string]]::new()
$files = 0; $bytes = 0L; $pathUpdated = 'No'; $verified = 'No'; $existing = 'No'; $version = 'unknown'; $status = 'FAILED'
if (-not $InstallDir) { $InstallDir = Get-DefaultInstallDir }
$InstallDir = ConvertTo-NormalDir $InstallDir
$changed = $false; $copied = @()
try {
    if (-not $Source) {
        $root = Split-Path $PSScriptRoot -Parent
        foreach ($c in @('artifacts\aot\win-x64\veyra.exe', 'src\Veyra.Cli\bin\Release\net10.0\veyra.exe')) { $p = Join-Path $root $c; if (Test-Path -LiteralPath $p) { $Source = $p; break } }
    }
    if (-not $Source -or -not (Test-Path -LiteralPath $Source -PathType Leaf)) { throw "Veyra executable not found. Build it first (see docs/USAGE.md) or pass -Source <path to veyra.exe>." }
    $srcDir = Split-Path (Resolve-Path -LiteralPath $Source).Path -Parent
    if ((Split-Path $Source -Leaf) -ine 'veyra.exe') { throw "-Source must point to veyra.exe." }
    $set = @(Get-ChildItem -LiteralPath $srcDir -File | Where-Object { $_.Name -ieq 'veyra.exe' -or $_.Name -like '*.dll' -or $_.Name -like '*.runtimeconfig.json' -or $_.Name -like '*.deps.json' })
    $old = Read-Manifest $InstallDir
    if ($old) { $existing = "Yes (version $($old.version))"; Write-Verbose "Existing installation found in $InstallDir" }
    elseif (Test-Path -LiteralPath (Join-Path $InstallDir 'veyra.exe')) { $existing = 'Yes (not installed by this script)'; $warnings.Add('veyra.exe already exists in the install folder without a manifest; it will be replaced, other files are left alone.') }
    if ($existing -ne 'No' -and $existing -notlike 'Yes (version*') { }
    $total = ($set | Measure-Object Length -Sum).Sum
    if ($PSCmdlet.ShouldProcess($InstallDir, "Copy $($set.Count) files ($(Format-Bytes $total))")) {
        New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null; $changed = $true
        foreach ($f in $set) { Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $InstallDir $f.Name) -Force; $copied += $f.Name; $files++; $bytes += $f.Length; Write-Verbose "Copied $($f.Name)" }
        $exe = Join-Path $InstallDir 'veyra.exe'
        $out = & $exe version 2>&1; $code = $LASTEXITCODE
        if ($code -ne 0 -or "$out" -notmatch '^veyra\s+(\S+)') { throw "The installed executable failed verification (exit $code): $out" }
        $version = $Matches[1]; $verified = 'Yes'
        # Remove files of the previous installation that this version no longer ships (only files the old manifest lists).
        if ($old) { foreach ($n in @($old.files)) { if ($copied -notcontains $n) { $p = Join-Path $InstallDir $n; if (Test-Path -LiteralPath $p -PathType Leaf) { Remove-Item -LiteralPath $p -Force; Write-Verbose "Removed stale $n" } } } }
        [ordered]@{ format = 'veyra.install/1'; version = $version; installedAt = (Get-Date).ToString('o'); files = $copied } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $InstallDir $script:ManifestName) -Encoding UTF8
        # PATH is changed last, only after the executable verified, so a failed install never leaves a PATH entry pointing at nothing.
        $cur = Get-UserPath $PathStoreFile
        if (Test-PathContains $cur $InstallDir) { $pathUpdated = 'No (already present)' }
        elseif ($PSCmdlet.ShouldProcess('user PATH', "Add $InstallDir")) { Set-UserPath ((@(Split-PathList $cur) + $InstallDir) -join ';') $PathStoreFile; $pathUpdated = 'Yes'; $warnings.Add('Open a new terminal for the PATH change to take effect.') }
        $status = if ($warnings.Count -gt 0 -and $warnings[0] -notlike 'Open a new*') { 'PARTIAL' } else { 'SUCCESS' }
    } else { $status = 'WHATIF (no changes made)'; $pathUpdated = 'Not changed (WhatIf)'; $verified = 'Not run (WhatIf)'; $files = $set.Count; $bytes = $total }
} catch {
    $errors.Add($_.Exception.Message)
    if ($changed) { # roll back a failed fresh install; an upgrade keeps its previous manifest
        if (-not (Read-Manifest $InstallDir)) { foreach ($n in $copied) { Remove-Item -LiteralPath (Join-Path $InstallDir $n) -Force -ErrorAction SilentlyContinue }; if (-not (Get-ChildItem -LiteralPath $InstallDir -Force -ErrorAction SilentlyContinue)) { Remove-Item -LiteralPath $InstallDir -ErrorAction SilentlyContinue } }
        $warnings.Add('Installation was rolled back where possible; the PATH was not changed.')
    }
    $status = 'FAILED'
}
$sw.Stop()
Write-Summary 'VEYRA INSTALLATION SUMMARY' ([ordered]@{ 'Status' = $status; 'Version' = $version; 'Installation' = $InstallDir; 'Existing install' = $existing; 'Files installed' = $files; 'Data installed' = (Format-Bytes $bytes); 'PATH updated' = $pathUpdated; 'Executable verified' = $verified; 'Warnings' = $warnings.Count; 'Errors' = $errors.Count; 'Duration' = ('{0:N2} seconds' -f $sw.Elapsed.TotalSeconds) })
foreach ($w in $warnings) { Write-Host "WARNING: $w" -ForegroundColor Yellow }
foreach ($e in $errors) { Write-Host "ERROR: $e" -ForegroundColor Red }
if ($status -eq 'FAILED') { exit 1 } elseif ($status -eq 'PARTIAL') { exit 2 } else { exit 0 }
