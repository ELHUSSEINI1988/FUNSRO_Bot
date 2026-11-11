# FunSRO Bot - Reverse/SmartRoute preflight (read-only audit; no live actions)
# Does not build, start, close, replace or modify game/bot binaries or profiles.
[CmdletBinding()]
param(
    [string]$Root = 'E:\SRO\ISRO_R_PROJECT\06_Tools\FunSRO_FunSro_Fork'
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $Root -PathType Container)) { throw "Project missing: $Root" }
$Root = (Resolve-Path -LiteralPath $Root).Path
$paths = @{
    Ui = 'Botbases\FunSro.Training\Views\Main.cs'
    Loop = 'Botbases\FunSro.Training\Bundle\Loop\LoopBundle.cs'
    Policy = 'Botbases\FunSro.Training\Bundle\Loop\ReverseReturnPolicy.cs'
    Probe = 'tools\phase8\InstanceProbe\ReverseFallbackProbe.cs'
    Checkpoint = 'docs\DEVELOPMENT_CHECKPOINT.md'
}
$observed = [ordered]@{
    Timestamp = (Get-Date).ToString('o')
    Project = $Root
    Sources = @()
    Evidence = [ordered]@{}
    RunningBots = @()
    Candidates = @()
    Notes = @(
       'READ-ONLY audit; no compile, bot actions or inventory changes.',
       'Offline source checks do not establish LIVE Reverse/fallback functionality.',
       'Do not copy User/profile/credential files into an update package.'
    )
}
$sourceTexts = @{}
foreach ($entry in $paths.GetEnumerator()) {
    $sourcePath = Join-Path $Root $entry.Value
    $isThere = Test-Path -LiteralPath $sourcePath -PathType Leaf
    $data = [ordered]@{ Label = $entry.Key; Path = $entry.Value; Exists = $isThere }
    if ($isThere) {
        $item = Get-Item -LiteralPath $sourcePath
        $data.LastWriteTime = $item.LastWriteTime.ToString('o')
        $data.SHA256 = (Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash
        $sourceTexts[$entry.Key] = Get-Content -LiteralPath $sourcePath -Raw
    }
    $observed.Sources += $data
}
$ui = $sourceTexts['Ui']; $loop = $sourceTexts['Loop']; $policy = $sourceTexts['Policy']; $probe = $sourceTexts['Probe']
$observed.Evidence.IndependentReverseCheckbox = [bool]($ui -match 'checkBoxUseReverse\.Visible\s*=\s*true')
$observed.Evidence.IndependentAutomaticRoute = [bool]($ui -match 'checkAutoRoute\s*=\s*new CheckBox')
$observed.Evidence.ReturnModeDropdownNotCreated = [bool]($ui -notmatch 'new\s+ComboBox\s*\{\s*Name\s*=\s*"comboReturnMode"')
$observed.Evidence.ReversePriorityPolicyPresent = [bool]($policy -match 'if\s*\(reverse\s*&&\s*!attempted\)\s*return\s+ReturnRouteChoice\.Reverse')
$observed.Evidence.AutomaticFallbackPolicyPresent = [bool]($policy -match 'if\s*\(automatic\)\s*return\s+ReturnRouteChoice\.AutomaticWalk')
$observed.Evidence.ReverseAndAutoStoredIndependently = [bool]($loop -match 'UseReverse\s*=\s*PlayerConfig.Get' -and $loop -match 'UseAutoRoute\s*=\s*PlayerConfig.Get')
$observed.Evidence.ProbePresent = [bool]($probe -match 'Both ON prioritizes Reverse')
try {
  $observed.RunningBots = @(
    Get-CimInstance Win32_Process |
    Where-Object { $_.Name -match '^(FunSRO Bot|FunSro).*\.exe$' } |
    ForEach-Object { [ordered]@{ PID=$_.ProcessId; Name=$_.Name; ExecutablePath=$_.ExecutablePath } }
  )
} catch { $observed.Notes += 'Unable to enumerate running processes: ' + $_.Exception.Message }
$candidateRoots = @(
  (Join-Path $Root 'artifacts\ReverseFallback\Candidate'),
  (Join-Path $Root 'dist\FunSRO-Bot-v0.1.0-beta.3-SmartRoute-20261031')
)
foreach ($candidate in $candidateRoots) {
   $rec = [ordered]@{ Path=$candidate; Exists=(Test-Path -LiteralPath $candidate -PathType Container); Binaries=@() }
   if ($rec.Exists) {
     $rec.Binaries = @(
       Get-ChildItem -LiteralPath $candidate -Recurse -File -ErrorAction SilentlyContinue |
       Where-Object { $_.Name -in @('FunSRO Bot.exe','FunSro.Training.dll','FunSro.Core.dll') } |
       Select-Object -First 15 |
       ForEach-Object { [ordered]@{ Name=$_.Name; Path=$_.FullName; LastWriteTime=$_.LastWriteTime.ToString('o'); SHA256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash } }
     )
   }
   $observed.Candidates += $rec
}
$reportDirectory = Join-Path $Root 'artifacts\Review'
New-Item -ItemType Directory -Force -Path $reportDirectory | Out-Null
$reportPath = Join-Path $reportDirectory ('Reverse-Preflight-{0}.json' -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
$observed | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $reportPath -Encoding utf8
Write-Host "Preflight saved: $reportPath" -ForegroundColor Green
Write-Host 'Source checks:' -ForegroundColor Cyan
$observed.Evidence | Format-List
Write-Host 'Running bot processes:' -ForegroundColor Cyan
$observed.RunningBots | Format-Table -AutoSize
Write-Host 'Candidate folders:' -ForegroundColor Cyan
$observed.Candidates | Select-Object Path,Exists,@{n='BinaryCount';e={$_.Binaries.Count}} | Format-Table -AutoSize
Write-Host 'No live game actions, builds, or updates performed.'
