# Usage:
# `build.ps1
# -Clean[False, optional]
# -DoNotStart[False, optional]
# -Configuration[Debug, optional]`

param(
    [string]$Configuration = "Debug",
    [switch]$Clean,
    [switch]$DoNotStart
)

# Always build relative to this script, regardless of the caller's working directory.
Set-Location $PSScriptRoot

if (-not (Test-Path ".\SDUI")) {
    if (Test-Path ".\.git") {
        Write-Output "SDUI submodule is missing. Initializing and updating submodules..."
        git submodule update --init --recursive
    }
    else {
        Write-Error "SDUI is missing and this is not a git checkout."
        exit 1
    }
}

taskkill /F /IM TNBot.exe 2>$null
taskkill /F /IM sro_client.exe 2>$null

if ($Clean) {
    Write-Output "Performing a clean build..."
    New-Item  -ItemType Directory ".\temp" -ErrorAction SilentlyContinue > $null
    Move-Item ".\Build\User" ".\temp" -ErrorAction SilentlyContinue > $null
    Remove-Item -Recurse -Force ".\Build" -ErrorAction SilentlyContinue > $null
}

Write-Output "Building with '$Configuration' configuration..."
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) {
    Write-Host "vswhere.exe was not found. Install Visual Studio 2022 (or Build Tools with C++)." -ForegroundColor Red
    Write-Host "Without Visual Studio use: tools\Build-All.ps1 (23 C# projects) and tools\Build-Loader.ps1 (Client.Library.dll)."
    exit 1
}

$vsPath = & $vswhere -latest -products * -property installationPath
if (-not $vsPath) {
    Write-Host "No Visual Studio instance found. Install Build Tools with the C++ workload." -ForegroundColor Red
    exit 1
}

$msBuildPath = Join-Path $vsPath "MSBuild\Current\Bin\MSBuild.exe"

# The solution targets v143. Visual Studio 2026 installs v145 and may not provide v143.
$toolsetArgs = @()
$msvcRoot = Join-Path $vsPath "VC\Tools\MSVC"
if (Test-Path $msvcRoot) {
    $toolsets = Get-ChildItem $msvcRoot -Directory | Select-Object -ExpandProperty Name
    $hasV143 = @($toolsets | Where-Object { $_ -match '^14\.[34]\d' }).Count -gt 0
    if (-not $hasV143 -and @($toolsets | Where-Object { $_ -match '^14\.5\d' }).Count -gt 0) {
        $toolsetArgs += '/p:PlatformToolset=v145'
    }
}

& $msBuildPath /restore /p:Configuration=$Configuration /p:Platform=x86 @toolsetArgs TNBot.sln > build.log
Write-Output "NOTE: This is a truncated view of the build logs. For the full log, refer to .\build.log"
Get-Content -Path "build.log" -Tail 100

if ($LASTEXITCODE -ne 0) {
    Write-Host "Build failed, see build.log for details." -ForegroundColor Red
    exit $LASTEXITCODE
}

# The import library and export file of the native loader are linker artifacts, not runtime
# files. Remove them so Build only contains what is shipped.
foreach ($artifactName in @("Client.Library.lib", "Client.Library.exp")) {
    $artifact = Join-Path $PSScriptRoot "Build\$artifactName"
    if (Test-Path -LiteralPath $artifact) {
        Remove-Item -LiteralPath $artifact -Force -ErrorAction SilentlyContinue
    }
}

if ($Clean) {
    Move-Item ".\temp\User" ".\Build\User" -ErrorAction SilentlyContinue > $null
    Remove-Item -Recurse -Force ".\temp" -ErrorAction SilentlyContinue > $null
}

if (!$DoNotStart) {
    Write-Output "Starting TNBot..."
    & ".\Build\TNBot.exe"
}