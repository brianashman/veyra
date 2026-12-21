# Shared helpers for install.ps1 and uninstall.ps1. Dot-sourced; not run directly.
Set-StrictMode -Version Latest

$script:ManifestName = '.veyra-install.json'

function Get-DefaultInstallDir { Join-Path $env:LOCALAPPDATA 'Programs\Veyra' }

# PATH store: the user's registry value, or a plain text file when -PathStoreFile is given (used by tests so the real PATH is never touched).
function Get-UserPath([string]$PathStoreFile) {
    if ($PathStoreFile) { if (Test-Path -LiteralPath $PathStoreFile) { return (Get-Content -LiteralPath $PathStoreFile -Raw).Trim() } else { return '' } }
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $false)
    try { $v = $key.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames); if ($null -eq $v) { '' } else { [string]$v } } finally { $key.Close() }
}

function Set-UserPath([string]$Value, [string]$PathStoreFile) {
    if ($PathStoreFile) { Set-Content -LiteralPath $PathStoreFile -Value $Value -NoNewline -Encoding UTF8; return }
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
    try { $key.SetValue('Path', $Value, [Microsoft.Win32.RegistryValueKind]::ExpandString) } finally { $key.Close() }
    # Tell running shells and Explorer that the environment changed (best effort).
    try {
        Add-Type -Namespace Veyra -Name Native -MemberDefinition '[System.Runtime.InteropServices.DllImport("user32.dll", SetLastError=true, CharSet=System.Runtime.InteropServices.CharSet.Auto)] public static extern System.IntPtr SendMessageTimeout(System.IntPtr h, uint m, System.UIntPtr w, string l, uint f, uint t, out System.UIntPtr r);' -ErrorAction Stop
        $r = [UIntPtr]::Zero; [void][Veyra.Native]::SendMessageTimeout([IntPtr]0xffff, 0x1A, [UIntPtr]::Zero, 'Environment', 2, 2000, [ref]$r)
    } catch { }
}

function ConvertTo-NormalDir([string]$Dir) { [System.IO.Path]::GetFullPath($Dir).TrimEnd('\') }

function Split-PathList([string]$Value) { @($Value -split ';' | Where-Object { $_ -ne '' }) }

function Test-PathContains([string]$Value, [string]$Dir) {
    $want = ConvertTo-NormalDir $Dir
    foreach ($e in Split-PathList $Value) {
        $x = [Environment]::ExpandEnvironmentVariables($e).TrimEnd('\')
        if ($x -ieq $want) { return $true }
    }
    $false
}

function Remove-PathEntry([string]$Value, [string]$Dir) {
    $want = ConvertTo-NormalDir $Dir
    $kept = foreach ($e in Split-PathList $Value) { if ([Environment]::ExpandEnvironmentVariables($e).TrimEnd('\') -ine $want) { $e } }
    ($kept -join ';')
}

function Read-Manifest([string]$Dir) {
    $p = Join-Path $Dir $script:ManifestName
    if (-not (Test-Path -LiteralPath $p)) { return $null }
    try { Get-Content -LiteralPath $p -Raw | ConvertFrom-Json } catch { $null }
}

function Format-Bytes([long]$Bytes) { if ($Bytes -ge 1MB) { '{0:N1} MB' -f ($Bytes / 1MB) } elseif ($Bytes -ge 1KB) { '{0:N1} KB' -f ($Bytes / 1KB) } else { "$Bytes bytes" } }

function Write-Summary([string]$Title, [System.Collections.Specialized.OrderedDictionary]$Rows) {
    $line = '-' * 40
    Write-Host ''; Write-Host $Title; Write-Host $line
    foreach ($k in $Rows.Keys) { Write-Host ('{0,-21}{1}' -f ($k + ':'), $Rows[$k]) }
    Write-Host $line
}
