<#
.SYNOPSIS
    Cleans AvioX build and release packaging output folders without touching source assets.
.DESCRIPTION
    Removes bin/, obj/, publish/, dist/, packaging/Output/, and TestResults/ directories.
    Strictly preserves .git/ and src/AvioX.App/Assets/. Supports -WhatIf and -NoPause.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'

function Wait-IfInteractive {
    param([string]$Message = 'Press Enter to exit')
    if (-not $NoPause) {
        [void](Read-Host $Message)
    }
}

try {
    $repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    $assetsGuard = [System.IO.Path]::GetFullPath((Join-Path $repoRoot 'src\AvioX.App\Assets'))
    $gitGuard = [System.IO.Path]::GetFullPath((Join-Path $repoRoot '.git'))

    Write-Host "AvioX Clean Script" -ForegroundColor Cyan
    Write-Host "Repository root: $repoRoot"

    $targets = New-Object System.Collections.Generic.List[string]

    foreach ($rel in @('publish', 'dist', 'packaging\Output', 'TestResults')) {
        $full = [System.IO.Path]::GetFullPath((Join-Path $repoRoot $rel))
        if (Test-Path -LiteralPath $full) {
            $targets.Add($full)
        }
    }

    foreach ($scanRoot in @('src', 'tests')) {
        $scanPath = Join-Path $repoRoot $scanRoot
        if (Test-Path -LiteralPath $scanPath) {
            $dirs = Get-ChildItem -LiteralPath $scanPath -Directory -Recurse -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -ieq 'bin' -or $_.Name -ieq 'obj' }
            foreach ($dir in $dirs) {
                $targets.Add([System.IO.Path]::GetFullPath($dir.FullName))
            }
        }
    }

    $uniqueTargets = @($targets | Sort-Object -Unique)

    if ($uniqueTargets.Count -eq 0) {
        Write-Host "Nothing to clean. Workspace is already clean." -ForegroundColor Green
        exit 0
    }

    $deletedDirs = 0
    $deletedFiles = 0
    [long]$totalBytes = 0

    foreach ($target in $uniqueTargets) {
        if ($target.StartsWith($assetsGuard, [System.StringComparison]::OrdinalIgnoreCase) -or
            $assetsGuard.StartsWith($target, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Safety guard triggered: refusing to touch protected Assets path '$target'."
        }

        if ($target.StartsWith($gitGuard, [System.StringComparison]::OrdinalIgnoreCase) -or
            $gitGuard.StartsWith($target, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Safety guard triggered: refusing to touch protected .git path '$target'."
        }

        $files = @(Get-ChildItem -LiteralPath $target -File -Recurse -Force -ErrorAction SilentlyContinue)
        $dirBytes = ($files | Measure-Object -Property Length -Sum).Sum
        if ($null -eq $dirBytes) { $dirBytes = 0 }

        $relativeDisplay = $target.Substring($repoRoot.Length).TrimStart('\', '/')

        if ($PSCmdlet.ShouldProcess($relativeDisplay, "Remove directory ($($files.Count) files, $([Math]::Round($dirBytes / 1MB, 2)) MB)")) {
            Remove-Item -LiteralPath $target -Recurse -Force
            Write-Host "  [DELETED] $relativeDisplay ($($files.Count) files, $([Math]::Round($dirBytes / 1MB, 2)) MB)"
            $deletedDirs++
            $deletedFiles += $files.Count
            $totalBytes += [long]$dirBytes
        }
    }

    if ($WhatIfPreference) {
        Write-Host "WhatIf complete. Protected path verified untouched: src\AvioX.App\Assets" -ForegroundColor Yellow
    }
    else {
        $totalMb = [Math]::Round($totalBytes / 1MB, 2)
        Write-Host "Clean complete: removed $deletedDirs folder(s), $deletedFiles file(s), $totalMb MB reclaimed." -ForegroundColor Green
        Write-Host "Protected Assets directory preserved: src\AvioX.App\Assets"
    }

    exit 0
}
catch {
    Write-Host ""
    Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red
    Wait-IfInteractive -Message 'Clean failed. Press Enter to exit'
    exit 1
}
