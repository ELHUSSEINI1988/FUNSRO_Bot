# Usage:
# `build.ps1
# -Clean[False, optional]
# -DoNotStart[False, optional]
# -Configuration[Debug|Release, optional]
# -Edition[Full|Lite, optional]
# -OutputRoot[child of artifacts; isolated and requires -DoNotStart]
# -Validate[True|False, optional]`
#
# Edition:
#   Full (default) - every feature.
#   Lite           - the Item Mall feature is compiled out (see Directory.Build.props).

param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",
    [ValidateSet("Full", "Lite")]
    [string]$Edition = "Full",
    [string]$OutputRoot,
    [switch]$Clean,
    [switch]$DoNotStart,
    [switch]$Validate
)

# Always build relative to this script, regardless of the caller's working directory.
Set-Location $PSScriptRoot

$defaultBuildRoot = Join-Path $PSScriptRoot "Build"
$isIsolatedBuild = -not [string]::IsNullOrWhiteSpace($OutputRoot)
$buildRoot = $defaultBuildRoot
if ($isIsolatedBuild) {
    if (-not $DoNotStart) { throw "An isolated output root requires -DoNotStart." }
    if ($Clean) { throw "An isolated output root cannot be combined with -Clean." }
    $artifactsRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot "artifacts"))
    $artifactPrefix = $artifactsRoot + [System.IO.Path]::DirectorySeparatorChar
    $buildRoot = [System.IO.Path]::GetFullPath($OutputRoot)
    if (-not $buildRoot.StartsWith($artifactPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Isolated output must be a child directory under $artifactsRoot."
    }
    if (Test-Path -LiteralPath $buildRoot) {
        throw "Isolated output already exists and will not be overwritten: $buildRoot"
    }
    New-Item -ItemType Directory -Path $buildRoot -Force | Out-Null
}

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

# Build\Data\Languages and Build\Data\Scripts are tracked source data, not compiler output.
# The application exits with "Language list file is missing!" before the GUI exists when they
# are absent, so a build must never proceed without them and must never clean Build\ until the
# preserved copy has been verified.
$languageGroups = @(
    'FunSro', 'FunSro.Alchemy', 'FunSro.Chat', 'FunSro.CommandCenter', 'FunSro.Default',
    'FunSro.General', 'FunSro.Inventory', 'FunSro.Items', 'FunSro.Log', 'FunSro.Lure',
    'FunSro.Map', 'FunSro.Party', 'FunSro.Protection', 'FunSro.Quest', 'FunSro.ServerInfo',
    'FunSro.Skills', 'FunSro.Statistics', 'FunSro.Trade', 'FunSro.Training'
)
$requiredTownScripts = @('22106', '22617', '22618', '22874', '23088', '23603', '23687', '25000', '26265', '26959', '27244')
# These are tracked source data, not compiler output. A clean build must preserve them and a
# release must fail if any of them is missing; never substitute a placeholder for a navigation
# or branding asset.
$requiredNavigationAssets = @(
    'Data\navigation_linkage.json',
    'Data\Navigation\Silkroad-NavLink-v0.2.1\navigation_linkage.json',
    'Data\Branding\FunSRO_Bot.ico',
    'Data\Branding\logo.png',
    'Data\Branding\splash.png'
)

function Get-RequiredDataProblems {
    param([string]$Root)
    $problems = @()
    $languages = Join-Path $Root 'Data\Languages'
    $langs = Join-Path $languages 'langs.rsl'
    if (-not (Test-Path -LiteralPath $langs)) { $problems += "Missing $langs" }
    elseif ((Get-Item -LiteralPath $langs).Length -eq 0) { $problems += "Empty $langs" }
    foreach ($group in $languageGroups) {
        $fallback = Join-Path $languages "$group\en_US.rsl"
        if (-not (Test-Path -LiteralPath $fallback)) { $problems += "Missing $fallback" }
    }
    $towns = Join-Path $Root 'Data\Scripts\Towns'
    foreach ($id in $requiredTownScripts) {
        $script = Join-Path $towns "$id.rbs"
        if (-not (Test-Path -LiteralPath $script)) { $problems += "Missing $script" }
    }
    foreach ($asset in $requiredNavigationAssets) {
        $assetPath = Join-Path $Root $asset
        if (-not (Test-Path -LiteralPath $assetPath)) { $problems += "Missing $asset" }
        elseif ((Get-Item -LiteralPath $assetPath).Length -eq 0) { $problems += "Empty $asset" }
    }
    return $problems
}

function Assert-RequiredData {
    param([string]$Root, [string]$Stage)
    $problems = @(Get-RequiredDataProblems -Root $Root)
    if ($problems.Count -eq 0) { return }
    Write-Host "Required runtime data is incomplete ($Stage):" -ForegroundColor Red
    foreach ($problem in $problems) { Write-Host "  - $problem" -ForegroundColor Red }
    Write-Host "Restore the original tracked resources with:" -ForegroundColor Yellow
    Write-Host "  git restore -- Build/Data/Languages Build/Data/Scripts" -ForegroundColor Yellow
    exit 1
}

if ($isIsolatedBuild) {
    Assert-RequiredData -Root $defaultBuildRoot -Stage 'tracked data source before isolated build'
    foreach ($relative in @('Data\Languages', 'Data\Scripts', 'Data\Navigation', 'Data\Branding', 'Data\navigation_linkage.json')) {
        $source = Join-Path $defaultBuildRoot $relative
        $target = Join-Path $buildRoot $relative
        if (-not (Test-Path -LiteralPath $source)) { throw "Required tracked data path is missing: $source" }
        New-Item -ItemType Directory -Path (Split-Path -Path $target -Parent) -Force > $null
        Copy-Item -LiteralPath $source -Destination $target -Recurse -Force
    }
}
Assert-RequiredData -Root $buildRoot -Stage 'before build'

# A fork build must never terminate another installation or any game client.

# Build\Data\Languages and Build\Data\Scripts are tracked source data (not build output), and
# Build\User holds the configuration of a developer installation. Keep them across a clean build.
$preservedPaths = @(
    "User",
    "Data\Languages",
    "Data\Scripts",
    "Data\Navigation",
    "Data\Branding",
    "Data\navigation_linkage.json"
)

if ($Clean) {
    Write-Output "Performing a clean build..."
    New-Item -ItemType Directory ".\temp" -ErrorAction SilentlyContinue > $null

    foreach ($relative in $preservedPaths) {
        $source = Join-Path $buildRoot $relative
        if (Test-Path -LiteralPath $source) {
            $target = Join-Path ".\temp" $relative
            New-Item -ItemType Directory -Path (Split-Path -Path $target -Parent) -Force > $null
            Copy-Item -LiteralPath $source -Destination $target -Recurse -Force
        }
    }

    # Never delete the only copy of the language/script data. Verify the preserved copy first.
    Assert-RequiredData -Root '.\temp' -Stage 'preservation before clean'

    Remove-Item -Recurse -Force $buildRoot -ErrorAction SilentlyContinue > $null
}

Write-Output "Building '$Edition' edition with '$Configuration' configuration..."

# Switching editions has to recompile every project: the compiler constant LITE is part of the
# compilation, but MSBuild's up-to-date check only looks at source timestamps. Without the marker a
# Lite build after a Full build would silently reuse the Full assemblies.
$editionMarker = Join-Path $buildRoot ".edition"
$rebuildSolution = $false

if (-not $isIsolatedBuild -and -not $Clean -and (Test-Path -LiteralPath $buildRoot)) {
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
    "/p:Edition=$Edition",
    "/p:FunSroBuildRoot=$buildRoot",
    "/p:FunSroIsolatedBuild=$($isIsolatedBuild.ToString().ToLowerInvariant())"
) + $toolsetArgs + $versionArguments

if ($rebuildSolution) {
    $buildArguments += "/t:Rebuild"
}

$buildArguments += "FunSro.sln"

Write-Output "Version: $version (from version.json)"

$buildLog = if ($isIsolatedBuild) { Join-Path $buildRoot "build.log" } else { Join-Path $PSScriptRoot "build.log" }
& $msBuildPath $buildArguments > $buildLog
Write-Output "NOTE: This is a truncated view of the build logs. For the full log, refer to $buildLog"
Get-Content -Path $buildLog -Tail 100

if ($LASTEXITCODE -ne 0) {
    Write-Host "Build failed, see build.log for details." -ForegroundColor Red
    exit $LASTEXITCODE
}

# The import library and export file of the native loader are linker artifacts, not runtime
# files. Remove them so Build only contains what is shipped.
foreach ($artifactName in @("Client.Library.lib", "Client.Library.exp")) {
    $artifact = Join-Path $buildRoot $artifactName
    if (Test-Path -LiteralPath $artifact) {
        Remove-Item -LiteralPath $artifact -Force -ErrorAction SilentlyContinue
    }
}

# Restore the tracked data preserved before the clean. Validation and the optional auto-start
# below must never see a Build directory without its language and town-script data.
if ($Clean) {
    foreach ($relative in $preservedPaths) {
        $source = Join-Path ".\temp" $relative
        if (Test-Path -LiteralPath $source) {
            $target = Join-Path $buildRoot $relative
            New-Item -ItemType Directory -Path (Split-Path -Path $target -Parent) -Force > $null
            Copy-Item -LiteralPath $source -Destination $target -Recurse -Force
        }
    }

    Remove-Item -Recurse -Force ".\temp" -ErrorAction SilentlyContinue > $null
}

Assert-RequiredData -Root $buildRoot -Stage 'after build'

# MSBuild copies FunSro.Core.dll/.pdb next to every plugin and botbase because they reference it.
# They are generated duplicates, never the authoritative root Core assembly. Remove them before
# packaging so a stale copy cannot shadow the validated root binary at runtime.
foreach ($relative in @('Data\Plugins\FunSro.Core.dll', 'Data\Plugins\FunSro.Core.pdb')) {
    $duplicate = Join-Path $buildRoot $relative
    if (Test-Path -LiteralPath $duplicate) {
        Remove-Item -LiteralPath $duplicate -Force
        Write-Output "Removed generated duplicate: $relative"
    }
}

# Explicit assembly identity policy. version.json is the only source of truth; all FunSro
# assemblies must carry the aligned AssemblyVersion/FileVersion/InformationalVersion. Training
# historically shipped AssemblyVersion 1.0.0.0, so that single legacy value remains admissible,
# but FileVersion and InformationalVersion are never allowed to drift.
if ($Configuration -eq 'Release') {
    $expectedAssemblyVersion = "$version.0"
    $identityTargets = @(
        'FunSro.Core.dll',
        'FunSro.dll',
        'Data\Bots\FunSro.Training.dll',
        'Data\Plugins\FunSro.Protection.dll'
    )
    foreach ($relative in $identityTargets) {
        $assemblyPath = Join-Path $buildRoot $relative
        if (-not (Test-Path -LiteralPath $assemblyPath)) {
            Write-Host "Assembly identity check failed: missing $relative" -ForegroundColor Red
            exit 1
        }
        $assemblyVersion = [System.Reflection.AssemblyName]::GetAssemblyName($assemblyPath).Version.ToString()
        $fileVersion = (Get-Item -LiteralPath $assemblyPath).VersionInfo.FileVersion
        $infoVersion = (Get-Item -LiteralPath $assemblyPath).VersionInfo.ProductVersion
        $assemblyOk = $assemblyVersion -eq $expectedAssemblyVersion
        if ($relative -eq 'Data\Bots\FunSro.Training.dll' -and $assemblyVersion -eq '1.0.0.0') { $assemblyOk = $true }
        if (-not $assemblyOk -or $fileVersion -ne $buildVersion -or $infoVersion -ne $productVersion) {
            Write-Host "Assembly identity mismatch for ${relative}: AssemblyVersion=$assemblyVersion (expected $expectedAssemblyVersion), FileVersion=$fileVersion (expected $buildVersion), InformationalVersion=$infoVersion (expected $productVersion)" -ForegroundColor Red
            exit 1
        }
        Write-Output "Identity OK: $relative AssemblyVersion=$assemblyVersion FileVersion=$fileVersion InformationalVersion=$infoVersion"
    }
}

# Run ReleaseValidation if requested
if ($Validate) {
    Write-Output "Running ReleaseValidation..."
    $validationScript = Join-Path $PSScriptRoot "tools\ReleaseValidation.ps1"
    if (Test-Path -LiteralPath $validationScript) {
        & $validationScript -ReleasePath $buildRoot -BuildPath $buildRoot -StrictMode -SourceRoot $PSScriptRoot -BuildLogPath $buildLog
        if ($LASTEXITCODE -ne 0) {
            Write-Host "ReleaseValidation failed." -ForegroundColor Red
            exit $LASTEXITCODE
        }
        Write-Output "ReleaseValidation passed."
    } else {
        Write-Warning "ReleaseValidation.ps1 not found, skipping validation."
    }
}

# Remember which edition Build\ contains so the next run can detect an edition switch.
Set-Content -LiteralPath $editionMarker -Value $Edition -Encoding ascii

# A fresh build output has no user directory yet (a developer installation keeps its own one). The
# layout audit and the smoke test expect it to exist, and the application creates it on first start.
if (-not $isIsolatedBuild) {
    New-Item -ItemType Directory -Path (Join-Path $buildRoot "User") -Force > $null
}

if (!$DoNotStart) {
    Write-Output "Starting FunSro..."
    & (Join-Path $buildRoot "FunSro.exe")
}
