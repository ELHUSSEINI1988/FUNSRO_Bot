# Build and package FunSro.
#
# Produces two distributions that share one code base:
#
#   dist\FunSro.exe        single file (~65 MB): a bootstrapper with a self-contained application
#                         payload. First start extracts App\<payload-id>\ and creates
#                         Instances\<name>\ for the per-instance configuration.
#   dist-portable\        folder distribution: small bootstrapper + App\<payload-id>\ already
#                         extracted. Use it when antivirus blocks self extraction.
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1
#   powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1 -SkipBuild
#   powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1 -FrameworkDependent
#   powershell -ExecutionPolicy Bypass -File tools\Build-SingleExe.ps1 -NoPayload
#
# Parameters:
#   -Configuration        Build configuration (default Release).
#   -Edition              Full (default) or Lite. Lite compiles the Item Mall out.
#   -SkipBuild            Reuse the current Build\ output instead of building the solution.
#                         Build it with the same -Edition first.
#   -FrameworkDependent   Payload without the .NET runtime (~4 MB) instead of self-contained.
#                         The target machine then needs the .NET 8 Desktop Runtime (x86).
#   -NoPayload            Skip the single file launcher and only refresh the portable folder.
#   -KeepWork             Keep the packaging intermediate files (publish\, app\, payload.zip).
#
# Output:
#   dist\FunSro-<edition>.exe          single file distribution for the edition
#   dist-portable-<edition>\          folder distribution for the edition
#
# This script is pure ASCII: Windows PowerShell 5.1 reads BOM-less scripts as ANSI, so multi-byte
# Vietnamese text would be tokenized as smart quotes and break the parser.

param(
    [string]$Configuration = "Release",
    [ValidateSet("Full", "Lite")]
    [string]$Edition = "Full",
    [switch]$SkipBuild,
    [switch]$FrameworkDependent,
    [switch]$NoPayload,
    [switch]$KeepWork
)

$ErrorActionPreference = "Stop"

$toolsDirectory = $PSScriptRoot
$root = Split-Path $toolsDirectory -Parent
Set-Location $root

$editionName = $Edition.ToLowerInvariant()

# The version is the single source of truth for the executable, the file names and the update
# manifest. The release workflow refuses a tag that does not match it.
$versionFile = Join-Path $root "version.json"
if (-not (Test-Path -LiteralPath $versionFile)) {
    throw "version.json is missing."
}

$version = (Get-Content -LiteralPath $versionFile -Raw | ConvertFrom-Json).version
if ($version -notmatch '^\d+\.\d+\.\d+$') {
    throw "version.json must contain a numeric version such as 2.11.0 (got '$version')."
}

$versionArguments = @(
    "/p:InformationalVersion=$version",
    "/p:FileVersion=$version",
    "/p:AssemblyVersion=$version.0",
    "/p:IncludeSourceRevisionInInformationalVersion=false"
)

$workDirectory = Join-Path $root "packaging"
$publishDirectory = Join-Path $workDirectory "publish"
$stagingDirectory = Join-Path $workDirectory "app"
$payloadPath = Join-Path $workDirectory "payload.zip"
$distDirectory = Join-Path $root "dist"
$singleFilePath = Join-Path $distDirectory "FunSro-$editionName-$version.exe"
$appZipPath = Join-Path $distDirectory "FunSro-$editionName-$version-app.zip"
$manifestPath = Join-Path $distDirectory "latest-$editionName.json"
$portableDirectory = Join-Path $root "dist-portable-$editionName"

function Write-Step([string]$message) {
    Write-Host ""
    Write-Host "==> $message" -ForegroundColor Cyan
}

function Assert-LastExit([string]$what) {
    if ($LASTEXITCODE -ne 0) {
        throw "$what failed (exit code $LASTEXITCODE)."
    }
}

function Assert-Robocopy([string]$what) {
    if ($LASTEXITCODE -ge 8) {
        throw "$what failed (robocopy exit code $LASTEXITCODE)."
    }
}

# ---------------------------------------------------------------------------------------------
# MSBuild discovery (same rules as build.ps1: vswhere + toolset fallback to v145)
# ---------------------------------------------------------------------------------------------
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) {
    throw "vswhere.exe not found. Install Visual Studio 2022/2026 (or Build Tools) with the C++ workload."
}

$vsPath = & $vswhere -latest -products * -property installationPath
if (-not $vsPath) {
    throw "No Visual Studio installation found. Install Build Tools with the C++ workload."
}

$msbuild = Join-Path $vsPath "MSBuild\Current\Bin\MSBuild.exe"
if (-not (Test-Path $msbuild)) {
    throw "MSBuild not found at $msbuild"
}

$toolsetArgs = @()
$msvcRoot = Join-Path $vsPath "VC\Tools\MSVC"
if (Test-Path $msvcRoot) {
    $toolsets = Get-ChildItem $msvcRoot -Directory | Select-Object -ExpandProperty Name
    $hasV143 = @($toolsets | Where-Object { $_ -match '^14\.[34]\d' }).Count -gt 0
    if (-not $hasV143 -and @($toolsets | Where-Object { $_ -match '^14\.5\d' }).Count -gt 0) {
        $toolsetArgs += "/p:PlatformToolset=v145"
    }
}

Write-Host "MSBuild: $msbuild"

# ---------------------------------------------------------------------------------------------
# 1. Build the solution
# ---------------------------------------------------------------------------------------------
if ($SkipBuild) {
    Write-Step "Skipping the solution build (using the existing Build\, expected to be $Edition)"
}
else {
    Write-Step "Building the solution ($Edition, $Configuration, x86)"

    New-Item -ItemType Directory -Path $workDirectory -Force | Out-Null
    $buildLog = Join-Path $workDirectory "build.log"

    # Switching editions must recompile everything: MSBuild's up-to-date check does not look at the
    # LITE compiler constant, so a Lite build after a Full build would reuse the Full assemblies.
    $editionMarker = Join-Path $root "Build\.edition"
    $buildArguments = @(
        "/restore",
        "/p:Configuration=$Configuration",
        "/p:Platform=x86",
        "/p:Edition=$Edition"
    ) + $toolsetArgs + $versionArguments

    if (Test-Path (Join-Path $root "Build")) {
        $previousEdition = if (Test-Path -LiteralPath $editionMarker) {
            (Get-Content -LiteralPath $editionMarker -Raw).Trim()
        }
        else {
            $null
        }

        if (-not $previousEdition -or $previousEdition -ne $Edition) {
            Write-Host "    Build\ does not contain the '$Edition' edition; forcing a rebuild."
            $buildArguments += "/t:Rebuild"
        }
    }

    $buildArguments += "FunSro.sln"

    & $msbuild $buildArguments /nologo /v:m /m > $buildLog
    Assert-LastExit "solution build"

    Set-Content -LiteralPath $editionMarker -Value $Edition -Encoding ascii

    # Linker artifacts of the native loader are not runtime files.
    foreach ($artifactName in @("Client.Library.lib", "Client.Library.exp")) {
        $artifact = Join-Path $root "Build\$artifactName"
        if (Test-Path -LiteralPath $artifact) {
            Remove-Item -LiteralPath $artifact -Force -ErrorAction SilentlyContinue
        }
    }
}

$buildDirectory = Join-Path $root "Build"

foreach ($required in @("FunSro.exe", "FunSro.Core.dll", "SDUI.dll", "Client.Library.dll", "Data\Plugins")) {
    if (-not (Test-Path (Join-Path $buildDirectory $required))) {
        throw "Build\ is missing '$required'. Build again (remove -SkipBuild)."
    }
}

# The plugin and botbase DLLs are copied from Build\, so it has to be the requested edition.
# The Item Mall type name only exists in the Full build (the Lite build compiles it out).
$coreBinary = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes((Join-Path $buildDirectory "FunSro.Core.dll")))
$coreHasMall = $coreBinary.Contains("VipRepairMall")

if ($Edition -eq "Lite" -and $coreHasMall) {
    throw "Build\ contains the Full edition. Build it with: build.ps1 -Edition Lite -DoNotStart -Configuration $Configuration"
}

if ($Edition -eq "Full" -and -not $coreHasMall) {
    throw "Build\ contains the Lite edition. Build it with: build.ps1 -Edition Full -DoNotStart -Configuration $Configuration"
}

# ---------------------------------------------------------------------------------------------
# 2. Publish the application (self-contained by default)
# ---------------------------------------------------------------------------------------------
if ($FrameworkDependent) {
    Write-Step "Publishing the application (framework-dependent)"
}
else {
    Write-Step "Publishing the application (self-contained, win-x86)"
}

foreach ($directory in @($publishDirectory, $stagingDirectory)) {
    if (Test-Path $directory) {
        Remove-Item -LiteralPath $directory -Recurse -Force
    }
}

New-Item -ItemType Directory -Path $publishDirectory -Force | Out-Null

$selfContained = if ($FrameworkDependent) { "false" } else { "true" }
$publishArguments = @(
    "/t:Publish",
    "/restore",
    "/nologo",
    "/v:m",
    "/p:Configuration=$Configuration",
    "/p:Platform=x86",
    "/p:Edition=$Edition",
    "/p:RuntimeIdentifier=win-x86",
    "/p:SelfContained=$selfContained",
    "/p:PublishSingleFile=false",
    "/p:PublishReadyToRun=false",
    "/p:DebugType=None",
    "/p:DebugSymbols=false",
    "/p:PublishDir=$publishDirectory"
) + $toolsetArgs + $versionArguments

$publishLog = Join-Path $workDirectory "publish.log"

& $msbuild "Application\FunSro\FunSro.csproj" $publishArguments > $publishLog
Assert-LastExit "publishing FunSro"

# The updater is a separate executable; publish it with the same runtime so the payload stays
# runnable on a machine without a .NET installation.
$updaterProject = "Application\FunSro.Updater\FunSro.Updater.csproj"
if (Test-Path $updaterProject) {
    & $msbuild $updaterProject $publishArguments > (Join-Path $workDirectory "publish-updater.log")
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "FunSro.Updater could not be published; the copy from Build\ is used instead."
        Copy-Item (Join-Path $buildDirectory "FunSro.Updater.*") $publishDirectory -Force -ErrorAction SilentlyContinue
    }
}

if (-not (Test-Path (Join-Path $publishDirectory "FunSro.exe"))) {
    throw "Publishing did not produce FunSro.exe in $publishDirectory"
}

# Publishing with a RuntimeIdentifier makes MSBuild write the build output to Build\win-x86 as well.
# That copy is a packaging intermediate, not part of Build\, so remove it.
$runtimeSpecificOutput = Join-Path $buildDirectory "win-x86"
if (Test-Path $runtimeSpecificOutput) {
    Remove-Item -LiteralPath $runtimeSpecificOutput -Recurse -Force -ErrorAction SilentlyContinue
}

# ---------------------------------------------------------------------------------------------
# 3. Assemble the application folder
# ---------------------------------------------------------------------------------------------
Write-Step "Assembling the application folder"

New-Item -ItemType Directory -Path $stagingDirectory -Force | Out-Null

& robocopy $publishDirectory $stagingDirectory /E /XF *.pdb /NFL /NDL /NJH /NJS /NP | Out-Null
Assert-Robocopy "copy publish -> app"

# Data\ (plugins, botbases, languages, town scripts) is produced by the individual projects.
if (Test-Path (Join-Path $buildDirectory "Data")) {
    & robocopy (Join-Path $buildDirectory "Data") (Join-Path $stagingDirectory "Data") /E /XF *.pdb /NFL /NDL /NJH /NJS /NP | Out-Null
    Assert-Robocopy "copy Data"
}

# Native loader: injected into the game client, it has to be a real file next to FunSro.exe.
Copy-Item (Join-Path $buildDirectory "Client.Library.dll") $stagingDirectory -Force

# Empty directories the application expects to exist.
foreach ($directory in @("Data\Logs", "Data\Logs\Exceptions")) {
    New-Item -ItemType Directory -Path (Join-Path $stagingDirectory $directory) -Force | Out-Null
}

$stagingFiles = (Get-ChildItem $stagingDirectory -Recurse -File).Count
$stagingSize = [math]::Round(((Get-ChildItem $stagingDirectory -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 1)

Write-Host ("    {0} MB, {1} files" -f $stagingSize, $stagingFiles)

# ---------------------------------------------------------------------------------------------
# 4. Create the payload (only needed by the single file distribution)
# ---------------------------------------------------------------------------------------------
$payloadId = $null
$payloadSize = $null

if (-not $NoPayload) {
    Write-Step "Compressing the payload"

    Add-Type -AssemblyName System.IO.Compression.FileSystem

    if (Test-Path $payloadPath) {
        Remove-Item -LiteralPath $payloadPath -Force
    }

    [IO.Compression.ZipFile]::CreateFromDirectory($stagingDirectory, $payloadPath, [IO.Compression.CompressionLevel]::Optimal, $false)

    $payloadHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $payloadPath).Hash.ToLowerInvariant()
    $payloadId = $payloadHash.Substring(0, 8)
    $payloadSize = (Get-Item -LiteralPath $payloadPath).Length

    Write-Host ("    payload.zip: {0:N1} MB (id {1})" -f ($payloadSize / 1MB), $payloadId)
}
else {
    # Identifier of the extracted folder for the folder distribution.
    $payloadId = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $stagingDirectory "FunSro.exe")).Hash.ToLowerInvariant().Substring(0, 8)
    $payloadSize = 0
    Write-Host ("    payload skipped (NoPayload), id {0}" -f $payloadId)
}

# The app archive is the update asset for the folder distribution. It is byte identical to the
# payload, so reuse it instead of compressing the folder a second time.
New-Item -ItemType Directory -Path $distDirectory -Force | Out-Null

if (Test-Path -LiteralPath $payloadPath) {
    Copy-Item -LiteralPath $payloadPath -Destination $appZipPath -Force
}
else {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($stagingDirectory, $appZipPath, [IO.Compression.CompressionLevel]::Optimal, $false)
}

Write-Host ("    release asset: {0:N1} MB" -f ((Get-Item -LiteralPath $appZipPath).Length / 1MB))

# ---------------------------------------------------------------------------------------------
# 5. Build the bootstrapper(s)
# ---------------------------------------------------------------------------------------------
Write-Step "Building the bootstrapper"

$bootstrapperProject = Join-Path $toolsDirectory "bootstrapper\FunSro.Bootstrapper.csproj"
$bootstrapperOutput = Join-Path $workDirectory "bootstrapper"
$portableBootstrapper = Join-Path $workDirectory "bootstrapper-portable"

$bootstrapperBaseArguments = @(
    "/restore",
    "/nologo",
    "/v:m",
    "/p:Configuration=Release",
    "/p:Platform=x86",
    "/p:Edition=$Edition",
    "/p:AppendTargetFrameworkToOutputPath=false"
) + $versionArguments

if (-not $NoPayload) {
    if (-not (Test-Path $distDirectory)) {
        New-Item -ItemType Directory -Path $distDirectory -Force | Out-Null
    }

    $singleFileArguments = $bootstrapperBaseArguments + @(
        "/p:OutputPath=$bootstrapperOutput",
        "/p:PayloadZip=$payloadPath",
        "/p:PayloadId=$payloadId",
        "/p:PayloadSize=$payloadSize"
    )

    & $msbuild $bootstrapperProject $singleFileArguments > (Join-Path $workDirectory "bootstrapper.log")
    Assert-LastExit "building the bootstrapper (single file)"

    Copy-Item (Join-Path $bootstrapperOutput "FunSro.exe") $singleFilePath -Force
}
else {
    Write-Host "    single file FunSro.exe skipped (-NoPayload)"
}

# ---------------------------------------------------------------------------------------------
# 6. Folder distribution (no self extraction)
# ---------------------------------------------------------------------------------------------
Write-Step "Creating $portableDirectory (runs directly from the folder)"

if (Test-Path $portableDirectory) {
    Remove-Item -LiteralPath $portableDirectory -Recurse -Force
}

$portableApp = Join-Path $portableDirectory "App\$payloadId"
New-Item -ItemType Directory -Path $portableApp -Force | Out-Null

& robocopy $stagingDirectory $portableApp /E /NFL /NDL /NJH /NJS /NP | Out-Null
Assert-Robocopy "copy app -> dist-portable"

Set-Content -LiteralPath (Join-Path $portableApp ".payload") -Value $payloadId -NoNewline -Encoding ascii

# Small launcher without payload; it only starts App\<id>\FunSro.exe.
$portableArguments = $bootstrapperBaseArguments + @("/p:OutputPath=$portableBootstrapper")

& $msbuild $bootstrapperProject $portableArguments > (Join-Path $workDirectory "bootstrapper-portable.log")
Assert-LastExit "building the bootstrapper (folder)"

Copy-Item (Join-Path $portableBootstrapper "FunSro.exe") (Join-Path $portableDirectory "FunSro.exe") -Force

New-Item -ItemType Directory -Path (Join-Path $portableDirectory "Instances") -Force | Out-Null

$launchScript = @'
@echo off
rem Start one bot instance. The first argument is the instance name, e.g.:
rem     Launch.cmd TN_SiKuLa__3
rem Every instance gets its own configuration in Instances\<name>.
setlocal
if "%~1"=="" (
    "%~dp0FunSro.exe"
) else (
    "%~dp0FunSro.exe" --instance %*
)
endlocal
'@

Set-Content -LiteralPath (Join-Path $portableDirectory "Launch.cmd") -Value $launchScript -Encoding ascii

$readme = @'
FunSro - folder distribution
===========================

Layout
  FunSro.exe      bootstrapper (starts App\<id>\FunSro.exe)
  App\<id>\      application, replaced on update
  Instances\     one folder per character (profiles, configuration, logs, autologin)
  Launch.cmd     starts an instance by name

Run
  Double click FunSro.exe           -> uses the shared User\ directory
  Launch.cmd TN_SiKuLa__3          -> isolated instance "TN_SiKuLa__3"
  FunSro.exe --instance TN3 --launch-client

Notes
  * Nothing is written into App\; an update only replaces that folder.
  * Back up an instance by copying Instances\<name>.
  * The same instance name cannot run twice (the configuration folder is locked).
'@

Set-Content -LiteralPath (Join-Path $portableDirectory "README.txt") -Value $readme -Encoding utf8

# ---------------------------------------------------------------------------------------------
# 7. Update manifest (consumed by the in-app updater, see docs/UPDATE_FLOW.md)
# ---------------------------------------------------------------------------------------------
Write-Step "Writing latest-$editionName.json"

$appHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $appZipPath).Hash.ToLowerInvariant()
$appSize = (Get-Item -LiteralPath $appZipPath).Length

$singleAsset = $null
$sumLines = @()

if (-not $NoPayload) {
    $exeHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $singleFilePath).Hash.ToLowerInvariant()
    $exeSize = (Get-Item -LiteralPath $singleFilePath).Length

    $singleAsset = [ordered]@{
        url = Split-Path $singleFilePath -Leaf
        sha256 = $exeHash
        size = $exeSize
    }

    $sumLines += ($exeHash + ' *' + (Split-Path $singleFilePath -Leaf))
}

$sumLines += ($appHash + ' *' + (Split-Path $appZipPath -Leaf))

$manifest = [ordered]@{
    schema = 1
    version = $version
    edition = $editionName
    publishedAt = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    notes = @()
    single = $singleAsset
    portable = [ordered]@{
        url = Split-Path $appZipPath -Leaf
        sha256 = $appHash
        size = $appSize
    }
}

$manifestJson = $manifest | ConvertTo-Json -Depth 6
[IO.File]::WriteAllText($manifestPath, $manifestJson, (New-Object System.Text.UTF8Encoding($false)))
[IO.File]::WriteAllLines((Join-Path $distDirectory "SHA256SUMS-$editionName.txt"), $sumLines)

Write-Host ("    {0}: version {1}, single={2}, portable={3:N1} MB" -f (Split-Path $manifestPath -Leaf), $version, ($null -ne $singleAsset), ($appSize / 1MB))

# ---------------------------------------------------------------------------------------------
# 8. Report
# ---------------------------------------------------------------------------------------------
Write-Step "Result ($Edition edition)"

$results = @()

if (-not $NoPayload) {
    $singleFile = Get-Item $singleFilePath
    $results += [pscustomobject]@{
        Artifact = "dist\" + (Split-Path $singleFilePath -Leaf)
        Size = "{0:N1} MB" -f ($singleFile.Length / 1MB)
        Files = 1
    }
}

$portableSize = (Get-ChildItem $portableDirectory -Recurse -File | Measure-Object Length -Sum).Sum
$results += [pscustomobject]@{
    Artifact = "dist-portable-" + $editionName + "\"
    Size = "{0:N1} MB" -f ($portableSize / 1MB)
    Files = (Get-ChildItem $portableDirectory -Recurse -File).Count
}

$results | Format-Table -AutoSize | Out-String | Write-Host

Write-Host "Edition    : $Edition"
Write-Host "Payload id : $payloadId"
if (-not $FrameworkDependent) {
    Write-Host "Runtime    : self-contained (.NET 8 x86 included, no installation needed on the target)"
}
else {
    Write-Host "Runtime    : framework-dependent (.NET 8 Desktop Runtime x86 required on the target)"
}

if (-not $KeepWork) {
    foreach ($directory in @($publishDirectory, $stagingDirectory, $payloadPath, $bootstrapperOutput, $portableBootstrapper)) {
        if (Test-Path $directory) {
            Remove-Item -LiteralPath $directory -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Write-Host ""
Write-Host "Done." -ForegroundColor Green
