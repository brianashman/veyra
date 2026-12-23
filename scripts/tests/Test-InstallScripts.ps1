# Exercises install.ps1 / uninstall.ps1 in temporary folders with a file standing in for the user PATH. The real PATH and registry are never touched.
param([string]$Source = (Join-Path (Split-Path $PSScriptRoot -Parent | Split-Path -Parent) 'src\Veyra.Cli\bin\Release\net11.0\veyra.exe'))
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$root = Join-Path ([IO.Path]::GetTempPath()) ("veyra-inst " + [guid]::NewGuid().ToString('N'))   # contains a space
New-Item -ItemType Directory -Path $root | Out-Null
$dir = Join-Path $root 'Install Dir'; $pathFile = Join-Path $root 'path.txt'; $data = Join-Path $root 'data'
New-Item -ItemType Directory -Path $data | Out-Null; Set-Content (Join-Path $data 'settings.json') '{"keep":"me"}'
Set-Content $pathFile 'C:\Windows;C:\Other' -NoNewline
$failures = 0
function Check([string]$Name, [bool]$Ok) { if ($Ok) { Write-Host "PASS $Name" } else { Write-Host "FAIL $Name" -ForegroundColor Red; $script:failures++ } }
function Run([string]$Script, [string[]]$More) { $o = & pwsh -NoProfile -File (Join-Path $scripts $Script) -InstallDir $dir -PathStoreFile $pathFile @More 2>&1 | Out-String; [pscustomobject]@{ Code = $LASTEXITCODE; Out = $o } }
function PathCount { @((Get-Content $pathFile -Raw) -split ';' | Where-Object { $_ -ieq $dir }).Count }
try {
    $r = Run 'install.ps1' @('-Source', $Source, '-WhatIf')
    Check 'WhatIf changes nothing' ((-not (Test-Path $dir)) -and (PathCount) -eq 0 -and $r.Code -eq 0 -and $r.Out -match 'WHATIF')
    $r = Run 'install.ps1' @('-Source', (Join-Path $root 'missing\veyra.exe'))
    Check 'missing executable fails cleanly' ($r.Code -eq 1 -and (-not (Test-Path $dir)) -and (PathCount) -eq 0 -and $r.Out -match 'FAILED')
    $r = Run 'install.ps1' @('-Source', $Source, '-Verbose')
    Check 'install succeeds (path with spaces)' ($r.Code -eq 0 -and $r.Out -match 'Status:\s+SUCCESS' -and $r.Out -match 'Executable verified:\s+Yes' -and (Test-Path (Join-Path $dir 'veyra.exe')))
    Check 'PATH entry added once, others kept' ((PathCount) -eq 1 -and (Get-Content $pathFile -Raw) -like 'C:\Windows;C:\Other;*')
    Check 'installed exe runs' ((& (Join-Path $dir 'veyra.exe') version) -match '^veyra ')
    $r = Run 'install.ps1' @('-Source', $Source)
    Check 'reinstall is idempotent' ($r.Code -eq 0 -and (PathCount) -eq 1 -and $r.Out -match 'Existing install:\s+Yes')
    Set-Content (Join-Path $dir 'unrelated.txt') 'mine'
    $r = Run 'uninstall.ps1' @('-WhatIf')
    Check 'uninstall WhatIf changes nothing' ((Test-Path (Join-Path $dir 'veyra.exe')) -and (PathCount) -eq 1)
    $r = Run 'uninstall.ps1' @()
    Check 'uninstall removes managed files and PATH entry only' ((-not (Test-Path (Join-Path $dir 'veyra.exe'))) -and (Test-Path (Join-Path $dir 'unrelated.txt')) -and (PathCount) -eq 0 -and (Get-Content $pathFile -Raw) -eq 'C:\Windows;C:\Other')
    Check 'unrelated files reported, exit PARTIAL' ($r.Code -eq 2 -and $r.Out -match 'Status:\s+PARTIAL')
    Check 'user data preserved' ((Get-Content (Join-Path $data 'settings.json') -Raw) -match 'keep')
    Remove-Item (Join-Path $dir 'unrelated.txt')
    $r = Run 'uninstall.ps1' @()
    Check 'uninstall of a missing install does not fail' ($r.Code -eq 2 -and $r.Out -notmatch 'FAILED')
} finally { Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue }
if ($failures) { Write-Host "$failures check(s) failed" -ForegroundColor Red; exit 1 } else { Write-Host 'All checks passed' }
