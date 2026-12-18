param([switch]$Online, [string]$Instance = 'Default', [string]$Character)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$exe = Join-Path $root 'Build\FunSro.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw 'Build the independent FunSRO fork first.' }
$languageList = Join-Path $root 'Build\Data\Languages\langs.rsl'
if (-not (Test-Path -LiteralPath $languageList)) {
    throw "Build\Data\Languages is incomplete (missing langs.rsl). Restore the tracked resources with: git restore -- Build/Data/Languages Build/Data/Scripts, then rebuild."
}
if ($Instance -notmatch '^[A-Za-z0-9_-]{1,64}$') { throw 'Invalid instance name.' }
if ($Character -match '["\r\n]') { throw 'Invalid character name.' }
$arguments = @('--home', ('"' + (Join-Path $root 'Build') + '"'), '--instance', $Instance, '--single-login')
if ($Character) { $arguments += @('--character', ('"' + $Character + '"')) }
if ($Online) { $arguments += '--launch-client' } else { $arguments += '--offline' }
$start = New-Object Diagnostics.ProcessStartInfo
$start.FileName = $exe
$start.WorkingDirectory = Join-Path $root 'Build'
$start.Arguments = $arguments -join ' '
$start.UseShellExecute = $false
$process = [Diagnostics.Process]::Start($start)
Write-Output ('FunSRO PID=' + $process.Id + '; Offline=' + (-not $Online))
