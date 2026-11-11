<#
.SYNOPSIS
    Phase 6 audit of the FunSro\Build output and of the C# build/deployment layout.

.DESCRIPTION
    Verifies that a successful build deployed the expected executable, core assemblies, plugins
    and botbases, that every runtime assembly referenced by FunSro.deps.json exists, that the
    binaries are x86, and reports the pieces that only the native loader build can provide.

    This script does not build anything.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\phase6\Test-BuildOutput.ps1
#>
[CmdletBinding()]
param(
    [string]$BuildDirectory
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $BuildDirectory)
{
    $BuildDirectory = Join-Path $root 'Build'
}

$script:failures = New-Object System.Collections.Generic.List[string]

function Assert([bool]$condition, [string]$message)
{
    if ($condition)
    {
        Write-Host "PASS  $message" -ForegroundColor Green
    }
    else
    {
        Write-Host "FAIL  $message" -ForegroundColor Red
        $script:failures.Add($message)
    }
}

function Get-PeMachine([string]$path)
{
    $bytes = [IO.File]::ReadAllBytes($path)
    $peOffset = [BitConverter]::ToInt32($bytes, 0x3C)

    return [BitConverter]::ToUInt16($bytes, $peOffset + 4)
}

$BuildDirectory = (Resolve-Path -LiteralPath $BuildDirectory).Path

Write-Host "== Root assemblies" -ForegroundColor Cyan

$requiredFiles = @(
    'FunSro.exe'
    'FunSro.dll'
    'FunSro.Core.dll'
    'FunSro.FileSystem.dll'
    'FunSro.NavMeshApi.dll'
    'SDUI.dll'
    'FunSro.Updater.exe'
    'FunSro.Updater.dll'
)

foreach ($file in $requiredFiles)
{
    $path = Join-Path $BuildDirectory $file
    Assert (Test-Path -LiteralPath $path) "root file $file"
}

Write-Host ''
Write-Host '== Plugins and botbases' -ForegroundColor Cyan

$pluginNames = @(
    'FunSro.Chat', 'FunSro.CommandCenter', 'FunSro.General', 'FunSro.Inventory', 'FunSro.Items',
    'FunSro.Log', 'FunSro.Map', 'FunSro.Party', 'FunSro.Protection', 'FunSro.Quest',
    'FunSro.ServerInfo', 'FunSro.Skills', 'FunSro.Statistics'
)

$botNames = @('FunSro.Alchemy', 'FunSro.Lure', 'FunSro.Trade', 'FunSro.Training')

$pluginsDirectory = Join-Path $BuildDirectory 'Data\Plugins'
$botsDirectory = Join-Path $BuildDirectory 'Data\Bots'

foreach ($name in $pluginNames)
{
    Assert (Test-Path -LiteralPath (Join-Path $pluginsDirectory "$name.dll")) "plugin $name"
}

foreach ($name in $botNames)
{
    Assert (Test-Path -LiteralPath (Join-Path $botsDirectory "$name.dll")) "botbase $name"
}

Write-Host ''
Write-Host '== Data folders' -ForegroundColor Cyan

Assert (Test-Path -LiteralPath (Join-Path $BuildDirectory 'Data\Languages')) 'Data\Languages'
Assert (Test-Path -LiteralPath (Join-Path $BuildDirectory 'Data\Scripts')) 'Data\Scripts'
Assert (Test-Path -LiteralPath (Join-Path $BuildDirectory 'User')) 'User'

$languageFiles = @(Get-ChildItem -Path (Join-Path $BuildDirectory 'Data\Languages') -Recurse -File -ErrorAction SilentlyContinue)
Assert ($languageFiles.Count -gt 50) "language files present ($($languageFiles.Count))"

$scriptFiles = @(Get-ChildItem -Path (Join-Path $BuildDirectory 'Data\Scripts') -Recurse -File -ErrorAction SilentlyContinue)
Assert ($scriptFiles.Count -gt 0) "town scripts present ($($scriptFiles.Count))"

Write-Host ''
Write-Host '== Edition' -ForegroundColor Cyan

$editionMarker = Join-Path $BuildDirectory '.edition'
if (Test-Path -LiteralPath $editionMarker)
{
    $edition = (Get-Content -LiteralPath $editionMarker -Raw).Trim()
    $coreText = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes((Join-Path $BuildDirectory 'FunSro.Core.dll')))
    $hasItemMall = $coreText.Contains('VipRepairMall')

    Assert ($edition -eq 'Full' -or $edition -eq 'Lite') "edition marker is valid ($edition)"
    Assert (($edition -eq 'Lite') -eq (-not $hasItemMall)) "build matches the $edition edition (Item Mall compiled: $hasItemMall)"
}
else
{
    Write-Host 'SKIP  no Build\.edition marker' -ForegroundColor DarkGray
}

Write-Host ''
Write-Host '== deps.json runtime assemblies' -ForegroundColor Cyan

$depsPath = Join-Path $BuildDirectory 'FunSro.deps.json'
$missingRuntime = New-Object System.Collections.Generic.List[string]

if (Test-Path -LiteralPath $depsPath)
{
    $deps = Get-Content -LiteralPath $depsPath -Raw | ConvertFrom-Json

    foreach ($target in $deps.targets.PSObject.Properties)
    {
        foreach ($library in $target.Value.PSObject.Properties)
        {
            if (-not $library.Value.runtime)
            {
                continue
            }

            foreach ($runtimeFile in $library.Value.runtime.PSObject.Properties)
            {
                $fileName = Split-Path -Leaf ($runtimeFile.Name -replace '/', '\')
                if (-not (Test-Path -LiteralPath (Join-Path $BuildDirectory $fileName)))
                {
                    $missingRuntime.Add($fileName)
                }
            }
        }
    }
}

$missingRuntime = @($missingRuntime | Sort-Object -Unique)
Assert ($missingRuntime.Count -eq 0) 'every runtime assembly from deps.json exists in Build'

if ($missingRuntime.Count -gt 0)
{
    $missingRuntime | ForEach-Object { Write-Host "  missing: $_" -ForegroundColor Yellow }
}

Write-Host ''
Write-Host '== Architecture (PE machine 0x014C = x86)' -ForegroundColor Cyan

foreach ($file in @('FunSro.exe', 'FunSro.dll', 'FunSro.Core.dll', 'SDUI.dll', 'FunSro.Updater.exe'))
{
    $path = Join-Path $BuildDirectory $file
    if (-not (Test-Path -LiteralPath $path))
    {
        continue
    }

    $machine = Get-PeMachine $path
    Assert ($machine -eq 0x014C) "$file is x86 (0x$('{0:X4}' -f $machine))"
}

Write-Host ''
Write-Host '== Native loader (built from C++)' -ForegroundColor Cyan

$clientLibrary = Join-Path $BuildDirectory 'Client.Library.dll'
if (Test-Path -LiteralPath $clientLibrary)
{
    $machine = Get-PeMachine $clientLibrary
    Assert ($machine -eq 0x014C) "Client.Library.dll is x86 (0x$('{0:X4}' -f $machine))"
}
else
{
    Write-Host 'SKIP  Client.Library.dll is not built (required before starting the game client)' -ForegroundColor Yellow
}

Write-Host ''
if ($script:failures.Count -eq 0)
{
    Write-Host 'BUILD OUTPUT AUDIT PASSED' -ForegroundColor Green
    exit 0
}

Write-Host ("BUILD OUTPUT AUDIT FAILED ({0} failure(s))" -f $script:failures.Count) -ForegroundColor Red
exit 1
