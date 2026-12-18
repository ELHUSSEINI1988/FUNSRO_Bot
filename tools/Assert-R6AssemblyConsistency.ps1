<#
.SYNOPSIS
    MANDATORY release gate: verifies every installed FunSRO R6 assembly copy by SHA256.

.DESCRIPTION
    The maintenance-8 defect was one Core location being updated while another stayed stale.
    Version numbers alone did not catch it. This gate therefore:

      1. Verifies the exact SHA256 of EVERY relevant installed copy:
           - FunSro.Core.dll            (root, assembly resolution)
           - Data\Plugins\FunSro.Core.dll (plugin load context)
           - Data\Bots\FunSro.Training.dll
           - FunSRO Bot.exe / FunSro.exe (byte-identical launchers)
      2. Requires the two Core copies to be byte-identical (not merely same version).
      3. Reports assembly identities from metadata WITHOUT loading into the process.
      4. Detects any unexpected duplicate Core/Training DLL elsewhere under the install
         root, which is how a stale copy survives an update.
      5. Exits non-zero on any failure, so build/deploy tooling can gate on it.

    Usage (verification only; never modifies files):
      powershell.exe -NoProfile -ExecutionPolicy Bypass -File "tools\Assert-R6AssemblyConsistency.ps1"
      powershell.exe -NoProfile -ExecutionPolicy Bypass -File "tools\Assert-R6AssemblyConsistency.ps1" -InstallRoot "<candidate staging dir>"

    To gate a candidate revision, pass -InstallRoot and override -Expected* hashes with
    the values from that candidate's manifest. NEVER relax the defaults for installed m9.
#>

[CmdletBinding()]
param(
    [string] $InstallRoot,
    [string] $Revision = 'r6-maintenance-9',
    [string] $ExpectedCoreHash = '41ABF7CD8A71EF268B2E952354F3D221A7696BA9D80471FDA2B0231B89D67E39',
    [string] $ExpectedTrainingHash = 'D6AB736FAC1B9E1F7A9FBEC2B5B698AB194317E35CF4DC935DF2210D76AD082A',
    [string] $ExpectedExeHash = '5898E0F7D300101BC65FD389B8DA63FD89026929B37B4D69968B380B3EF04C11'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Write-Pass([string] $m) { Write-Host ('[PASS] ' + $m) -ForegroundColor Green }
function Write-Fail([string] $m) { Write-Host ('[FAIL] ' + $m) -ForegroundColor Red; $script:failures++ }

if (-not $InstallRoot) {
    $projectRoot = Split-Path $PSScriptRoot -Parent
    $InstallRoot = Join-Path $projectRoot 'dist\FunSRO-Bot-v0.1.0-beta.4-FunSro-20261117-r6'
}
if (-not (Test-Path -LiteralPath $InstallRoot -PathType Container)) {
    throw "Install root not found: $InstallRoot"
}

$script:failures = 0
Write-Host "ASSEMBLY CONSISTENCY GATE - $Revision" -ForegroundColor Cyan
Write-Host "InstallRoot: $InstallRoot" -ForegroundColor Gray

$expected = [ordered]@{
    'FunSro.Core.dll'             = $ExpectedCoreHash
    'Data\Plugins\FunSro.Core.dll' = $ExpectedCoreHash
    'Data\Bots\FunSro.Training.dll' = $ExpectedTrainingHash
    'FunSRO Bot.exe'              = $ExpectedExeHash
    'FunSro.exe'                  = $ExpectedExeHash
}

# 1-3. Exact hash per copy + metadata identity (no load into the current process).
$hashes = @{}
foreach ($rel in $expected.Keys) {
    $path = Join-Path $InstallRoot $rel
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        Write-Fail "Missing required file: $rel"
        continue
    }
    $actual = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToUpperInvariant()
    $hashes[$rel] = $actual
    if ($actual -ne $expected[$rel].ToUpperInvariant()) {
        Write-Fail ("{0}: SHA256 {1} != expected {2}" -f $rel, $actual, $expected[$rel])
    } else {
        $identity = try { [System.Reflection.AssemblyName]::GetAssemblyName($path).FullName } catch { '<unreadable metadata>' }
        Write-Pass ("{0}: SHA256 {1}" -f $rel, $actual)
        Write-Host ('         ' + $identity) -ForegroundColor DarkGray
    }
}

# 2. Root and plugin Core must be byte-identical, not just same version.
if ($hashes.ContainsKey('FunSro.Core.dll') -and $hashes.ContainsKey('Data\Plugins\FunSro.Core.dll')) {
    if ($hashes['FunSro.Core.dll'] -eq $hashes['Data\Plugins\FunSro.Core.dll']) {
        Write-Pass 'Root and plugin FunSro.Core.dll are byte-identical'
    } else {
        Write-Fail 'Root and plugin FunSro.Core.dll DIFFER (the maintenance-8 stale-copy defect)'
    }
}

# 4. Detect unexpected duplicate Core/Training copies under the install root.
$allowed = @($expected.Keys | ForEach-Object { (Join-Path $InstallRoot $_).ToLowerInvariant() })
$allAssemblies = @(Get-ChildItem -LiteralPath $InstallRoot -Recurse -File -ErrorAction SilentlyContinue)
$trackedNames = @('FunSro.Core.dll', 'FunSro.Training.dll')
$duplicates = @($allAssemblies | Where-Object {
    ($_.Name -in $trackedNames) -and ($_.FullName.ToLowerInvariant() -notin $allowed)
})
if ($duplicates.Count -eq 0) {
    Write-Pass 'No unexpected duplicate Core/Training copies under the install root'
} else {
    foreach ($d in $duplicates) {
        $dupHash = (Get-FileHash -LiteralPath $d.FullName -Algorithm SHA256).Hash
        $dupMsg = 'Stale duplicate assembly: {0} SHA256 {1}' -f $d.FullName, $dupHash
        Write-Fail $dupMsg
    }
}

if ($script:failures -gt 0) {
    $failMsg = 'GATE FAILED: {0} problem(s). NO DEPLOYMENT.' -f $script:failures
    Write-Host $failMsg -ForegroundColor Red
    exit 1
}
Write-Host 'GATE PASSED: all relevant assembly copies verified by SHA256.' -ForegroundColor Green
exit 0
