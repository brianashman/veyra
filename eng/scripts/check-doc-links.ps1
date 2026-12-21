# Validates relative file links and heading anchors across Markdown documentation.
[CmdletBinding()]
param(
    [Parameter()]
    [string[]]$Paths = @('README.md', 'docs')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

function ConvertTo-HeadingSlug {
    param([string]$Heading)
    $slug = $Heading.Trim().ToLowerInvariant()
    # Remove inline markdown formatting (links, code ticks, emphasis)
    $slug = [System.Text.RegularExpressions.Regex]::Replace($slug, '\[([^\]]+)\]\([^\)]+\)', '$1')
    $slug = $slug.Replace('`', '')
    $slug = [System.Text.RegularExpressions.Regex]::Replace($slug, '[^\p{L}\p{N}\s\-_]', '')
    $slug = [System.Text.RegularExpressions.Regex]::Replace($slug, '\s', '-')
    return $slug
}

$anchorCache = @{}

function Get-FileAnchors {
    param([string]$FilePath)
    $fullPath = [System.IO.Path]::GetFullPath($FilePath)
    if ($anchorCache.ContainsKey($fullPath)) {
        return $anchorCache[$fullPath]
    }

    $anchors = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $counts = @{}
    $inFence = $false
    $lines = Get-Content -Path $fullPath -Encoding UTF8

    foreach ($line in $lines) {
        if ($line -match '^\s*(```|~~~)') {
            $inFence = -not $inFence
            continue
        }
        if ($inFence) {
            continue
        }
        if ($line -match '^#{1,6}\s+(.*?)\s*#*\s*$') {
            $baseSlug = ConvertTo-HeadingSlug $Matches[1]
            if ($counts.ContainsKey($baseSlug)) {
                $n = $counts[$baseSlug] + 1
                $counts[$baseSlug] = $n
                $anchors.Add("$baseSlug-$n") | Out-Null
            }
            else {
                $counts[$baseSlug] = 0
                $anchors.Add($baseSlug) | Out-Null
            }
        }
    }

    $anchorCache[$fullPath] = $anchors
    return $anchors
}

$mdFiles = [System.Collections.Generic.List[string]]::new()
foreach ($entry in $Paths) {
    $full = Join-Path $repoRoot $entry
    if (-not (Test-Path $full)) {
        continue
    }
    $item = Get-Item $full
    if ($item.PSIsContainer) {
        Get-ChildItem -Path $full -Filter '*.md' -Recurse -File | ForEach-Object {
            $mdFiles.Add($_.FullName)
        }
    }
    else {
        $mdFiles.Add($item.FullName)
    }
}

$linkRegex = [System.Text.RegularExpressions.Regex]::new('(?<!!)\[[^\]]*\]\((?<target>[^)\s]+)(?:\s+"[^"]*")?\)')
$errors = [System.Collections.Generic.List[string]]::new()
$checkedLinks = 0

foreach ($file in $mdFiles) {
    $fileDir = Split-Path -Parent $file
    $relativeFile = $file.Substring($repoRoot.Length).TrimStart('\', '/')
    $lines = Get-Content -Path $file -Encoding UTF8
    $inFence = $false

    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        if ($line -match '^\s*(```|~~~)') {
            $inFence = -not $inFence
            continue
        }
        if ($inFence) {
            continue
        }

        $lineNoCode = [System.Text.RegularExpressions.Regex]::Replace($line, '`[^`]*`', '')
        $matchesFound = $linkRegex.Matches($lineNoCode)
        foreach ($m in $matchesFound) {
            $target = $m.Groups['target'].Value
            if ($target -match '^(https?://|mailto:|file://|conversation://)') {
                continue
            }

            $checkedLinks++
            $pathPart = $target
            $anchorPart = $null
            $hashIdx = $target.IndexOf('#')
            if ($hashIdx -ge 0) {
                $pathPart = $target.Substring(0, $hashIdx)
                $anchorPart = $target.Substring($hashIdx + 1).ToLowerInvariant()
            }

            $targetFile = $file
            if (-not [string]::IsNullOrEmpty($pathPart)) {
                $decoded = [System.Uri]::UnescapeDataString($pathPart)
                $targetFile = Join-Path $fileDir $decoded
                if (-not (Test-Path $targetFile)) {
                    $errors.Add("${relativeFile}:$($i + 1): broken link '$target' (file not found)")
                    continue
                }
            }

            if (-not [string]::IsNullOrEmpty($anchorPart) -and $targetFile.EndsWith('.md', [System.StringComparison]::OrdinalIgnoreCase)) {
                $anchors = Get-FileAnchors $targetFile
                if (-not $anchors.Contains($anchorPart)) {
                    $errors.Add("${relativeFile}:$($i + 1): broken anchor '$target' (heading '#$anchorPart' not found)")
                }
            }
        }
    }
}

Write-Host "Checked $checkedLinks links across $($mdFiles.Count) Markdown files."
if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Error $_ }
    exit 1
}
Write-Host 'All documentation links and anchors are valid.'
