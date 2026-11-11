<#
.SYNOPSIS
    Builds the native loader (Client.Library.dll) with MSBuild / MSVC.

.DESCRIPTION
    The only C++ project of the solution is Library\FunSro.Loader.Library\FunSro.Loader.Library.vcxproj.
    It must be built for Win32 (x86) with the v143 toolset (or v145, which Visual Studio 2026
    installs instead); `dotnet build` cannot build .vcxproj.

    The output goes to FunSro\Build\Client.Library.dll (the path ClientManager expects).

    MSBuild is located in this order:
      1. -MSBuildPath parameter
      2. $env:MSBUILD_EXE
      3. vswhere (Visual Studio 2022+)
      4. E:\DeepSeek\msvc (portable toolchain created by tools\msvc\vsdownload.py)
      5. msbuild.exe from PATH

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\Build-Loader.ps1
#>
[CmdletBinding()]
param(
    [string]$MSBuildPath,
    [string]$ProjectPath,
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [string]$PlatformToolset
)

$ErrorActionPreference = 'Stop'

$projectRoot = Split-Path -Parent $PSScriptRoot
$vcxproj = if ($ProjectPath) { $ProjectPath } else {
    Join-Path $projectRoot 'Library\FunSro.Loader.Library\FunSro.Loader.Library.vcxproj'
}
$output = Join-Path $projectRoot 'Build\Client.Library.dll'

function Find-MSBuild
{
    if ($MSBuildPath -and (Test-Path -LiteralPath $MSBuildPath))
    {
        return (Resolve-Path -LiteralPath $MSBuildPath).Path
    }

    if ($env:MSBUILD_EXE -and (Test-Path -LiteralPath $env:MSBUILD_EXE))
    {
        return $env:MSBUILD_EXE
    }

    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere)
    {
        $found = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' |
            Select-Object -First 1

        if ($found -and (Test-Path -LiteralPath $found))
        {
            return $found
        }
    }

    $portable = 'E:\DeepSeek\msvc\MSBuild\Current\Bin\MSBuild.exe'
    if (Test-Path -LiteralPath $portable)
    {
        return $portable
    }

    $command = Get-Command msbuild.exe -ErrorAction SilentlyContinue
    if ($command)
    {
        return $command.Source
    }

    return $null
}

if (-not (Test-Path -LiteralPath $vcxproj))
{
    throw "C++ project not found: $vcxproj"
}

$msbuild = Find-MSBuild

if (-not $msbuild)
{
    Write-Host 'MSBuild / MSVC was not found on this machine.' -ForegroundColor Red
    Write-Host ''
    Write-Host 'Install Visual Studio 2022 Build Tools with:'
    Write-Host '  - "Desktop development with C++"'
    Write-Host '  - MSVC v143 x86/x64 build tools'
    Write-Host '  - Windows 10/11 SDK'
    Write-Host ''
    Write-Host 'On this machine a portable toolchain can also be downloaded without admin rights:'
    Write-Host '  python tools\msvc\vsdownload.py --major 17 --accept-license --architecture x86 `'
    Write-Host '    --with-workload no --with-msvc yes --with-sdk yes --with-msbuild yes --with-devcmd yes `'
    Write-Host '    --with-atl no --with-dia no --with-asan no --dest E:\DeepSeek\msvc'
    Write-Host ''
    Write-Host 'Then re-run this script (it also checks E:\DeepSeek\msvc\MSBuild\Current\Bin\MSBuild.exe).'
    exit 2
}

# The project targets v143. Visual Studio 2026 ships v145 (MSVC 14.5x) and may not
# include v143, so pick v145 when that is the only installed toolset.
if (-not $PlatformToolset)
{
    $vsRoot = Split-Path (Split-Path (Split-Path (Split-Path $msbuild -Parent) -Parent) -Parent) -Parent
    $msvcRoot = Join-Path $vsRoot 'VC\Tools\MSVC'

    if (Test-Path -LiteralPath $msvcRoot)
    {
        $toolsets = @(Get-ChildItem -LiteralPath $msvcRoot -Directory | Select-Object -ExpandProperty Name)
        $hasV143 = @($toolsets | Where-Object { $_ -match '^14\.[34]\d' }).Count -gt 0

        if (-not $hasV143)
        {
            $v145 = $toolsets | Where-Object { $_ -match '^14\.5\d' } | Select-Object -First 1
            if ($v145)
            {
                $PlatformToolset = 'v145'
            }
        }
    }
}

Write-Host "MSBuild: $msbuild"
Write-Host "Project: $vcxproj"
Write-Host "Output : $output"
if ($PlatformToolset)
{
    Write-Host "Toolset: $PlatformToolset"
}
Write-Host ''

$buildArguments = @(
    $vcxproj
    '/nologo'
    '/m'
    "/p:Configuration=$Configuration"
    '/p:Platform=x86'
    "/p:SolutionDir=$projectRoot/"
    '/v:minimal'
)

if ($PlatformToolset)
{
    $buildArguments += "/p:PlatformToolset=$PlatformToolset"
}

& $msbuild @buildArguments

if ($LASTEXITCODE -ne 0)
{
    throw "MSBuild failed with exit code $LASTEXITCODE"
}

if (-not (Test-Path -LiteralPath $output))
{
    throw "Build succeeded but $output was not produced."
}

# PE header: e_lfanew at 0x3C, Machine at e_lfanew + 4. 0x014C = i386 (x86).
$bytes = [IO.File]::ReadAllBytes($output)
$peOffset = [BitConverter]::ToInt32($bytes, 0x3C)
$machine = [BitConverter]::ToUInt16($bytes, $peOffset + 4)

Write-Host ''
Write-Host ("Built {0} ({1:N0} bytes, PE machine 0x{2:X4})" -f $output, $bytes.Length, $machine)

if ($machine -ne 0x014C)
{
    throw "Client.Library.dll is not x86 (PE machine 0x$('{0:X4}' -f $machine)). The game client is 32-bit."
}

# The import library and export file are linker artifacts, not runtime files. Remove them so the
# Build directory only contains what ships with the bot.
foreach ($artifactName in @('Client.Library.lib', 'Client.Library.exp'))
{
    $artifact = Join-Path (Split-Path -Parent $output) $artifactName

    if (Test-Path -LiteralPath $artifact)
    {
        Remove-Item -LiteralPath $artifact -Force -ErrorAction SilentlyContinue
        Write-Host "Removed linker artifact $artifactName"
    }
}

Write-Host 'BUILD-LOADER OK' -ForegroundColor Green
exit 0
