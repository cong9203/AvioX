<#
.SYNOPSIS
    Builds, tests, publishes (win-x64), zips, and packages the AvioX Windows release.
.DESCRIPTION
    Runs quality gates, publishes AvioX.App for win-x64 into publish/win-x64/,
    strips .pdb files, stages dual icons, notices, LICENSE, and libmpv-2.dll,
    produces a non-colliding Portable ZIP in dist/, and compiles packaging/AvioX.iss
    with Inno Setup 7 (falling back to Inno Setup 6 if needed).
#>
[CmdletBinding()]
param(
    [string]$Version,
    [bool]$SelfContained = $true,
    [string]$LibMpvPath,
    [switch]$SkipTests,
    [switch]$SkipInstaller,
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

function Get-NonCollidingPath {
    param(
        [Parameter(Mandatory = $true)][string]$Directory,
        [Parameter(Mandatory = $true)][string]$BaseName,
        [Parameter(Mandatory = $true)][string]$Extension
    )

    $candidate = Join-Path $Directory "$BaseName$Extension"
    if (-not (Test-Path -LiteralPath $candidate)) {
        return $candidate
    }

    $suffix = 2
    while ($true) {
        $candidate = Join-Path $Directory "$BaseName-$suffix$Extension"
        if (-not (Test-Path -LiteralPath $candidate)) {
            return $candidate
        }

        $suffix++
    }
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

function Find-InnoSetupCompiler {
    $candidates = New-Object System.Collections.Generic.List[string]

    $cmd = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($cmd -and -not [string]::IsNullOrWhiteSpace($cmd.Source)) {
        $candidates.Add($cmd.Source)
    }

    # Prefer Inno Setup 7 standard install paths first
    foreach ($path in @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 7\ISCC.exe"
    )) {
        if (-not [string]::IsNullOrWhiteSpace($path)) {
            $candidates.Add($path)
        }
    }

    # Probe Inno Setup 7 Uninstall & App Paths registry keys
    foreach ($regPath in @(
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 7_is1',
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 7_is1',
        'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 7_is1',
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\ISCC.exe',
        'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\ISCC.exe'
    )) {
        if (Test-Path -LiteralPath $regPath) {
            $props = Get-ItemProperty -LiteralPath $regPath -ErrorAction SilentlyContinue
            if ($props.InstallLocation) {
                $candidates.Add((Join-Path $props.InstallLocation 'ISCC.exe'))
            }
            if ($props.'(default)') {
                $candidates.Add([string]$props.'(default)')
            }
        }
    }

    # Fallback: Inno Setup 6 paths & registry keys
    foreach ($path in @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    )) {
        if (-not [string]::IsNullOrWhiteSpace($path)) {
            $candidates.Add($path)
        }
    }

    foreach ($regPath in @(
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
        'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1'
    )) {
        if (Test-Path -LiteralPath $regPath) {
            $props = Get-ItemProperty -LiteralPath $regPath -ErrorAction SilentlyContinue
            if ($props.InstallLocation) {
                $candidates.Add((Join-Path $props.InstallLocation 'ISCC.exe'))
            }
        }
    }

    foreach ($candidate in @($candidates | Select-Object -Unique)) {
        if (-not [string]::IsNullOrWhiteSpace($candidate) -and (Test-Path -LiteralPath $candidate)) {
            return [System.IO.Path]::GetFullPath($candidate)
        }
    }

    return $null
}

try {
    $repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    $solutionPath = Join-Path $repoRoot 'AvioX.sln'
    $propsPath = Join-Path $repoRoot 'Directory.Build.props'
    $appProjectPath = Join-Path $repoRoot 'src\AvioX.App\AvioX.App.csproj'
    $assetsDir = Join-Path $repoRoot 'src\AvioX.App\Assets'
    $publishDir = Join-Path $repoRoot 'publish\win-x64'
    $distDir = Join-Path $repoRoot 'dist'
    $issPath = Join-Path $repoRoot 'packaging\AvioX.iss'
    $noticesPath = Join-Path $repoRoot 'THIRD-PARTY-NOTICES.txt'
    $licensePath = Join-Path $repoRoot 'LICENSE'

    if ([string]::IsNullOrWhiteSpace($Version)) {
        $Version = Resolve-VersionFromProps -PropsPath $propsPath
    }

    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "  AvioX Windows x64 Release Publisher — v$Version" -ForegroundColor Cyan
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "Repository root : $repoRoot"
    Write-Host "Self-contained  : $SelfContained"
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

    # 2. Clean publish directory and publish win-x64
    if (Test-Path -LiteralPath $publishDir) {
        Remove-Item -LiteralPath $publishDir -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $publishDir | Out-Null
    New-Item -ItemType Directory -Force -Path $distDir | Out-Null

    $selfContainedArg = if ($SelfContained) { 'true' } else { 'false' }
    $publishArgs = @(
        'publish', $appProjectPath,
        '-c', 'Release',
        '-r', 'win-x64',
        '--self-contained', $selfContainedArg,
        "-p:Version=$Version",
        '-p:PublishSingleFile=false',
        '-o', $publishDir
    )
    Invoke-ExternalCommand -FilePath 'dotnet' -Arguments $publishArgs -StepName 'Publish AvioX.App (win-x64)'

    # 3. Strip .pdb symbol files from distributable folder
    $pdbFiles = @(Get-ChildItem -LiteralPath $publishDir -Filter '*.pdb' -File -Recurse -ErrorAction SilentlyContinue)
    foreach ($pdb in $pdbFiles) {
        Remove-Item -LiteralPath $pdb.FullName -Force
    }
    Write-Host "==> Stripped $($pdbFiles.Count) .pdb file(s) from publish\win-x64" -ForegroundColor Cyan

    # 4. Stage icons, THIRD-PARTY-NOTICES.txt, and LICENSE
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

    # 5. Locate & stage libmpv-2.dll (plus any companion runtime DLLs in the same directory)
    $resolvedLibMpv = $null
    $probeList = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($LibMpvPath)) {
        $probeList.Add($LibMpvPath)
    }
    $probeList.Add((Join-Path $repoRoot 'native\win-x64\libmpv-2.dll'))
    $probeList.Add((Join-Path $repoRoot 'src\AvioX.App\bin\Release\net10.0\libmpv-2.dll'))
    $probeList.Add((Join-Path $publishDir 'libmpv-2.dll'))

    foreach ($candidate in $probeList) {
        if (-not [string]::IsNullOrWhiteSpace($candidate) -and (Test-Path -LiteralPath $candidate)) {
            $resolvedLibMpv = [System.IO.Path]::GetFullPath($candidate)
            break
        }
    }

    if ($null -eq $resolvedLibMpv) {
        if (-not $AllowMissingLibMpv) {
            throw "libmpv-2.dll was not found. Stage it at 'native\win-x64\libmpv-2.dll' or pass -LibMpvPath <path> (or use -AllowMissingLibMpv for dry-run packaging)."
        }
        Write-Host "WARNING: libmpv-2.dll not found; continuing because -AllowMissingLibMpv was specified." -ForegroundColor Yellow
    }
    else {
        $mpvSourceDir = Split-Path -Path $resolvedLibMpv -Parent
        Copy-FileSafe -SourcePath $resolvedLibMpv -DestinationPath (Join-Path $publishDir 'libmpv-2.dll')
        Write-Host "==> Staged libmpv-2.dll from: $resolvedLibMpv" -ForegroundColor Cyan

        # If staging from native\win-x64 or a custom folder, also copy any companion DLLs present alongside libmpv-2.dll
        if (-not $mpvSourceDir.Equals([System.IO.Path]::GetFullPath($publishDir), [System.StringComparison]::OrdinalIgnoreCase) -and
            -not $mpvSourceDir.Equals([System.IO.Path]::GetFullPath((Join-Path $repoRoot 'src\AvioX.App\bin\Release\net10.0')), [System.StringComparison]::OrdinalIgnoreCase)) {
            $companionDlls = @(Get-ChildItem -LiteralPath $mpvSourceDir -Filter '*.dll' -File -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -ine 'libmpv-2.dll' })
            foreach ($dll in $companionDlls) {
                Copy-FileSafe -SourcePath $dll.FullName -DestinationPath (Join-Path $publishDir $dll.Name)
                Write-Host "    Staged companion DLL: $($dll.Name)"
            }
        }
    }

    # 6. Create non-colliding Portable ZIP via System.IO.Compression.ZipFile
    $zipBaseName = "AvioX-$Version-win-x64-portable"
    $zipPath = Get-NonCollidingPath -Directory $distDir -BaseName $zipBaseName -Extension '.zip'
    Write-Host "==> Creating Portable ZIP: $zipPath" -ForegroundColor Cyan
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $publishDir,
        $zipPath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false
    )
    $zipSizeMb = [Math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 2)
    Write-Host "    Created $(Split-Path -Leaf $zipPath) ($zipSizeMb MB)" -ForegroundColor Green

    # 7. Compile Inno Setup 7 installer (unless -SkipInstaller)
    $installerPath = $null
    if ($SkipInstaller) {
        Write-Host "==> Skipping Inno Setup installer (-SkipInstaller)" -ForegroundColor Yellow
    }
    else {
        $isccExe = Find-InnoSetupCompiler
        if ($null -eq $isccExe) {
            Write-Host ""
            Write-Host "NOTICE: Inno Setup 7 (ISCC.exe) was not found on this machine." -ForegroundColor Yellow
            Write-Host "        Install Inno Setup 7 from https://jrsoftware.org/isinfo.php, then run:" -ForegroundColor Yellow
            Write-Host "        ISCC.exe `"/DMyAppVersion=$Version`" `"/DPublishDir=$publishDir`" `"/O$distDir`" `"$issPath`"" -ForegroundColor Yellow
        }
        else {
            if (-not (Test-Path -LiteralPath $issPath)) {
                throw "Inno Setup script not found: '$issPath'."
            }

            $setupBaseName = "AvioX-$Version-win-x64-setup"
            $installerPath = Get-NonCollidingPath -Directory $distDir -BaseName $setupBaseName -Extension '.exe'
            $resolvedBaseName = [System.IO.Path]::GetFileNameWithoutExtension($installerPath)

            $isccArgs = @(
                "/DMyAppVersion=$Version",
                "/DPublishDir=$publishDir",
                "/O$distDir",
                "/F$resolvedBaseName",
                $issPath
            )
            Invoke-ExternalCommand -FilePath $isccExe -Arguments $isccArgs -StepName 'Compile Inno Setup 7 installer'

            $installerSizeMb = [Math]::Round((Get-Item -LiteralPath $installerPath).Length / 1MB, 2)
            Write-Host "    Created $(Split-Path -Leaf $installerPath) ($installerSizeMb MB)" -ForegroundColor Green
        }
    }

    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Green
    Write-Host "  AvioX v$Version release packaging complete!" -ForegroundColor Green
    Write-Host "============================================================" -ForegroundColor Green
    Write-Host "  Publish folder : $publishDir"
    Write-Host "  Portable ZIP   : $zipPath"
    if ($installerPath) {
        Write-Host "  Installer EXE  : $installerPath"
    }
    exit 0
}
catch {
    Write-Host ""
    Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red
    Wait-IfInteractive -Message 'Release packaging failed. Press Enter to exit'
    exit 1
}
