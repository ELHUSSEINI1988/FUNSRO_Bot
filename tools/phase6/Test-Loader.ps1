<#
.SYNOPSIS
    Builds and runs LoaderProbe: a game-free runtime test for Client.Library.dll.

.DESCRIPTION
    The probe loads the native loader into a 32-bit process with the same payload that
    ClientManager writes to %TEMP%\FunSro_<pid>.tmp and verifies that the Detours hooks
    are installed (multiclient mutex rename, gateway connect redirect, bind suppression).
    A second run without a payload verifies that the DLL stays inert.

.PARAMETER DllPath
    Client.Library.dll to test. Defaults to FunSro\Build\Client.Library.dll.

.PARAMETER VcVars
    vcvars32.bat of an x86 MSVC installation.

.PARAMETER SkipBuild
    Reuse the previously compiled LoaderProbe.exe.
#>
[CmdletBinding()]
param(
    [string]$DllPath,
    [string]$VcVars,
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'

$toolsRoot = Split-Path -Parent $PSScriptRoot
$projectRoot = Split-Path -Parent $toolsRoot
$outDir = Join-Path $PSScriptRoot 'bin'
$sourcePath = Join-Path $PSScriptRoot 'LoaderProbe.cpp'
$exePath = Join-Path $outDir 'LoaderProbe.exe'

if (-not $DllPath)
{
    $DllPath = Join-Path $projectRoot 'Build\Client.Library.dll'
}

if (-not $VcVars -and -not $SkipBuild)
{
    $candidates = @()

    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere)
    {
        $vsPath = & $vswhere -latest -products * -property installationPath
        if ($vsPath)
        {
            $candidates += Join-Path $vsPath 'VC\Auxiliary\Build\vcvars32.bat'
        }
    }

    $candidates += 'E:\DeepSeek\msvc\VC\Auxiliary\Build\vcvars32.bat'

    $VcVars = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}

if (-not (Test-Path -LiteralPath $DllPath))
{
    throw "Client.Library.dll not found: $DllPath (build the C++ project first)."
}

New-Item -ItemType Directory -Path $outDir -Force | Out-Null

if (-not $SkipBuild)
{
    if (-not $VcVars -or -not (Test-Path -LiteralPath $VcVars))
    {
        throw 'vcvars32.bat not found. Install Visual Studio Build Tools (C++) or pass -VcVars <path>.'
    }

    $batchPath = Join-Path $outDir 'build-probe.bat'
    $batch = @"
@echo off
call "$VcVars" >nul
if errorlevel 1 exit /b 1
cl /nologo /EHsc /W4 /MT /DWIN32 /D_CRT_SECURE_NO_WARNINGS /D_WIN32_WINNT=0x0601 /Fo:"$outDir\LoaderProbe.obj" /Fe:"$exePath" "$sourcePath" /link ws2_32.lib
"@
    Set-Content -LiteralPath $batchPath -Value $batch -Encoding ASCII

    Write-Host "Compiling LoaderProbe (x86)..." -ForegroundColor Cyan
    & cmd.exe /c "`"$batchPath`""
    if ($LASTEXITCODE -ne 0)
    {
        throw "LoaderProbe compilation failed (exit code $LASTEXITCODE)."
    }
}

Write-Host ''
Write-Host '--- Run 1: with payload (Detours must be active) ---' -ForegroundColor Cyan
& $exePath $DllPath
$withPayload = $LASTEXITCODE

Write-Host ''
Write-Host '--- Run 2: without payload (loader must stay inert) ---' -ForegroundColor Cyan
& $exePath $DllPath --no-payload
$withoutPayload = $LASTEXITCODE

Write-Host ''
if ($withPayload -eq 0 -and $withoutPayload -eq 0)
{
    Write-Host 'LOADER PROBE PASSED' -ForegroundColor Green
    exit 0
}

Write-Host "LOADER PROBE FAILED (with payload: $withPayload, without payload: $withoutPayload)" -ForegroundColor Red
exit 1
