param([string]$GameDirectory, [string]$BuildDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Set-Location -LiteralPath $root
# Resolution order: -GameDirectory, then FUNSRO_CLIENT_DIR, then the development checkout if present.
if (-not $GameDirectory) { $GameDirectory = $env:FUNSRO_CLIENT_DIR }
if (-not $GameDirectory) {
    $known = 'E:\SRO\ISRO_R_PROJECT\03_Client'
    if (Test-Path -LiteralPath $known) { $GameDirectory = $known }
}
if (-not $GameDirectory) { throw 'Pass -GameDirectory <path> or set FUNSRO_CLIENT_DIR to a compatible game client.' }
if (-not (Test-Path -LiteralPath $GameDirectory)) { throw "Game directory not found: $GameDirectory" }
$GameDirectory = (Resolve-Path -LiteralPath $GameDirectory).Path
if (-not $BuildDirectory) { $BuildDirectory = Join-Path $root 'Build' }
$BuildDirectory = (Resolve-Path -LiteralPath $BuildDirectory).Path
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vsPath = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
if (-not $vsPath) { throw 'MSBuild installation not found.' }
$msbuild = Join-Path $vsPath 'MSBuild\Current\Bin\MSBuild.exe'
$version = (Get-Content version.json -Raw | ConvertFrom-Json).version
New-Item -ItemType Directory -Path artifacts -Force | Out-Null
$probeDirectory = Join-Path $root 'artifacts\OfflineProductProbe'
New-Item -ItemType Directory -Path $probeDirectory -Force | Out-Null
& $msbuild tools\phase8\InstanceProbe\InstanceProbe.csproj /restore /p:Configuration=Release /p:Platform=x86 "/p:OutputPath=$probeDirectory\" "/p:OutDir=$probeDirectory\" "/p:AssemblyVersion=$version.0" "/p:FileVersion=$version" "/p:InformationalVersion=$version" /v:minimal *> artifacts\probe-build.log
if ($LASTEXITCODE -ne 0) { throw 'Probe build failed; see artifacts/probe-build.log.' }
# Test the selected release's actual dependencies, without writing into a running Build/.
Get-ChildItem -LiteralPath $BuildDirectory -Filter '*.dll' -File | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $probeDirectory -Force }
& (Join-Path $probeDirectory 'InstanceProbe.exe') funsro $GameDirectory (Join-Path $root 'artifacts\RigidProbeUser') $BuildDirectory *> artifacts\engine-tests-rigid.log
if ($LASTEXITCODE -ne 0) { throw 'Engine acceptance failed; see artifacts/engine-tests-rigid.log.' }
Get-Content artifacts\engine-tests-rigid.log
& .\tools\phase6\Test-BuildOutput.ps1 -BuildDirectory $BuildDirectory *> artifacts\layout-test.log
if ($LASTEXITCODE -ne 0) { throw 'Build output audit failed; see artifacts/layout-test.log.' }
Write-Output 'FUNSRO_OFFLINE_ACCEPTANCE_PASS'
