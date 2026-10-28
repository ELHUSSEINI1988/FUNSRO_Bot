param([string]$GameDirectory = 'E:\SRO\ISRO_R_PROJECT\03_Client')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Set-Location -LiteralPath $root
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vsPath = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
if (-not $vsPath) { throw 'MSBuild installation not found.' }
$msbuild = Join-Path $vsPath 'MSBuild\Current\Bin\MSBuild.exe'
$version = (Get-Content version.json -Raw | ConvertFrom-Json).version
New-Item -ItemType Directory -Path artifacts -Force | Out-Null
& $msbuild tools\phase8\InstanceProbe\InstanceProbe.csproj /restore /p:Configuration=Release /p:Platform=x86 "/p:AssemblyVersion=$version.0" "/p:FileVersion=$version" "/p:InformationalVersion=$version" /v:minimal *> artifacts\probe-build.log
if ($LASTEXITCODE -ne 0) { throw 'Probe build failed; see artifacts/probe-build.log.' }
& .\tools\phase8\bin\InstanceProbe.exe funsro $GameDirectory (Join-Path $root 'artifacts\RigidProbeUser') (Join-Path $root 'Build') *> artifacts\engine-tests-rigid.log
if ($LASTEXITCODE -ne 0) { throw 'Engine acceptance failed; see artifacts/engine-tests-rigid.log.' }
Get-Content artifacts\engine-tests-rigid.log
& .\tools\phase6\Test-BuildOutput.ps1 *> artifacts\layout-test.log
if ($LASTEXITCODE -ne 0) { throw 'Build output audit failed; see artifacts/layout-test.log.' }
Write-Output 'FUNSRO_OFFLINE_ACCEPTANCE_PASS'
