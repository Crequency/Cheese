<#
.SYNOPSIS
    Build Cheese from this source checkout and install it as a local .NET tool.
.DESCRIPTION
    First-install path for a machine that does not have the `cheese` command yet.
    Requires the .NET SDK selected by global.json (8.0.414+, latestPatch) and NuGet
    access for the first restore. Does not run git commands and does not change the
    checkout. Only writes to -ToolPath and to a temporary pack directory.
.EXAMPLE
    pwsh -NoProfile -File scripts/install-cheese.ps1 -Version 0.1.0 -ToolPath "$HOME/.cheese-tool"
#>
[CmdletBinding()]
param(
    [string]$Version = '0.1.0',

    [Alias('InstallDir')]
    [string]$ToolPath = (Join-Path ([Environment]::GetFolderPath('UserProfile')) '.cheese-tool'),

    [string]$OutputDir,

    [switch]$KeepOutput
)

$ErrorActionPreference = 'Stop'

if ($Version -notmatch '^\d+\.\d+\.\d+(?:\.\d+)?$') {
    Write-Host "[cheese-install] -Version must be a numeric version such as 0.1.0 or 0.1.0.0 (got '$Version')." -ForegroundColor Red
    exit 2
}

$versionPattern = '(?<![0-9A-Za-z.+-])' + [regex]::Escape($Version) + '(?![0-9A-Za-z.-])'

$repoRoot = Split-Path -Parent $PSScriptRoot
# Run every dotnet command from the repository root so that global.json selects the pinned SDK.
Set-Location -LiteralPath $repoRoot
$project = [System.IO.Path]::Combine($repoRoot, 'Cheese', 'Cheese.csproj')
if (-not (Test-Path -LiteralPath $project -PathType Leaf)) {
    Write-Host "[cheese-install] Cheese.csproj not found under $repoRoot" -ForegroundColor Red
    exit 2
}

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) {
    Write-Host '[cheese-install] .NET SDK 8.0.414+ is required.' -ForegroundColor Red
    Write-Host '  Install it from https://dotnet.microsoft.com/download/dotnet/8.0 (dotnet-install.ps1 -Channel 8.0), then re-run this script.'
    exit 3
}

$sdkVersion = (& dotnet --version 2>&1 | Out-String).Trim()
if ($LASTEXITCODE -ne 0) {
    Write-Host "[cheese-install] 'dotnet --version' failed: $sdkVersion" -ForegroundColor Red
    exit 3
}
Write-Host "[cheese-install] SDK selected by global.json: $sdkVersion"

$isWindowsHost = ($env:OS -eq 'Windows_NT')
$exeName = if ($isWindowsHost) { 'cheese.exe' } else { 'cheese' }
$toolExe = [System.IO.Path]::Combine($ToolPath, $exeName)

# The tool directory may be cached by CI: if it already reports the requested version, stop here.
if (Test-Path -LiteralPath $toolExe -PathType Leaf) {
    $installed = (& $toolExe --version 2>&1 | Out-String).Trim()
    # Exact version token (allows a +revision suffix, rejects 0.1.0 matching 0.1.01/10.1.0).
    if ($installed -match $versionPattern) {
        Write-Host "[cheese-install] $toolExe already reports $Version; nothing to do."
        Write-Host "[cheese-install] add to PATH: $ToolPath"
        exit 0
    }
}

$createdOutput = $false
if (-not $OutputDir) {
    $OutputDir = Join-Path ([System.IO.Path]::GetTempPath()) ('cheese-pack-' + [guid]::NewGuid().ToString('N'))
    $createdOutput = $true
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

try {
    Write-Host "[cheese-install] building Cheese $Version from $repoRoot"
    # GeneratePackageOnBuild=true means `dotnet pack` alone does not rerun the build;
    # build explicitly so AssemblyVersion / InformationalVersion follow -p:CheeseVersion.
    & dotnet build $project -c Release "-p:CheeseVersion=$Version" -m:4
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[cheese-install] dotnet build failed with exit code $LASTEXITCODE" -ForegroundColor Red
        exit 4
    }

    Write-Host "[cheese-install] packing Cheese $Version"
    & dotnet pack $project -c Release "-p:CheeseVersion=$Version" -o $OutputDir --no-build
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[cheese-install] dotnet pack failed with exit code $LASTEXITCODE" -ForegroundColor Red
        exit 4
    }

    if (Test-Path -LiteralPath $toolExe -PathType Leaf) {
        & dotnet tool update cheese --tool-path $ToolPath --version $Version --add-source $OutputDir
    }
    else {
        & dotnet tool install cheese --tool-path $ToolPath --version $Version --add-source $OutputDir
    }
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[cheese-install] dotnet tool install/update failed with exit code $LASTEXITCODE" -ForegroundColor Red
        exit 4
    }

    if (-not (Test-Path -LiteralPath $toolExe -PathType Leaf)) {
        Write-Host "[cheese-install] installation finished but $toolExe was not found" -ForegroundColor Red
        exit 4
    }

    $reported = (& $toolExe --version 2>&1 | Out-String).Trim()
    Write-Host $reported
    if ($reported -notmatch $versionPattern) {
        Write-Host "[cheese-install] installed tool reports '$reported' instead of $Version" -ForegroundColor Red
        exit 4
    }

    Write-Host "[cheese-install] installed: $toolExe"
    Write-Host "[cheese-install] add to PATH: $ToolPath"
    exit 0
}
finally {
    if ($createdOutput -and (-not $KeepOutput)) {
        Remove-Item -Recurse -Force -LiteralPath $OutputDir -ErrorAction SilentlyContinue
    }
}
