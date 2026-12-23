param(
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$artifactsRoot = Join-Path $root 'artifacts'

$allowedTopLevel = @('windows', 'android', 'palette-review', 'progress-check-20261219')
$protectedPrefixes = @(
    (Join-Path $artifactsRoot 'progress-check-20261219\release')
)

$removableNames = @('bin', 'obj', 'preview', 'publish', 'friends-build', 'friends-check', 'friends-publish', 'verified-tests')

Write-Host "Lyrx artifact audit & cleanup"
Write-Host "Mode: $(if ($Apply) { 'APPLY (delete)' } else { 'DRY RUN (pass -Apply to delete)' })`n"

if (-not (Test-Path -LiteralPath $artifactsRoot)) {
    Write-Host "No artifacts directory found."
    exit 0
}

# 1. Check top-level directory compliance
$unexpected = Get-ChildItem -LiteralPath $artifactsRoot -Force | Where-Object { $allowedTopLevel -notcontains $_.Name }
if ($unexpected) {
    Write-Host "[WARN] Non-standard top-level items in artifacts/:" -ForegroundColor Yellow
    foreach ($item in $unexpected) {
        Write-Host "  - $($item.Name)  (move to artifacts/windows/<date-task>/ or artifacts/android/<date-task>/)"
    }
    Write-Host ""
}

# 2. Scan for removable intermediate build directories (shallowest match wins)
$candidates = New-Object System.Collections.Generic.List[string]
Get-ChildItem -LiteralPath $artifactsRoot -Directory -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object {
    $full = $_.FullName
    if ($full -match '\\palette-review(\\|$)') { return }
    foreach ($p in $protectedPrefixes) {
        if ($full.StartsWith($p, [StringComparison]::OrdinalIgnoreCase)) { return }
    }
    if ($removableNames -contains $_.Name) {
        # Skip if parent is already queued
        foreach ($existing in $candidates) {
            if ($full.StartsWith($existing + '\', [StringComparison]::OrdinalIgnoreCase)) { return }
        }
        $candidates.Add($full)
    }
}

$totalBytes = 0L
foreach ($dir in $candidates) {
    $bytes = (Get-ChildItem -LiteralPath $dir -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
    if ($null -eq $bytes) { $bytes = 0L }
    $totalBytes += $bytes
    $rel = $dir.Substring($root.Length + 1)
    if ($Apply) {
        Remove-Item -LiteralPath $dir -Recurse -Force
        Write-Host ("REMOVED ({0:N1} MB): {1}" -f ($bytes / 1MB), $rel)
    } else {
        Write-Host ("WOULD REMOVE ({0:N1} MB): {1}" -f ($bytes / 1MB), $rel)
    }
}

Write-Host ("`nCandidate total: {0} folders, {1:N2} MB" -f $candidates.Count, ($totalBytes / 1MB))

# 3. Print top-level workspace size summary
Write-Host "`nTop-level folder sizes:"
Get-ChildItem -LiteralPath $root -Directory -Force | ForEach-Object {
    $sz = (Get-ChildItem -LiteralPath $_.FullName -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
    if ($null -eq $sz) { $sz = 0L }
    [PSCustomObject]@{
        Folder = $_.Name
        SizeMB = [math]::Round($sz / 1MB, 1)
    }
} | Sort-Object SizeMB -Descending | Format-Table -AutoSize
