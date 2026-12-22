<#
.SYNOPSIS
    Builds, tests, publishes (win-x64 ReadyToRun), and packs the AvioX Velopack release.
.DESCRIPTION
    Runs quality gates, publishes AvioX.App for win-x64 self-contained with ReadyToRun
    (-p:PublishReadyToRun=true -p:PublishSingleFile=false -p:PublishTrimmed=false),
    strips .pdb files, stages dual icons (app.ico, app-file.ico), THIRD-PARTY-NOTICES.txt,
    LICENSE, and libmpv-2.dll, packs via Velopack CLI (vpk), and writes SHA256SUMS.txt.
#>
[CmdletBinding()]
param(
    [string]$Version,
    [string]$LibMpvPath,
    [switch]$SkipTests,
    [switch]$SkipPack,
    [switch]$AllowMissingLibMpv,
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'

function Wait-IfInteractive {
    param([string]$Message = 'Press Enter to exit')
    if (-not $NoPause) {
        [void](Read-Host $Message)
    }
}

function Invoke-ExternalCommand {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$StepName
    )

    Write-Host "==> $StepName" -ForegroundColor Cyan
    Write-Host "    $FilePath $($Arguments -join ' ')" -ForegroundColor DarkGray

    & $FilePath @Arguments
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        throw "$StepName failed with exit code $exitCode."
    }
}

function Copy-FileSafe {
    param(
        [Parameter(Mandatory = $true)][string]$SourcePath,
        [Parameter(Mandatory = $true)][string]$DestinationPath
    )

    $srcFull = [System.IO.Path]::GetFullPath($SourcePath)
    $dstFull = [System.IO.Path]::GetFullPath($DestinationPath)
    if ($srcFull.Equals($dstFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        return
    }

    Copy-Item -LiteralPath $srcFull -Destination $dstFull -Force
}

function Resolve-VersionFromProps {
    param([string]$PropsPath)

    if (-not (Test-Path -LiteralPath $PropsPath)) {
        throw "Directory.Build.props not found at '$PropsPath'."
    }

    [xml]$xml = Get-Content -LiteralPath $PropsPath -Raw
    $versionNode = $xml.SelectSingleNode('//PropertyGroup/Version')
    if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
        throw "Could not find <Version> in '$PropsPath'."
    }

    return $versionNode.InnerText.Trim()
}

try {
    $repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    $solutionPath = Join-Path $repoRoot 'AvioX.sln'
    $propsPath = Join-Path $repoRoot 'Directory.Build.props'
    $appProjectPath = Join-Path $repoRoot 'src\AvioX.App\AvioX.App.csproj'
    $assetsDir = Join-Path $repoRoot 'src\AvioX.App\Assets'
    $publishDir = Join-Path $repoRoot 'publish\win-x64'
    $distDir = Join-Path $repoRoot 'dist'
    $noticesPath = Join-Path $repoRoot 'THIRD-PARTY-NOTICES.txt'
    $licensePath = Join-Path $repoRoot 'LICENSE'

    if ([string]::IsNullOrWhiteSpace($Version)) {
        $Version = Resolve-VersionFromProps -PropsPath $propsPath
    }

    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "  AvioX Windows x64 Velopack Publisher (R2R) — v$Version" -ForegroundColor Cyan
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "Repository root : $repoRoot"
    Write-Host "Publish folder  : $publishDir"
    Write-Host "Output folder   : $distDir"
    Write-Host ""

    # 1. Quality gates
    if (-not $SkipTests) {
        Invoke-ExternalCommand -FilePath 'dotnet' -Arguments @('format', $solutionPath, '--verify-no-changes') -StepName 'Verify code formatting'
        Invoke-ExternalCommand -FilePath 'dotnet' -Arguments @('build', $solutionPath, '-c', 'Release') -StepName 'Build Release solution'
        Invoke-ExternalCommand -FilePath 'dotnet' -Arguments @('test', '--solution', $solutionPath, '-c', 'Release') -StepName 'Run xUnit v3 test suite'
    }
    else {
        Write-Host "==> Skipping format/build/test quality gates (-SkipTests)" -ForegroundColor Yellow
    }

    # 2. Clean publish directory and publish win-x64 self-contained with ReadyToRun
    if (Test-Path -LiteralPath $publishDir) {
        Remove-Item -LiteralPath $publishDir -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $publishDir | Out-Null
    New-Item -ItemType Directory -Force -Path $distDir | Out-Null

    $publishArgs = @(
        'publish', $appProjectPath,
        '-c', 'Release',
        '-r', 'win-x64',
        '--self-contained', 'true',
        "-p:Version=$Version",
        '-p:PublishReadyToRun=true',
        '-p:PublishSingleFile=false',
        '-p:PublishTrimmed=false',
        '-o', $publishDir
    )
    Invoke-ExternalCommand -FilePath 'dotnet' -Arguments $publishArgs -StepName 'Publish AvioX.App (win-x64, R2R)'

    # 3. Strip .pdb symbol files from distributable folder and verify AvioX.exe output
    $pdbFiles = @(Get-ChildItem -LiteralPath $publishDir -Filter '*.pdb' -File -Recurse -ErrorAction SilentlyContinue)
    foreach ($pdb in $pdbFiles) {
        Remove-Item -LiteralPath $pdb.FullName -Force
    }
    Write-Host "==> Stripped $($pdbFiles.Count) .pdb file(s) from publish\win-x64" -ForegroundColor Cyan

    $mainExePath = Join-Path $publishDir 'AvioX.exe'
    $legacyExePath = Join-Path $publishDir 'AvioX.App.exe'
    if (-not (Test-Path -LiteralPath $mainExePath)) {
        throw "Expected published executable missing: '$mainExePath'."
    }
    if (Test-Path -LiteralPath $legacyExePath) {
        throw "Unexpected legacy executable present in publish output: '$legacyExePath'."
    }

    # 4. Stage dual icons (app.ico, app-file.ico), THIRD-PARTY-NOTICES.txt, and LICENSE
    foreach ($iconName in @('app.ico', 'app-file.ico')) {
        $srcIcon = Join-Path $assetsDir $iconName
        if (-not (Test-Path -LiteralPath $srcIcon)) {
            throw "Required icon asset missing: '$srcIcon'."
        }
        Copy-FileSafe -SourcePath $srcIcon -DestinationPath (Join-Path $publishDir $iconName)
    }

    if (-not (Test-Path -LiteralPath $noticesPath)) {
        throw "Required third-party notices file missing: '$noticesPath'."
    }
    Copy-FileSafe -SourcePath $noticesPath -DestinationPath (Join-Path $publishDir 'THIRD-PARTY-NOTICES.txt')

    if (Test-Path -LiteralPath $licensePath) {
        Copy-FileSafe -SourcePath $licensePath -DestinationPath (Join-Path $publishDir 'LICENSE')
    }
    else {
        Write-Host "WARNING: Root LICENSE file not found at '$licensePath'." -ForegroundColor Yellow
    }

    # 5. Locate & stage libmpv-2.dll (plus any companion runtime DLLs)
    $resolvedLibMpv = $null
    $probeList = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($LibMpvPath)) {
        $probeList.Add($LibMpvPath)
    }
    $probeList.Add((Join-Path $repoRoot 'native\win-x64\libmpv-2.dll'))
    $probeList.Add((Join-Path $repoRoot 'src\AvioX.App\bin\Release\net11.0\libmpv-2.dll'))
    $probeList.Add((Join-Path $publishDir 'libmpv-2.dll'))

    foreach ($candidate in $probeList) {
        if (-not [string]::IsNullOrWhiteSpace($candidate) -and (Test-Path -LiteralPath $candidate)) {
            $resolvedLibMpv = [System.IO.Path]::GetFullPath($candidate)
            break
        }
    }

    if ($null -eq $resolvedLibMpv) {
        if (-not $AllowMissingLibMpv) {
            throw "libmpv-2.dll was not found. Stage it at 'native\win-x64\libmpv-2.dll' or pass -LibMpvPath <path> (or use -AllowMissingLibMpv for dry-run publishing)."
        }
        Write-Host "WARNING: libmpv-2.dll not found; continuing because -AllowMissingLibMpv was specified." -ForegroundColor Yellow
    }
    else {
        $mpvSourceDir = Split-Path -Path $resolvedLibMpv -Parent
        Copy-FileSafe -SourcePath $resolvedLibMpv -DestinationPath (Join-Path $publishDir 'libmpv-2.dll')
        Write-Host "==> Staged libmpv-2.dll from: $resolvedLibMpv" -ForegroundColor Cyan

        if (-not $mpvSourceDir.Equals([System.IO.Path]::GetFullPath($publishDir), [System.StringComparison]::OrdinalIgnoreCase) -and
            -not $mpvSourceDir.Equals([System.IO.Path]::GetFullPath((Join-Path $repoRoot 'src\AvioX.App\bin\Release\net11.0')), [System.StringComparison]::OrdinalIgnoreCase)) {
            $companionDlls = @(Get-ChildItem -LiteralPath $mpvSourceDir -Filter '*.dll' -File -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -ine 'libmpv-2.dll' })
            foreach ($dll in $companionDlls) {
                Copy-FileSafe -SourcePath $dll.FullName -DestinationPath (Join-Path $publishDir $dll.Name)
                Write-Host "    Staged companion DLL: $($dll.Name)"
            }
        }
    }

    # 6. Pack with Velopack CLI (vpk) unless -SkipPack
    if ($SkipPack) {
        Write-Host "==> Skipping Velopack packing (-SkipPack)" -ForegroundColor Yellow
    }
    else {
        $vpkCmd = Get-Command vpk -ErrorAction SilentlyContinue
        if ($null -eq $vpkCmd) {
            Write-Host ""
            Write-Host "NOTICE: Velopack CLI (vpk) was not found on PATH." -ForegroundColor Yellow
            Write-Host "        Install it with: dotnet tool install -g vpk --version 1.2.161" -ForegroundColor Yellow
            Write-Host "        Then run:" -ForegroundColor Yellow
            Write-Host "        vpk pack --packId AvioX --packTitle AvioX --packVersion $Version --packDir `"$publishDir`" --mainExe AvioX.exe --icon `"$(Join-Path $assetsDir 'app.ico')`" --outputDir `"$distDir`"" -ForegroundColor Yellow
            throw "Velopack CLI (vpk) is required to pack release artifacts."
        }

        $appIconPath = Join-Path $assetsDir 'app.ico'
        $vpkArgs = @(
            'pack',
            '--packId', 'AvioX',
            '--packTitle', 'AvioX',
            '--packVersion', $Version,
            '--packDir', $publishDir,
            '--mainExe', 'AvioX.exe',
            '--icon', $appIconPath,
            '--outputDir', $distDir
        )
        Invoke-ExternalCommand -FilePath $vpkCmd.Source -Arguments $vpkArgs -StepName 'Pack Velopack release (vpk)'

        # 7. Prune previous-version .nupkg files downloaded for delta generation (keep RELEASES and releases.win.json untouched)
        $expectedPattern = "AvioX-$Version-*.nupkg"
        $staleNupkgs = @(Get-ChildItem -LiteralPath $distDir -Filter '*.nupkg' -File | Where-Object { $_.Name -notlike $expectedPattern })
        foreach ($stale in $staleNupkgs) {
            Remove-Item -LiteralPath $stale.FullName -Force
            Write-Host "==> Pruned stale delta input package: $($stale.Name)" -ForegroundColor Yellow
        }

        $remainingStale = @(Get-ChildItem -LiteralPath $distDir -Filter '*.nupkg' -File | Where-Object { $_.Name -notlike $expectedPattern })
        if ($remainingStale.Count -gt 0) {
            throw "Stale .nupkg file(s) remain in '$distDir': $($remainingStale.Name -join ', ')"
        }

        # 8. Generate SHA256SUMS.txt covering only release artifacts (never itself)
        $checksumFile = Join-Path $distDir 'SHA256SUMS.txt'
        if (Test-Path -LiteralPath $checksumFile) {
            Remove-Item -LiteralPath $checksumFile -Force
        }

        $artifacts = @(Get-ChildItem -LiteralPath $distDir -File |
            Where-Object { $_.Name -ine 'SHA256SUMS.txt' } |
            Sort-Object Name)

        $lines = foreach ($artifact in $artifacts) {
            $hash = (Get-FileHash -LiteralPath $artifact.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            "$hash  $($artifact.Name)"
        }
        [System.IO.File]::WriteAllLines($checksumFile, $lines, (New-Object System.Text.UTF8Encoding($false)))
        Write-Host "==> Generated SHA256SUMS.txt for $($artifacts.Count) artifact(s)" -ForegroundColor Green
    }

    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Green
    Write-Host "  AvioX v$Version release packaging complete!" -ForegroundColor Green
    Write-Host "============================================================" -ForegroundColor Green
    Write-Host "  Publish folder : $publishDir"
    Write-Host "  Output folder  : $distDir"
    exit 0
}
catch {
    Write-Host ""
    Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red
    Wait-IfInteractive -Message 'Release packaging failed. Press Enter to exit'
    exit 1
}
