param([switch]$Online)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$exe = Join-Path $root 'Build\TNBot.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw 'Build the independent FunSRO fork first.' }
$arguments = @('--home', ('"' + (Join-Path $root 'Build') + '"'), '--instance', 'ExpBase', '--character', 'ExpBase', '--single-login')
if ($Online) { $arguments += '--launch-client' } else { $arguments += '--offline' }
$start = New-Object Diagnostics.ProcessStartInfo
$start.FileName = $exe
$start.WorkingDirectory = Join-Path $root 'Build'
$start.Arguments = $arguments -join ' '
$start.UseShellExecute = $false
$process = [Diagnostics.Process]::Start($start)
Write-Output ('FunSRO PID=' + $process.Id + '; Offline=' + (-not $Online))
