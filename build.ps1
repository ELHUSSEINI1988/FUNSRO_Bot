# Usage:
# `build.ps1
# -Clean[False, optional]
# -DoNotStart[False, optional]
# -Configuration[Debug|Release, optional]
# -Edition[Full|Lite, optional]`
#
# Edition:
#   Full (default) - every feature.
#   Lite           - the Item Mall feature is compiled out (see Directory.Build.props).

param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",
    [ValidateSet("Full", "Lite")]
    [string]$Edition = "Full",
    [switch]$Clean,
    [switch]$DoNotStart
)

# Always build relative to this script, regardless of the caller's working directory.
Set-Location $PSScriptRoot

# The version lives in version.json (single source of truth); pass it to MSBuild instead of the
# hard coded values in the project files.
$versionFile = Join-Path $PSScriptRoot "version.json"
if (-not (Test-Path -LiteralPath $versionFile)) {
    Write-Error "version.json is missing."
    exit 1
}

$releaseInfo = Get-Content -LiteralPath $versionFile -Raw | ConvertFrom-Json
$version = $releaseInfo.version
$productVersion = if($releaseInfo.productVersion){$releaseInfo.productVersion}else{$version}
$buildVersion = if($releaseInfo.buildVersion){$releaseInfo.buildVersion}else{$version}
if ($version -notmatch '^\d+\.\d+\.\d+$') {
    Write-Error "version.json must contain a numeric version such as 2.11.0 (got '$version')."
    exit 1
}

$versionArguments = @(
    "/p:InformationalVersion=$productVersion",
    "/p:FileVersion=$buildVersion",
    "/p:AssemblyVersion=$version.0",
    "/p:IncludeSourceRevisionInInformationalVersion=false"
)

if (-not (Test-Path ".\SDUI")) {
    Write-Error "SDUI is missing. It is vendored in this repository; restore it with: git checkout -- SDUI"
    exit 1
}

# A fork build must never terminate another installation or any game client.

# Build\Data\Languages and Build\Data\Scripts are tracked source data (not build output), and
# Build\User holds the configuration of a developer installation. Keep them across a clean build.
$preservedPaths = @("User", "Data\Languages", "Data\Scripts")

if ($Clean) {
    Write-Output "Performing a clean build..."
    New-Item -ItemType Directory ".\temp" -ErrorAction SilentlyContinue > $null

    foreach ($relative in $preservedPaths) {
        $source = Join-Path ".\Build" $relative
        if (Test-Path -LiteralPath $source) {
            $target = Join-Path ".\temp" $relative
            New-Item -ItemType Directory -Path (Split-Path -LiteralPath $target -Parent) -Force > $null
            Copy-Item -LiteralPath $source -Destination $target -Recurse -Force
        }
    }

    Remove-Item -Recurse -Force ".\Build" -ErrorAction SilentlyContinue > $null
}

Write-Output "Building '$Edition' edition with '$Configuration' configuration..."

# Switching editions has to recompile every project: the compiler constant LITE is part of the
# compilation, but MSBuild's up-to-date check only looks at source timestamps. Without the marker a
# Lite build after a Full build would silently reuse the Full assemblies.
$editionMarker = Join-Path ".\Build" ".edition"
$rebuildSolution = $false

if (-not $Clean -and (Test-Path ".\Build")) {
    $previousEdition = if (Test-Path -LiteralPath $editionMarker) {
        (Get-Content -LiteralPath $editionMarker -Raw).Trim()
    }
    else {
        $null
    }

    if (-not $previousEdition) {
        Write-Output "No edition marker in Build\; rebuilding to be safe."
        $rebuildSolution = $true
    }
    elseif ($previousEdition -ne $Edition) {
        Write-Output "Build\ currently holds the '$previousEdition' edition; rebuilding."
        $rebuildSolution = $true
    }
}

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) {
    Write-Host "vswhere.exe was not found. Install Visual Studio 2022 (or Build Tools with C++)." -ForegroundColor Red
    Write-Host "Without Visual Studio use: tools\Build-All.ps1 (C# projects) and tools\Build-Loader.ps1 (Client.Library.dll)."
    exit 1
}

$vsPath = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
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

$buildArguments = @(
    "/restore",
    "/p:Configuration=$Configuration",
    "/p:Platform=x86",
    "/p:Edition=$Edition"
) + $toolsetArgs + $versionArguments

if ($rebuildSolution) {
    $buildArguments += "/t:Rebuild"
}

$buildArguments += "FunSro.sln"

Write-Output "Version: $version (from version.json)"

& $msBuildPath $buildArguments > build.log
Write-Output "NOTE: This is a truncated view of the build logs. For the full log, refer to .\build.log"
Get-Content -Path "build.log" -Tail 100

if ($LASTEXITCODE -ne 0) {
    Write-Host "Build failed, see build.log for details." -ForegroundColor Red
    exit $LASTEXITCODE
}

# Remember which edition Build\ contains so the next run can detect an edition switch.
Set-Content -LiteralPath $editionMarker -Value $Edition -Encoding ascii

# A fresh build output has no user directory yet (a developer installation keeps its own one). The
# layout audit and the smoke test expect it to exist, and the application creates it on first start.
New-Item -ItemType Directory -Path ".\Build\User" -Force > $null

# The import library and export file of the native loader are linker artifacts, not runtime
# files. Remove them so Build only contains what is shipped.
foreach ($artifactName in @("Client.Library.lib", "Client.Library.exp")) {
    $artifact = Join-Path $PSScriptRoot "Build\$artifactName"
    if (Test-Path -LiteralPath $artifact) {
        Remove-Item -LiteralPath $artifact -Force -ErrorAction SilentlyContinue
    }
}

if ($Clean) {
    foreach ($relative in $preservedPaths) {
        $source = Join-Path ".\temp" $relative
        if (Test-Path -LiteralPath $source) {
            $target = Join-Path ".\Build" $relative
            New-Item -ItemType Directory -Path (Split-Path -LiteralPath $target -Parent) -Force > $null
            Copy-Item -LiteralPath $source -Destination $target -Recurse -Force
        }
    }

    Remove-Item -Recurse -Force ".\temp" -ErrorAction SilentlyContinue > $null
}

if (!$DoNotStart) {
    Write-Output "Starting FunSro..."
    & ".\Build\FunSro.exe"
}
