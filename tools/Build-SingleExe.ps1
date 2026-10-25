# Build and package TNBot.
#
# Produces two distributions that share one code base:
#
#   dist\TNBot.exe        single file (~65 MB): a bootstrapper with a self-contained application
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
#   -SkipBuild            Reuse the current Build\ output instead of building the solution.
#   -FrameworkDependent   Payload without the .NET runtime (~4 MB) instead of self-contained.
#                         The target machine then needs the .NET 8 Desktop Runtime (x86).
#   -NoPayload            Skip the single file launcher and only refresh dist-portable.
#   -KeepWork             Keep the packaging intermediate files (publish\, app\, payload.zip).
#
# This script is pure ASCII: Windows PowerShell 5.1 reads BOM-less scripts as ANSI, so multi-byte
# Vietnamese text would be tokenized as smart quotes and break the parser.

param(
    [string]$Configuration = "Release",
    [switch]$SkipBuild,
    [switch]$FrameworkDependent,
    [switch]$NoPayload,
    [switch]$KeepWork
)

$ErrorActionPreference = "Stop"

$toolsDirectory = $PSScriptRoot
$root = Split-Path $toolsDirectory -Parent
Set-Location $root

$workDirectory = Join-Path $root "packaging"
$publishDirectory = Join-Path $workDirectory "publish"
$stagingDirectory = Join-Path $workDirectory "app"
$payloadPath = Join-Path $workDirectory "payload.zip"
$distDirectory = Join-Path $root "dist"
$portableDirectory = Join-Path $root "dist-portable"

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
    Write-Step "Skipping the solution build (using the existing Build\)"
}
else {
    Write-Step "Building the solution ($Configuration, x86)"

    New-Item -ItemType Directory -Path $workDirectory -Force | Out-Null
    $buildLog = Join-Path $workDirectory "build.log"

    & $msbuild /restore /p:Configuration=$Configuration /p:Platform=x86 $toolsetArgs TNBot.sln /nologo /v:m /m > $buildLog
    Assert-LastExit "solution build"

    # Linker artifacts of the native loader are not runtime files.
    foreach ($artifactName in @("Client.Library.lib", "Client.Library.exp")) {
        $artifact = Join-Path $root "Build\$artifactName"
        if (Test-Path -LiteralPath $artifact) {
            Remove-Item -LiteralPath $artifact -Force -ErrorAction SilentlyContinue
        }
    }
}

$buildDirectory = Join-Path $root "Build"

foreach ($required in @("TNBot.exe", "TNBot.Core.dll", "SDUI.dll", "Client.Library.dll", "Data\Plugins")) {
    if (-not (Test-Path (Join-Path $buildDirectory $required))) {
        throw "Build\ is missing '$required'. Build again (remove -SkipBuild)."
    }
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
    "/p:RuntimeIdentifier=win-x86",
    "/p:SelfContained=$selfContained",
    "/p:PublishSingleFile=false",
    "/p:PublishReadyToRun=false",
    "/p:DebugType=None",
    "/p:DebugSymbols=false",
    "/p:PublishDir=$publishDirectory"
) + $toolsetArgs

$publishLog = Join-Path $workDirectory "publish.log"

& $msbuild "Application\TNBot\TNBot.csproj" $publishArguments > $publishLog
Assert-LastExit "publishing TNBot"

# The updater is a separate executable; publish it with the same runtime so the payload stays
# runnable on a machine without a .NET installation.
$updaterProject = "Application\TNBot.Updater\TNBot.Updater.csproj"
if (Test-Path $updaterProject) {
    & $msbuild $updaterProject $publishArguments > (Join-Path $workDirectory "publish-updater.log")
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "TNBot.Updater could not be published; the copy from Build\ is used instead."
        Copy-Item (Join-Path $buildDirectory "TNBot.Updater.*") $publishDirectory -Force -ErrorAction SilentlyContinue
    }
}

if (-not (Test-Path (Join-Path $publishDirectory "TNBot.exe"))) {
    throw "Publishing did not produce TNBot.exe in $publishDirectory"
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

# Native loader: injected into the game client, it has to be a real file next to TNBot.exe.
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
    $payloadId = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $stagingDirectory "TNBot.exe")).Hash.ToLowerInvariant().Substring(0, 8)
    $payloadSize = 0
    Write-Host ("    payload skipped (NoPayload), id {0}" -f $payloadId)
}

# ---------------------------------------------------------------------------------------------
# 5. Build the bootstrapper(s)
# ---------------------------------------------------------------------------------------------
Write-Step "Building the bootstrapper"

$bootstrapperProject = Join-Path $toolsDirectory "bootstrapper\TNBot.Bootstrapper.csproj"
$bootstrapperOutput = Join-Path $workDirectory "bootstrapper"
$portableBootstrapper = Join-Path $workDirectory "bootstrapper-portable"

$bootstrapperBaseArguments = @(
    "/restore",
    "/nologo",
    "/v:m",
    "/p:Configuration=Release",
    "/p:Platform=x86",
    "/p:AppendTargetFrameworkToOutputPath=false"
)

if (-not $NoPayload) {
    if (Test-Path $distDirectory) {
        Remove-Item -LiteralPath $distDirectory -Recurse -Force
    }

    New-Item -ItemType Directory -Path $distDirectory -Force | Out-Null

    $singleFileArguments = $bootstrapperBaseArguments + @(
        "/p:OutputPath=$bootstrapperOutput",
        "/p:PayloadZip=$payloadPath",
        "/p:PayloadId=$payloadId",
        "/p:PayloadSize=$payloadSize"
    )

    & $msbuild $bootstrapperProject $singleFileArguments > (Join-Path $workDirectory "bootstrapper.log")
    Assert-LastExit "building the bootstrapper (single file)"

    Copy-Item (Join-Path $bootstrapperOutput "TNBot.exe") (Join-Path $distDirectory "TNBot.exe") -Force
}
else {
    Write-Host "    single file TNBot.exe skipped (-NoPayload)"
}

# ---------------------------------------------------------------------------------------------
# 6. Folder distribution (no self extraction)
# ---------------------------------------------------------------------------------------------
Write-Step "Creating dist-portable (runs directly from the folder)"

if (Test-Path $portableDirectory) {
    Remove-Item -LiteralPath $portableDirectory -Recurse -Force
}

$portableApp = Join-Path $portableDirectory "App\$payloadId"
New-Item -ItemType Directory -Path $portableApp -Force | Out-Null

& robocopy $stagingDirectory $portableApp /E /NFL /NDL /NJH /NJS /NP | Out-Null
Assert-Robocopy "copy app -> dist-portable"

Set-Content -LiteralPath (Join-Path $portableApp ".payload") -Value $payloadId -NoNewline -Encoding ascii

# Small launcher without payload; it only starts App\<id>\TNBot.exe.
$portableArguments = $bootstrapperBaseArguments + @("/p:OutputPath=$portableBootstrapper")

& $msbuild $bootstrapperProject $portableArguments > (Join-Path $workDirectory "bootstrapper-portable.log")
Assert-LastExit "building the bootstrapper (folder)"

Copy-Item (Join-Path $portableBootstrapper "TNBot.exe") (Join-Path $portableDirectory "TNBot.exe") -Force

New-Item -ItemType Directory -Path (Join-Path $portableDirectory "Instances") -Force | Out-Null

$launchScript = @'
@echo off
rem Start one bot instance. The first argument is the instance name, e.g.:
rem     Launch.cmd TN_SiKuLa__3
rem Every instance gets its own configuration in Instances\<name>.
setlocal
if "%~1"=="" (
    "%~dp0TNBot.exe"
) else (
    "%~dp0TNBot.exe" --instance %*
)
endlocal
'@

Set-Content -LiteralPath (Join-Path $portableDirectory "Launch.cmd") -Value $launchScript -Encoding ascii

$readme = @'
TNBot - folder distribution
===========================

Layout
  TNBot.exe      bootstrapper (starts App\<id>\TNBot.exe)
  App\<id>\      application, replaced on update
  Instances\     one folder per character (profiles, configuration, logs, autologin)
  Launch.cmd     starts an instance by name

Run
  Double click TNBot.exe           -> uses the shared User\ directory
  Launch.cmd TN_SiKuLa__3          -> isolated instance "TN_SiKuLa__3"
  TNBot.exe --instance TN3 --launch-client

Notes
  * Nothing is written into App\; an update only replaces that folder.
  * Back up an instance by copying Instances\<name>.
  * The same instance name cannot run twice (the configuration folder is locked).
'@

Set-Content -LiteralPath (Join-Path $portableDirectory "README.txt") -Value $readme -Encoding utf8

# ---------------------------------------------------------------------------------------------
# 7. Report
# ---------------------------------------------------------------------------------------------
Write-Step "Result"

$results = @()

if (-not $NoPayload) {
    $singleFile = Get-Item (Join-Path $distDirectory "TNBot.exe")
    $results += [pscustomobject]@{
        Artifact = "dist\TNBot.exe"
        Size = "{0:N1} MB" -f ($singleFile.Length / 1MB)
        Files = 1
    }
}

$portableSize = (Get-ChildItem $portableDirectory -Recurse -File | Measure-Object Length -Sum).Sum
$results += [pscustomobject]@{
    Artifact = "dist-portable\"
    Size = "{0:N1} MB" -f ($portableSize / 1MB)
    Files = (Get-ChildItem $portableDirectory -Recurse -File).Count
}

$results | Format-Table -AutoSize | Out-String | Write-Host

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
