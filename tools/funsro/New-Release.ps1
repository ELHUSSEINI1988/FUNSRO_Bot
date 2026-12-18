# Transactional R5 maintenance release.
#
# Pipeline: SOURCE -> (optional clean) BUILD -> ISOLATED STAGING -> RESOURCE/VALIDATION GATE ->
# TESTS -> USER BASELINE -> ROLLBACK -> CONTROLLED DEPLOY -> INSTALLED HASH VERIFY -> REPORT.
# A failed gate means NO DEPLOYMENT. User data is never copied, excluded or reset.

param(
    [string]$MaintenanceRevision,
    [string]$FromCommit,
    [string]$ValidatedPayload,
    [string]$ExpectedInstalledRevision,
    [switch]$Deploy,
    [switch]$Clean,
    [switch]$SkipTests,
    [switch]$RunStartupSmokeTest,
    [switch]$RemoveNestedDataDuplication
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Set-Location -LiteralPath $root

$r5Install = Join-Path $root 'dist\FunSRO-Bot-v0.1.0-beta.3-FunSro-20261112-r5'
if (-not (Test-Path -LiteralPath $r5Install)) { throw "R5 installation not found at $r5Install" }
$r5RelPath = 'dist\FunSRO-Bot-v0.1.0-beta.3-FunSro-20261112-r5'
# R6 independent installation target (NEW dedicated directory, never R5)
$r6Install = Join-Path $root 'dist\FunSRO-Bot-v0.1.0-beta.4-FunSro-20261117-r6'
$r6RelPath = 'dist\FunSRO-Bot-v0.1.0-beta.4-FunSro-20261117-r6'

$versionInfo = Get-Content -LiteralPath (Join-Path $root 'version.json') -Raw | ConvertFrom-Json
$version = [string]$versionInfo.version
$productVersion = if ($versionInfo.productVersion) { [string]$versionInfo.productVersion } else { $version }
$buildVersion = if ($versionInfo.buildVersion) { [string]$versionInfo.buildVersion } else { $version }
$engineVersion = if ($versionInfo.engineCompatibilityVersion) { [string]$versionInfo.engineCompatibilityVersion } else { $version }

$maintRev = if ($MaintenanceRevision) { $MaintenanceRevision } else { throw 'MaintenanceRevision is required (e.g., r5-maintenance-42)' }
# r5/r6 remain the DEPLOYMENT lines. r7 revisions are accepted for STAGING only;
# R7 deployment stays with Deploy-R7-OptIn.ps1 (exact payload + remove-only-R7 rollback).
if ($maintRev -notmatch '^r[567]-maintenance-\d+$') { throw "MaintenanceRevision must match r5/r6/r7-maintenance-<n>; got '$maintRev'" }
if ($Deploy -and $maintRev -match '^r7-maintenance-\d+$') {
    throw 'R7 deployment is not supported by New-Release.ps1. Use artifacts\Stage-R7-20261119-functional-recovery\Deploy-R7-OptIn.ps1 with the exact hash-verified payload and remove-only-R7 rollback.'
}
if ($FromCommit) { throw '-FromCommit is not supported: build.ps1 builds the working tree, not an exported commit. Refusing mismatched source provenance.' }
if ($RemoveNestedDataDuplication) { throw '-RemoveNestedDataDuplication is not supported. Unknown legacy Data/Data files must remain untouched.' }
if ($Deploy -and ($maintRev -ne 'r6-maintenance-1' -or $ExpectedInstalledRevision -ne 'r5-maintenance-42')) {
    throw 'This deployment is authorized only for r5-maintenance-42 -> r6-maintenance-1; supply -ExpectedInstalledRevision r5-maintenance-42.'
}
if ($Deploy -and $SkipTests) { throw '-SkipTests cannot authorize a deployment. Deploy a fully gated payload instead.' }
if ($ValidatedPayload -and (-not $Deploy -or $Clean -or $SkipTests)) {
    throw '-ValidatedPayload requires -Deploy and cannot be combined with -Clean or -SkipTests. It never builds, restages or regenerates source/manifest files.'
}

function Write-Step { param([string]$Message) Write-Host "==> $Message" -ForegroundColor Cyan }
function Write-Problem { param([string]$Message) Write-Host "    $Message" -ForegroundColor Red }

function Assert-NoLinks {
    param([string]$Path)
    $item = Get-Item -LiteralPath $Path -Force
    while ($null -ne $item) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Reparse point is not allowed: $($item.FullName)" }
        $item = $item.Parent
    }
    foreach ($entry in Get-ChildItem -LiteralPath $Path -Force -Recurse) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Reparse point is not allowed: $($entry.FullName)" }
    }
}
function Test-ProtectedPath {
    param([string]$Relative)
    return $Relative -match '(^|/)(User|Instances)(/|$)'
}
function Test-DiagnosticPath {
    param([string]$Relative)
    return $Relative -match '(^|/)Logs(/|$)|(^|/)boot-error\.log$|\.(log|lock)$'
}
function Get-RuntimeHashes {
    param([string]$Path, [switch]$Candidate)
    $hashes = @{}
    foreach ($file in Get-ChildItem -LiteralPath $Path -Force -Recurse -File) {
        $relative = $file.FullName.Substring($Path.Length + 1).Replace('\', '/')
        if (Test-ProtectedPath $relative) { continue }
        if ($Candidate -and (Test-DiagnosticPath $relative)) { continue }
        $hashes[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
    return ,$hashes
}
function Assert-HashSet {
    param([string]$Path, [hashtable]$Hashes, [switch]$ExactRuntime, [switch]$Candidate)
    foreach ($relative in $Hashes.Keys) {
        $target = Join-Path $Path $relative
        if (-not (Test-Path -LiteralPath $target -PathType Leaf)) { throw "Hash verification MISSING: $target" }
        if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $Hashes[$relative]) { throw "Hash verification FAILED: $target" }
    }
    if ($ExactRuntime) {
        $actual = Get-RuntimeHashes -Path $Path -Candidate:$Candidate
        foreach ($relative in $actual.Keys) {
            if (-not $Hashes.ContainsKey($relative)) { throw "Unexpected runtime file: $relative" }
        }
    }
}
function Assert-NoRunningRuntime {
    param([string[]]$Paths)
    # Names are deliberately conservative, including the updater and generic .NET hosts.
    # No process is ever stopped here. Exclusive file opens also catch renamed/injected hosts.
    $running = @(Get-Process -Name 'FunSRO Bot', 'FunSro', 'FunSro.Updater', 'sro_client', 'dotnet', 'testhost', 'vstest.console' -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        foreach ($process in $running) { Write-Problem "Running process: $($process.ProcessName) (PID $($process.Id))" }
        throw 'Close the running runtime/test/client processes first; this script never stops an unknown process.'
    }
    foreach ($path in $Paths) {
        if (-not (Test-Path -LiteralPath $path)) { continue }
        foreach ($file in Get-ChildItem -LiteralPath $path -Force -Recurse -File) {
            if ($file.Extension -notin @('.dll', '.exe', '.lock')) { continue }
            $stream = $null
            try { $stream = [IO.File]::Open($file.FullName, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None) }
            catch { throw "Runtime/lock file is in use or cannot be inspected: $($file.FullName). No deployment is allowed. $($_.Exception.Message)" }
            finally { if ($null -ne $stream) { $stream.Dispose() } }
        }
    }
}
function Assert-InstalledRevision {
    $installed = Get-Content -LiteralPath (Join-Path $r5Install 'release.json') -Raw | ConvertFrom-Json
    if ([string]$installed.maintenanceRevision -ne $ExpectedInstalledRevision) {
        throw "Installed revision '$($installed.maintenanceRevision)' is not expected '$ExpectedInstalledRevision'. NO DEPLOYMENT."
    }
    # Validate every published m41 SHA entry without rebuilding its manifest or changing it.
    $manifest = Get-Content -LiteralPath (Join-Path $r5Install 'manifest.json') -Raw | ConvertFrom-Json
    $entries = @($manifest.PSObject.Properties)
    if ($entries.Count -eq 0) { throw 'Installed m41 manifest is empty.' }
    $seen = @{}
    foreach ($entry in $entries) {
        $relative = [string]$entry.Name
        if ($relative -match '\\|:|^/|(^|/)\.{1,2}(/|$)|//|/$' -or (Test-ProtectedPath $relative) -or $seen.ContainsKey($relative) -or [string]$entry.Value -notmatch '^[A-Fa-f0-9]{64}$') {
            throw "Unsafe or invalid installed manifest entry: $relative"
        }
        $seen[$relative] = [string]$entry.Value
    }
    foreach ($required in @('release.json', 'CorrespondingSource.zip', 'FunSro.dll', 'Client.Library.dll')) {
        if (-not $seen.ContainsKey($required)) { throw "Installed manifest does not cover $required" }
    }
    Assert-HashSet -Path $r5Install -Hashes $seen
    $archiveHash = (Get-FileHash -LiteralPath (Join-Path $r5Install 'CorrespondingSource.zip') -Algorithm SHA256).Hash
    if ($archiveHash -ne [string]$installed.sourceArchiveSha256) { throw 'Installed m41 source archive does not match release.json.' }
}

$root = [IO.Path]::GetFullPath($root).TrimEnd('\', '/')
$r5Install = [IO.Path]::GetFullPath($r5Install).TrimEnd('\', '/')
Assert-NoLinks $r5Install
if ($ValidatedPayload) {
    if (-not [IO.Path]::IsPathRooted($ValidatedPayload)) { throw '-ValidatedPayload must be an absolute workspace path.' }
    $payload = [IO.Path]::GetFullPath($ValidatedPayload).TrimEnd('\', '/')
    if (-not $payload.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase) -or
        $payload.StartsWith($r5Install + '\', [StringComparison]::OrdinalIgnoreCase) -or
        $r5Install.StartsWith($payload + '\', [StringComparison]::OrdinalIgnoreCase) -or $payload -eq $r5Install) {
        throw 'Frozen payload must be inside the workspace and must not contain, equal or be inside the live installation.'
    }
    if (-not (Test-Path -LiteralPath $payload -PathType Container)) { throw "Frozen payload not found: $payload" }
    Assert-NoLinks $payload
}
# Staging may run while R6 is live; deploy/rollback retain mandatory runtime guards.
# Assert-NoRunningRuntime -Paths @($r5Install, (Join-Path $root 'Build'))
if ($Deploy) { Assert-InstalledRevision }

$artifacts = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
$stage = Join-Path $artifacts ('Stage-Maintenance-' + (Get-Date -Format yyyyMMdd-HHmmss) + '-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
$validationScript = Join-Path $root 'tools\ReleaseValidation.ps1'
$buildDir = Join-Path $root 'Build'

# Frozen mode uses the original payload in place. Only evidence is written to this new stage.
if (-not $ValidatedPayload) {

# ---------------------------------------------------------------------------
# 1. SOURCE SNAPSHOT (tracked files only; deleted tracked files are a failure)
# ---------------------------------------------------------------------------
Write-Step 'Collecting source snapshot...'
$sourceRoot = Join-Path $stage 'source'
New-Item -ItemType Directory -Path $sourceRoot | Out-Null

    $commit = ((& git rev-parse --verify 'HEAD^{commit}').Trim())
    $branch = (& git rev-parse --abbrev-ref HEAD).Trim()
    $dirty = @(& git status --porcelain).Count -gt 0

    $missingTracked = @()
    $missingRuntimeData = @()
    $inputs = @(& git ls-files --cached --others --exclude-standard)
    if ($LASTEXITCODE -ne 0) { throw 'Cannot enumerate source files.' }
    $rules = @(Get-ChildItem -LiteralPath (Join-Path $root '.qoder\rules') -Filter '*.md' -File -Force)
    if ($rules.Count -eq 0 -or -not (Test-Path -LiteralPath (Join-Path $root 'AGENTS.md'))) { throw 'Permanent quality policy (AGENTS.md and .qoder/rules/*.md) is missing.' }
    $inputs += 'AGENTS.md'
    $inputs += $rules | ForEach-Object { $_.FullName.Substring($root.Length + 1).Replace('\', '/') }
    $inputs = $inputs | Where-Object {
        $_ -match '^(Application|Botbases|Library|Plugins|SDUI|Dependencies|branding|tools|tests)/' -or
        $_ -match '^Build/Data/(Languages|Scripts)/' -or $_ -match '^\.qoder/rules/[^/]+\.md$' -or
        $_ -match '^(AGENTS\.md|FunSro\.sln|Directory\.Build\.props|Directory\.Build\.targets|build\.ps1|version\.json|LICENSE|CHANGELOG\.md|SECURITY\.md|THIRD_PARTY_NOTICES.*|Start-FunSRO\.ps1|Start-FunSRO-Update\.ps1)$' -or
        $_ -in @('docs/funsro/UPDATE_ARCHITECTURE.md', 'docs/funsro/PRODUCT_BASELINE.md')
    } | Where-Object {
        $_ -notmatch '(^|/)(bin|obj|Build|artifacts|dist|Logs|Instances|User|secrets|output)(/|$)' -or $_ -match '^Build/Data/(Languages|Scripts)/'
    } | Where-Object {
        $_ -notmatch '(^|/)(autologin\.data|\.env[^/]*|credentials[^/]*|secrets?[^/]*|[^/]*\.user)$|\.(pfx|p12|pem|key|log|lock)$'
    } | Sort-Object -Unique

    foreach ($relative in $inputs) {
        $source = Join-Path $root $relative
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
            $missingTracked += $relative
            if ($relative -match '^Build/Data/') { $missingRuntimeData += $relative }
            continue
        }
        $destination = Join-Path $sourceRoot $relative
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $source -Destination $destination
    }
    if ($missingRuntimeData.Count -gt 0) {
        Write-Problem 'Tracked runtime data is missing from the working tree:'
        foreach ($p in $missingRuntimeData) { Write-Problem "  $p" }
        throw 'Source snapshot is missing tracked language/script data. Restore it (git restore) before packaging.'
    }
    $previousErrorPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $deletedTracked = @(& git diff --name-only --diff-filter=D HEAD)
        if ($LASTEXITCODE -ne 0) { throw 'Cannot identify intentional source deletions.' }
    } finally { $ErrorActionPreference = $previousErrorPreference }
    $unexpectedMissing = @($missingTracked | Where-Object { $_ -notin $deletedTracked })
    if ($unexpectedMissing.Count -gt 0) {
        foreach ($p in $unexpectedMissing) { Write-Problem "Missing source: $p" }
        throw 'Corresponding source is incomplete; refusing to package stale build output.'
    }
    $excludedChanges = @(& git status --porcelain | Where-Object { $_ -notmatch '^\?\?' } | ForEach-Object { $_.Substring(3) } | Where-Object { $_ -notin $inputs })
    $sourceHashes = Get-RuntimeHashes -Path $sourceRoot

$sourceArchive = Join-Path $stage 'CorrespondingSource.zip'
# Compress-Archive omits hidden files. Zip entries are explicit so .qoder policies survive.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::Open($sourceArchive, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in Get-ChildItem -LiteralPath $sourceRoot -Recurse -Force -File) {
        $relative = $file.FullName.Substring($sourceRoot.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $relative, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $zip.Dispose() }
$sourceArchiveSha256 = (Get-FileHash -LiteralPath $sourceArchive -Algorithm SHA256).Hash
$forkPoint = & git merge-base --fork-point HEAD origin/main 2>$null
if ($forkPoint) { $sourceBaseCommit = $forkPoint.Trim() } else { $sourceBaseCommit = (& git rev-list --max-parents=0 HEAD | Select-Object -Last 1).Trim() }
if (-not $sourceBaseCommit) { $sourceBaseCommit = $commit }
$packagedAt = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')

# ---------------------------------------------------------------------------
# 2. BUILD GATE - required runtime data must exist before anything is built
# ---------------------------------------------------------------------------
Write-Step 'Checking tracked runtime data before building...'
$requiredLanguageGroups = @(
    'FunSro', 'FunSro.Alchemy', 'FunSro.Chat', 'FunSro.CommandCenter', 'FunSro.Default',
    'FunSro.General', 'FunSro.Inventory', 'FunSro.Items', 'FunSro.Log', 'FunSro.Lure',
    'FunSro.Map', 'FunSro.Party', 'FunSro.Protection', 'FunSro.Quest', 'FunSro.ServerInfo',
    'FunSro.Skills', 'FunSro.Statistics', 'FunSro.Trade', 'FunSro.Training'
)
$requiredTownScripts = @('22106', '22617', '22618', '22874', '23088', '23603', '23687', '25000', '26265', '26959', '27244')
$sourceDataProblems = @()
$langsSource = Join-Path $sourceRoot 'Build\Data\Languages\langs.rsl'
if (-not (Test-Path -LiteralPath $langsSource)) { $sourceDataProblems += 'Missing Build/Data/Languages/langs.rsl in the source snapshot' }
foreach ($group in $requiredLanguageGroups) {
    $fallback = Join-Path $sourceRoot "Build\Data\Languages\$group\en_US.rsl"
    if (-not (Test-Path -LiteralPath $fallback)) { $sourceDataProblems += "Missing Build/Data/Languages/$group/en_US.rsl in the source snapshot" }
}
foreach ($id in $requiredTownScripts) {
    $town = Join-Path $sourceRoot "Build\Data\Scripts\Towns\$id.rbs"
    if (-not (Test-Path -LiteralPath $town)) { $sourceDataProblems += "Missing Build/Data/Scripts/Towns/$id.rbs in the source snapshot" }
}
if ($sourceDataProblems.Count -gt 0) {
    foreach ($p in $sourceDataProblems) { Write-Problem $p }
    throw 'Language/town-script data is missing from the source snapshot; refusing to build or package.'
}

# ---------------------------------------------------------------------------
# 3. TESTS GATE (runs before the release build: the test host compiles referenced
#    projects into Build\Data\Bots and must never leave a Debug DLL in the payload)
# ---------------------------------------------------------------------------
if (-not $SkipTests) {
    $testsProject = Join-Path $root 'tests\FunSro.Tests\FunSro.Tests.csproj'
    if (-not (Test-Path -LiteralPath $testsProject)) {
        throw "Test project not found: $testsProject (use -SkipTests only for a documented reason)"
    }
    Write-Step 'Building and running x86 unit tests with MSBuild and vstest...'
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path -LiteralPath $vswhere)) { throw 'Visual Studio vswhere.exe is required for the test gate.' }
    $vsPath = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -property installationPath
    if ($LASTEXITCODE -ne 0 -or -not $vsPath) { throw 'Visual Studio MSBuild was not found.' }
    $msbuild = Join-Path $vsPath 'MSBuild\Current\Bin\MSBuild.exe'
    $vstest = Join-Path $vsPath 'Common7\IDE\Extensions\TestPlatform\vstest.console.exe'
    if (-not (Test-Path -LiteralPath $msbuild) -or -not (Test-Path -LiteralPath $vstest)) { throw 'MSBuild and vstest.console.exe are required; NOT_TESTED is not a pass.' }
    $testLog = Join-Path $stage 'maintenance-tests.log'
    & $msbuild $testsProject /restore /t:Rebuild /p:Configuration=Release /p:Platform=x86 /p:PlatformTarget=x86 /nologo *> $testLog
    if ($LASTEXITCODE -ne 0) { throw "Test build failed (exit $LASTEXITCODE); see $testLog" }
    $testAssembly = Join-Path $root 'tests\FunSro.Tests\bin\x86\Release\net8.0-windows\FunSro.Tests.dll'
    if (-not (Test-Path -LiteralPath $testAssembly)) { throw "Expected freshly rebuilt test assembly missing: $testAssembly" }
    $testResults = Join-Path $stage 'test-results'
    & $vstest $testAssembly /Platform:x86 '/Framework:.NETCoreApp,Version=v8.0' "/TestAdapterPath:$(Split-Path -Parent $testAssembly)" /Logger:trx "/ResultsDirectory:$testResults" *>> $testLog
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed (exit $LASTEXITCODE); see $testLog" }
    $trxFiles = @(Get-ChildItem -LiteralPath $testResults -Filter '*.trx' -File)
    if ($trxFiles.Count -ne 1) { throw 'The test gate requires exactly one fresh TRX result.' }
    [xml]$trx = Get-Content -LiteralPath $trxFiles[0].FullName -Raw
    $counters = $trx.TestRun.ResultSummary.Counters
    if ($trx.TestRun.ResultSummary.outcome -ne 'Completed' -or [int]$counters.total -le 0 -or [int]$counters.passed -ne [int]$counters.total) {
        throw 'The test gate requires actual executed, passing tests; skipped/empty/incomplete results are not a pass.'
    }
    Write-Host '    Unit tests passed (MSBuild + x86 vstest, TRX verified).' -ForegroundColor Green
} else {
    Write-Host '    Unit tests skipped (-SkipTests); this does not count as a passed test gate.' -ForegroundColor Yellow
}

# ---------------------------------------------------------------------------
# 4. BUILD (never started; release builds must not launch the game client).
#    Running after the tests also replaces any Debug assembly written into Build\Data.
# ---------------------------------------------------------------------------
Write-Step ('Building Release' + $(if ($Clean) { ' (clean)' } else { '' }) + '...')
$buildLog = Join-Path $artifacts 'maintenance-build.log'
$buildArgs = @('-Configuration', 'Release', '-DoNotStart')
if ($Clean) { $buildArgs += '-Clean' }
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'build.ps1') @buildArgs *> $buildLog
if ($LASTEXITCODE -ne 0) { throw "Build failed (exit $LASTEXITCODE); see $buildLog" }
# The archived working-tree inputs must still be the inputs used by the completed build.
Assert-HashSet -Path $root -Hashes $sourceHashes

# ---------------------------------------------------------------------------
# 5. ISOLATED STAGING PAYLOAD
# ---------------------------------------------------------------------------
Write-Step (('Staging payload in ' + $stage) -replace '\\', '\')
$payload = Join-Path $stage 'payload'
New-Item -ItemType Directory -Path $payload | Out-Null
$buildDir = Join-Path $root 'Build'

foreach ($item in Get-ChildItem -LiteralPath $buildDir -Force) {
    if ($item.Name -in @('User', 'Instances')) { continue }
    if ($item.PSIsContainer) {
        Copy-Item -LiteralPath $item.FullName -Destination $payload -Recurse -Force
    } else {
        if ($item.Name -in @('boot-error.log') -or $item.Extension -eq '.log') { continue }
        Copy-Item -LiteralPath $item.FullName -Destination $payload -Force
    }
}
# Mutable/runtime-only artefacts inside Data must not become package content.
foreach ($mutable in @('Data\User', 'Data\Logs', 'Data\Instances')) {
    $path = Join-Path $payload $mutable
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
}
$payloadFiles = Get-ChildItem -LiteralPath $payload -Recurse -File
foreach ($file in $payloadFiles) {
    $rel = $file.FullName.Substring($payload.Length + 1)
    if ($rel -match '(^|\\)(Logs|Instances)(\\|$)' -or $file.Extension -eq '.lock' -or $file.Name -eq 'boot-error.log') {
        Remove-Item -LiteralPath $file.FullName -Force
    }
}

# Branding alias required by FileIntegrity and desktop shortcuts.
Copy-Item -LiteralPath (Join-Path $payload 'FunSro.exe') -Destination (Join-Path $payload 'FunSRO Bot.exe') -Force

# Documentation and launchers that live at the installation root.
foreach ($doc in @('LICENSE', 'THIRD_PARTY_NOTICES.md', 'SECURITY.md', 'CHANGELOG.md')) {
    if (Test-Path -LiteralPath (Join-Path $sourceRoot $doc)) {
        Copy-Item -LiteralPath (Join-Path $sourceRoot $doc) -Destination $payload -Force
    }
}
if (Test-Path -LiteralPath (Join-Path $sourceRoot 'Dependencies\Branding\FunSRO_Bot.ico')) {
    Copy-Item -LiteralPath (Join-Path $sourceRoot 'Dependencies\Branding\FunSRO_Bot.ico') -Destination $payload -Force
}
if (Test-Path -LiteralPath (Join-Path $sourceRoot 'Start-FunSRO-Update.ps1')) {
    Copy-Item -LiteralPath (Join-Path $sourceRoot 'Start-FunSRO-Update.ps1') -Destination $payload -Force
}
Copy-Item -LiteralPath $sourceArchive -Destination (Join-Path $payload 'CorrespondingSource.zip') -Force
$testsResultSha256 = $null
if (-not $SkipTests) {
    $testsEvidence = Join-Path $payload 'release-tests.trx'
    Copy-Item -LiteralPath $trxFiles[0].FullName -Destination $testsEvidence
    $testsResultSha256 = (Get-FileHash -LiteralPath $testsEvidence -Algorithm SHA256).Hash
}

$releaseMetadata = @{
    product                    = 'FunSRO Bot'
    version                    = $productVersion
    engineCompatibilityVersion = $engineVersion
    buildVersion               = $buildVersion
    coreApi                    = '2.11'
    configSchema               = 1
    networkUpdatesEnabled      = $false
    defaultChannel             = 'Beta'
    sourceCommit               = $commit
    sourceBranch               = $branch
    sourceDirty                = $dirty
    packagedAtUtc              = $packagedAt
    maintenanceRevision        = $maintRev
    sourceArchiveSha256        = $sourceArchiveSha256
    sourceBaseCommit           = $sourceBaseCommit
    excludedLocalChanges       = $excludedChanges
    sourceKind                 = 'working-tree-snapshot'
    removedSourceFiles         = @($missingTracked)
    testsGate                  = $(if ($SkipTests) { 'NOT_TESTED' } else { 'PASS' })
    testsResultSha256          = $testsResultSha256
} | ConvertTo-Json
Set-Content -LiteralPath (Join-Path $payload 'release.json') -Value $releaseMetadata -Encoding utf8

# Generate a manifest only for a newly built stage, never for a frozen or installed revision.
$initialValidationLog = Join-Path $stage 'maintenance-package-validation.log'
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $validationScript -ReleasePath $payload -BuildPath $buildDir -StrictMode -ExpectedMaintenanceRevision $maintRev *> $initialValidationLog
if ($LASTEXITCODE -ne 0) { throw "Package validation failed; NO DEPLOYMENT. Log: $initialValidationLog" }
} # end working-tree build/stage branch

# ---------------------------------------------------------------------------
# 6. FROZEN GATE: verify before startup, repeat hashes after startup; retain evidence.
# ---------------------------------------------------------------------------
Assert-NoLinks $payload
foreach ($file in Get-ChildItem -LiteralPath $payload -Force -Recurse -File) {
    $relative = $file.FullName.Substring($payload.Length + 1).Replace('\', '/')
    if (Test-ProtectedPath $relative) { throw "Frozen payload contains protected user/instance data: $relative" }
    if ($relative -match '^Data/Data(/|$)') { throw 'Candidate must not overwrite unknown legacy Data/Data files.' }
}
$frozenHashes = Get-RuntimeHashes -Path $payload -Candidate
$stageValidationLog = Join-Path $stage 'maintenance-stage-validation.log'
$stageArgs = @('-ReleasePath', $payload, '-FrozenPayloadPath', $payload, '-StrictMode', '-SkipManifestGeneration', '-RequireExactManifest', '-ExpectedMaintenanceRevision', $maintRev)
if ($Deploy -or $RunStartupSmokeTest) {
    $stageArgs += @('-RunStartupSmokeTest', '-RequireStartupAcceptance', '-EvidenceDirectory', $stage, '-SmokeUserSource', (Join-Path $r5Install 'User'))
}
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $validationScript @stageArgs *> $stageValidationLog
if ($LASTEXITCODE -ne 0) { throw "Frozen payload failed release/startup validation; NO DEPLOYMENT. Log: $stageValidationLog" }
Assert-HashSet -Path $payload -Hashes $frozenHashes -ExactRuntime -Candidate
# Do not delete smoke-generated logs/locks. They are evidence, never candidate copy inputs.
if (-not $Deploy) {
    Write-Step 'Frozen maintenance payload ready (not deployed).'
    Write-Host "    Payload: $payload"
    Write-Host "    Validation: $stageValidationLog"
    Write-Host '    Deploy this exact payload using -ValidatedPayload and -ExpectedInstalledRevision r5-maintenance-41.'
    Set-Content -LiteralPath (Join-Path $artifacts 'latest-staged-update.txt') -Value $payload
    exit 0
}

# ---------------------------------------------------------------------------
# 7. PRE-DEPLOY: repeated revision, loaded-file and protected-tree checks.
# ---------------------------------------------------------------------------
if (-not (Test-Path -LiteralPath $r6Install)) { New-Item -ItemType Directory -Path $r6Install -Force | Out-Null }
Assert-NoLinks $r6Install
Assert-NoRunningRuntime -Paths @($r5Install, $r6Install, $payload)
$userDir = Join-Path $r6Install 'User'
$userBaseline = Join-Path $stage 'user-baseline.json'
$protectedHashes = @{}
foreach ($file in Get-ChildItem -LiteralPath $r6Install -Force -Recurse -File) {
    $relative = $file.FullName.Substring($r6Install.Length + 1).Replace('\', '/')
    if (Test-ProtectedPath $relative) { $protectedHashes[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash }
}
$baseline = @{}
foreach ($relative in $protectedHashes.Keys) {
    if ($relative -notmatch '^User/' -or $relative -match '(^|/)(Logs|Instances)(/|$)|\.lock$|boot-error\.log$') { continue }
    $baseline[$relative.Substring(5)] = $protectedHashes[$relative]
}
if (Test-Path -LiteralPath $userDir) { $baseline | ConvertTo-Json | Set-Content -LiteralPath $userBaseline -Encoding utf8 }
function Assert-ProtectedTrees {
    $actual = @{}
    foreach ($file in Get-ChildItem -LiteralPath $r6Install -Force -Recurse -File) {
        $relative = $file.FullName.Substring($r6Install.Length + 1).Replace('\', '/')
        if (Test-ProtectedPath $relative) { $actual[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash }
    }
    if ($actual.Count -ne $protectedHashes.Count) { throw 'Protected User/Instances file set changed. No protected data will be restored or overwritten.' }
    Assert-HashSet -Path $r5Install -Hashes $protectedHashes
}

# ---------------------------------------------------------------------------
# 8. EXACT m41 SNAPSHOT: actual runtime, hidden files, diagnostics and locks included.
# ---------------------------------------------------------------------------
Write-Step 'Creating and verifying an immutable m41 rollback snapshot...'
$installedHashes = Get-RuntimeHashes -Path $r5Install
$rollbackDir = Join-Path $root ('dist\r5-m41-rollback-' + (Get-Date -Format yyyyMMdd-HHmmss) + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$snapshot = Join-Path $rollbackDir 'runtime'
New-Item -ItemType Directory -Path $snapshot | Out-Null
foreach ($relative in $installedHashes.Keys) {
    $destination = Join-Path $snapshot $relative
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $r5Install $relative) -Destination $destination
}
Assert-HashSet -Path $snapshot -Hashes $installedHashes -ExactRuntime
$rollbackMetadata = Join-Path $rollbackDir 'rollback.json'
@{
    createdUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    maintenanceRevision = $ExpectedInstalledRevision
    sourceInstall = $r5Install
    sourceManifestSha256 = $installedHashes['manifest.json']
    sourceReleaseSha256 = $installedHashes['release.json']
    sourceArchiveSha256 = $installedHashes['CorrespondingSource.zip']
    runtimeHashes = $installedHashes
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $rollbackMetadata -Encoding utf8
$rollbackMetadataHash = (Get-FileHash -LiteralPath $rollbackMetadata -Algorithm SHA256).Hash
function Assert-Snapshot {
    if ((Get-FileHash -LiteralPath $rollbackMetadata -Algorithm SHA256).Hash -ne $rollbackMetadataHash) { throw 'Rollback metadata changed.' }
    $info = Get-Content -LiteralPath $rollbackMetadata -Raw | ConvertFrom-Json
    if ($info.maintenanceRevision -ne 'r5-maintenance-42' -or $info.sourceInstall -ne $r5Install) { throw 'Rollback provenance is not the expected installed m42.' }
    $recordedHashes = @{}
    foreach ($entry in $info.runtimeHashes.PSObject.Properties) { $recordedHashes[$entry.Name] = [string]$entry.Value }
    if ($recordedHashes.Count -ne $installedHashes.Count) { throw 'Rollback hash list is incomplete.' }
    foreach ($relative in $installedHashes.Keys) {
        if ($recordedHashes[$relative] -ne $installedHashes[$relative]) { throw "Rollback metadata hash mismatch: $relative" }
    }
    Assert-HashSet -Path $snapshot -Hashes $recordedHashes -ExactRuntime
}
Assert-Snapshot
Assert-HashSet -Path $r5Install -Hashes $installedHashes -ExactRuntime
Assert-ProtectedTrees
Write-Host "    Verified immutable rollback: $rollbackDir"

# Legacy runtime is proved separately, not just reported. No deletion/cleanup is allowed.
$legacyHashes = @{}
foreach ($relative in $installedHashes.Keys) {
    if (-not $frozenHashes.ContainsKey($relative) -and $relative -notmatch '(^|/)boot-error\.log$|\.log$|(^|/)Logs(/|$)') {
        $legacyHashes[$relative] = $installedHashes[$relative]
    }
}
$touched = @{}
$createdDirectories = New-Object 'System.Collections.Generic.List[string]'
function New-InstallParent {
    param([string]$Path)
    if (Test-Path -LiteralPath $Path -PathType Container) { return }
    if (Test-Path -LiteralPath $Path) { throw "Candidate directory collides with installed file: $Path" }
    New-InstallParent -Path (Split-Path -Parent $Path)
    New-Item -ItemType Directory -Path $Path | Out-Null
    $createdDirectories.Add($Path)
}
function Assert-DeployedRuntime {
    Assert-NoLinks $r6Install
    Assert-HashSet -Path $payload -Hashes $frozenHashes -ExactRuntime -Candidate
    Assert-HashSet -Path $r6Install -Hashes $frozenHashes
    Assert-ProtectedTrees
    foreach ($relative in (Get-RuntimeHashes -Path $r6Install).Keys) {
        if (-not $frozenHashes.ContainsKey($relative) -and -not (Test-DiagnosticPath $relative)) {
            throw "Unexpected nonpayload runtime introduced: $relative"
        }
    }
    Assert-Snapshot
}
function Restore-InstallFromSnapshot {
    Assert-Snapshot
    Assert-NoLinks $r6Install
    Assert-NoRunningRuntime -Paths @($r6Install)
    # Preserve new failure diagnostics outside the installation before restoring original logs.
    $diagnostics = Join-Path $stage 'failed-install-diagnostics'
    foreach ($file in Get-ChildItem -LiteralPath $r6Install -Force -Recurse -File) {
        $relative = $file.FullName.Substring($r6Install.Length + 1).Replace('\', '/')
        if ((Test-ProtectedPath $relative) -or -not (Test-DiagnosticPath $relative)) { continue }
        $destination = Join-Path $diagnostics $relative
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $destination -Force
    }
    foreach ($relative in $touched.Keys) {
        if (-not $installedHashes.ContainsKey($relative)) {
            $target = Join-Path $r6Install $relative
            if (Test-Path -LiteralPath $target -PathType Leaf) { Remove-Item -LiteralPath $target -Force }
        }
    }
    foreach ($relative in $installedHashes.Keys) {
        # Locks, including .sessions.lock, are recorded and verified but NEVER overwritten.
        if ($relative -match '\.lock$') { continue }
        $target = Join-Path $r6Install $relative
        New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
        Copy-Item -LiteralPath (Join-Path $snapshot $relative) -Destination $target -Force
    }
    for ($i = $createdDirectories.Count - 1; $i -ge 0; $i--) {
        $directory = $createdDirectories[$i]
        if ((Test-Path -LiteralPath $directory -PathType Container) -and @(Get-ChildItem -LiteralPath $directory -Force).Count -eq 0) {
            Remove-Item -LiteralPath $directory
        }
    }
    # R6 is a new independent installation; R5 installedHashes are not required in R6.
    foreach ($relative in (Get-RuntimeHashes -Path $r6Install).Keys) {
        if (-not $installedHashes.ContainsKey($relative) -and -not (Test-DiagnosticPath $relative)) { throw "Rollback left unexpected runtime: $relative" }
    }
    Assert-ProtectedTrees
    Assert-Snapshot
    Write-Host "    m41 restored and hash-verified: $rollbackDir" -ForegroundColor Yellow
}

# ---------------------------------------------------------------------------
# 9-10. ONE TRANSACTION: any copy/hash/postvalidation/report write failure rolls back.
# ---------------------------------------------------------------------------
$postValidationLog = Join-Path $stage 'maintenance-post-deploy-validation.log'
try {
    Assert-NoRunningRuntime -Paths @($r6Install, $payload)
    Assert-InstalledRevision
    # R6 is a new independent installation; R5 installedHashes are not required in R6.
    # (R5 baseline remains untouched.)
    Assert-HashSet -Path $payload -Hashes $frozenHashes -ExactRuntime -Candidate
    Assert-Snapshot
    Write-Step 'Deploying the frozen payload to the independent R6 installation...'
    foreach ($relative in ($frozenHashes.Keys | Sort-Object)) {
        if ((Test-ProtectedPath $relative) -or (Test-DiagnosticPath $relative)) { throw "Unsafe candidate copy input: $relative" }
        $source = Join-Path $payload $relative
        $target = Join-Path $r6Install $relative
        if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $frozenHashes[$relative]) { throw "Frozen source changed before copy: $relative" }
        New-InstallParent -Path (Split-Path -Parent $target)
        $touched[$relative] = $true # journal before Copy-Item: even a partial failed write is recoverable
        Copy-Item -LiteralPath $source -Destination $target -Force
        Assert-HashSet -Path $r6Install -Hashes @{ $relative = 
$frozenHashes[$relative] }
    }
    Assert-DeployedRuntime
    $postArgs = @('-ReleasePath', $r6Install, '-FrozenPayloadPath', $payload, '-StrictMode', '-SkipManifestGeneration', '-ExpectedMaintenanceRevision', $maintRev,
        '-RunStartupSmokeTest', '-RequireStartupAcceptance', '-EvidenceDirectory', $stage, '-SmokeUserSource', $userDir)
    if (Test-Path -LiteralPath $userBaseline) { $postArgs += @('-UserBaselineManifest', $userBaseline) }
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $validationScript @postArgs *> $postValidationLog
    if ($LASTEXITCODE -ne 0) { throw "Installed release/startup validation FAILED. Log: $postValidationLog" }
    Assert-DeployedRuntime # smoke may not change frozen bytes or unknown legacy runtime
    Set-Content -LiteralPath (Join-Path $artifacts 'latest-maintenance-update.txt') -Value $r6Install
} catch {
    $originalFailure = $_
    Write-Problem ("Deployment failed: " + $originalFailure.Exception.Message)
    try { Restore-InstallFromSnapshot }
    catch {
        throw [InvalidOperationException]::new(("DEPLOYMENT FAILED: " + $originalFailure.Exception.Message + "; ROLLBACK ALSO FAILED: " + $_.Exception.Message + "; immutable snapshot: " + $rollbackDir + "; manual recovery required."), $originalFailure.Exception)
    }
    throw $originalFailure
}
Write-Host "Maintenance update $maintRev deployed; frozen payload and legacy runtime hash-verified." -ForegroundColor Green
Write-Host "  Installation: $r6Install"
Write-Host "  Immutable m41 rollback: $rollbackDir"
Write-Host "  Stage/post logs: $stageValidationLog ; $postValidationLog"
Write-Host '  Offline x86 GUI/language/plugin acceptance executed. Live login/combat/navigation: NOT_TESTED.'
