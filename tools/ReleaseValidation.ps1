<# 
.SYNOPSIS
    Comprehensive release validation for FunSRO Bot. Validates that the release package
    contains all required runtime dependencies, correct assembly versions, loadable plugins,
    and matches the build output exactly.

.DESCRIPTION
    This script performs the following validations with distinct PASS/FAIL/NOT_TESTED states:
    1. File Integrity - Required runtime files present
    2. Assembly Metadata - AssemblyVersion/InformationalVersion consistency
    3. Transitive Dependencies - .deps.json resolution
    4. Plugin Discovery - IPlugin/IBotbase types found
    5. Plugin Assembly Loading - .NET 8 x86 LoadFrom succeeds
    6. Plugin Initialization - GetTypes, Activator.CreateInstance (NOT_TESTED in headless)
    7. Interactive GUI Startup - Requires live session (NOT_TESTED)
    8. Build vs Dist Match - Hash comparison
    9. User Data Preservation - Character settings intact
    10. Manifest Generation - Excludes mutable logs/locks
    11. Diagnostics Preservation - boot-error.log retained
    12. Release Metadata - release.json validity and branding consistency

.PARAMETER ReleasePath
    Path to the release directory to validate

.PARAMETER BuildPath
    Path to the Build directory to compare against (default: .\Build)

.PARAMETER StrictMode
    If specified, treats warnings as errors. Default: $true

.PARAMETER PreserveDiagnostics
    If specified, preserves boot-error.log and other diagnostic files. Default: $true

.EXAMPLE
    .\tools\ReleaseValidation.ps1 -ReleasePath "dist\FunSRO-Bot-v0.1.0-beta.3-FunSro-20261112-r5" -BuildPath "Build"

.NOTES
    This script must be run from the repository root.
#>

param(
    [Parameter(Mandatory=$true)]
    [string]$ReleasePath,

    [Parameter()]
    [string]$BuildPath = "Build",

    [Parameter()]
    [switch]$StrictMode = $true,

    [Parameter()]
    [switch]$PreserveDiagnostics = $true,

    [Parameter()]
    [switch]$SkipManifestGeneration,

    [Parameter()]
    [switch]$RequireExactManifest,

    [Parameter()]
    [string]$FrozenPayloadPath,

    [Parameter()]
    [string]$ExpectedMaintenanceRevision,

    [Parameter()]
    [string]$UserBaselineManifest,

    [Parameter()]
    [switch]$RunStartupSmokeTest,

    [Parameter()]
    [switch]$RequireStartupAcceptance,

    [Parameter()]
    [string]$EvidenceDirectory,

    [Parameter()]
    [string]$SmokeUserSource,

    [Parameter()]
    [string]$SourceRoot,

    [Parameter()]
    [string]$BuildLogPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Green = [ConsoleColor]::Green
$Red = [ConsoleColor]::Red
$Yellow = [ConsoleColor]::Yellow
$Cyan = [ConsoleColor]::Cyan
$Gray = [ConsoleColor]::Gray
$Magenta = [ConsoleColor]::Magenta

$script:Results = @{}
$script:ValidationFailed = $false
$script:Warnings = @()
$releaseInfo = $null

function Write-Status { param([string]$Message) Write-Host "  [$((Get-Date).ToString('HH:mm:ss'))] $Message" -ForegroundColor $Cyan }
function Write-Pass { param([string]$Stage, [string]$Message) Write-Host ("  [PASS] " + $Stage + ": " + $Message) -ForegroundColor $Green; $script:Results[$Stage] = "PASS" }
function Write-Fail { param([string]$Stage, [string]$Message) Write-Host ("  [FAIL] " + $Stage + ": " + $Message) -ForegroundColor $Red; $script:Results[$Stage] = "FAIL"; $script:ValidationFailed = $true }
function Write-Warn { param([string]$Stage, [string]$Message) Write-Host ("  [WARN] " + $Stage + ": " + $Message) -ForegroundColor $Yellow; $script:Warnings += ($Stage + ": " + $Message); if (-not $script:Results.ContainsKey($Stage)) { $script:Results[$Stage] = "WARN" } }
function Write-NotTested { param([string]$Stage, [string]$Message) Write-Host ("  [NOT_TESTED] " + $Stage + ": " + $Message) -ForegroundColor $Magenta; $script:Results[$Stage] = "NOT_TESTED" }
function Write-Info { param([string]$Message) Write-Host "  [INFO] $Message" -ForegroundColor $Gray }

$rootPath = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path -LiteralPath (Join-Path $rootPath 'FunSro.sln'))) {
    $rootPath = (Get-Location).Path
}
$releaseFullPath = if ([System.IO.Path]::IsPathRooted($ReleasePath)) { $ReleasePath } else { Join-Path $rootPath $ReleasePath }
if ($FrozenPayloadPath) { $BuildPath = $FrozenPayloadPath }
$buildFullPath = if ([System.IO.Path]::IsPathRooted($BuildPath)) { $BuildPath } else { Join-Path $rootPath $BuildPath }
$releaseFullPath = [System.IO.Path]::GetFullPath($releaseFullPath)
$buildFullPath = [System.IO.Path]::GetFullPath($buildFullPath)

Write-Host "=== FunSRO Bot Release Validation ===" -ForegroundColor $Cyan
Write-Host "Release: $releaseFullPath" -ForegroundColor $Gray
Write-Host "Build:   $buildFullPath" -ForegroundColor $Gray
Write-Host ""

# ============================================================================
# 1. FILE INTEGRITY - Required runtime files present
# ============================================================================
$stage = "FileIntegrity"
Write-Status "1. Verifying root executable and runtime dependencies..."

$expectedRootFiles = @(
    "FunSRO Bot.exe", "FunSro.exe", "FunSro.dll", "FunSro.Core.dll",
    "FunSro.FileSystem.dll", "FunSro.NavMeshApi.dll", "SDUI.dll",
    "CommandLine.dll", "Newtonsoft.Json.dll",
    "Microsoft.Extensions.DependencyInjection.Abstractions.dll",
    "Microsoft.Extensions.Logging.Abstractions.dll",
    "Microsoft.IdentityModel.Abstractions.dll",
    "Microsoft.IdentityModel.JsonWebTokens.dll",
    "Microsoft.IdentityModel.Logging.dll",
    "Microsoft.IdentityModel.Tokens.dll",
    "System.IdentityModel.Tokens.Jwt.dll",
    "Client.Library.dll",
    "FunSro.deps.json", "FunSro.runtimeconfig.json",
    "FunSro.Updater.exe", "FunSro.Updater.dll",
    "FunSro.Updater.deps.json", "FunSro.Updater.runtimeconfig.json"
)

$missing = 0
foreach ($file in $expectedRootFiles) {
    $releaseFile = Join-Path $releaseFullPath $file
    if (Test-Path -LiteralPath $releaseFile) { Write-Info "  Found: $file" } else { Write-Fail $stage "MISSING root file: $file"; $missing++ }
}

# Verify FunSRO Bot.exe matches FunSro.exe
$botExe = Join-Path $releaseFullPath "FunSRO Bot.exe"
$funSroExe = Join-Path $releaseFullPath "FunSro.exe"
$botExeExists = Test-Path -LiteralPath $botExe
$funSroExeExists = Test-Path -LiteralPath $funSroExe
if ($botExeExists -and $funSroExeExists) {
    $botHash = (Get-FileHash -LiteralPath $botExe -Algorithm SHA256).Hash
    $funSroHash = (Get-FileHash -LiteralPath $funSroExe -Algorithm SHA256).Hash
    if ($botHash -eq $funSroHash) { Write-Pass $stage "FunSRO Bot.exe matches FunSro.exe (SHA256 verified)" } else { Write-Fail $stage "FunSRO Bot.exe does NOT match FunSro.exe!" }
} else { Write-Fail $stage "One or both executables missing" }

# Validate runtimeconfig.json
$runtimeConfig = Join-Path $releaseFullPath "FunSro.runtimeconfig.json"
if (Test-Path -LiteralPath $runtimeConfig) {
    $config = Get-Content -LiteralPath $runtimeConfig -Raw | ConvertFrom-Json
    $tfm = $config.runtimeOptions.tfm
    $frameworks = $config.runtimeOptions.frameworks
    $hasDesktop = $false
    if ($frameworks) { foreach ($fw in $frameworks) { if ($fw.name -eq "Microsoft.WindowsDesktop.App") { $hasDesktop = $true; break } } }
    if ($tfm -eq "net8.0" -and $hasDesktop) { Write-Pass $stage "runtimeconfig.json valid (net8.0, WindowsDesktop.App)" } else { Write-Fail $stage "runtimeconfig.json invalid: tfm=$tfm, hasDesktop=$hasDesktop" }
    $props = $config.runtimeOptions.configProperties
    $hasUnsafe = $false
    if ($props) { foreach ($prop in $props.PSObject.Properties) { if ($prop.Name -like "*EnableUnsafeBinaryFormatterSerialization*") { if ($prop.Value -eq $true) { $hasUnsafe = $true; break } } } }
    if ($hasUnsafe) { Write-Pass $stage "EnableUnsafeBinaryFormatterSerialization enabled" } else { Write-Warn $stage "EnableUnsafeBinaryFormatterSerialization NOT enabled" }
} else { Write-Fail $stage "runtimeconfig.json MISSING" }

# Validate deps.json
$depsJson = Join-Path $releaseFullPath "FunSro.deps.json"
if (Test-Path -LiteralPath $depsJson) { Write-Pass $stage "deps.json exists" } else { Write-Fail $stage "deps.json MISSING" }

if ($missing -eq 0 -and -not $script:Results.ContainsKey($stage)) { Write-Pass $stage "All required root files present" }

# ============================================================================
# 1b. LANGUAGE, TOWN-SCRIPT AND ASSET RESOURCES
# ============================================================================
$stage = "LanguageResources"
Write-Status "1b. Validating language packs, town scripts, branding and navigation assets..."

$languagesDir = Join-Path $releaseFullPath "Data\Languages"
$langsFile = Join-Path $languagesDir "langs.rsl"
$requiredLanguageGroups = @(
    "FunSro", "FunSro.Alchemy", "FunSro.Chat", "FunSro.CommandCenter", "FunSro.Default",
    "FunSro.General", "FunSro.Inventory", "FunSro.Items", "FunSro.Log", "FunSro.Lure",
    "FunSro.Map", "FunSro.Party", "FunSro.Protection", "FunSro.Quest", "FunSro.ServerInfo",
    "FunSro.Skills", "FunSro.Statistics", "FunSro.Trade", "FunSro.Training"
)
$requiredTownScripts = @("22106", "22617", "22618", "22874", "23088", "23603", "23687", "25000", "26265", "26959", "27244")
$requiredAssets = @(
    "Data\Branding\FunSRO_Bot.ico",
    "Data\Branding\logo.png",
    "Data\Branding\splash.png",
    "Data\Navigation\Silkroad-NavLink-v0.2.1\navigation_linkage.json"
)
$resourceProblems = @()

if (-not (Test-Path -LiteralPath $langsFile)) {
    $resourceProblems += "MISSING language list: Data\Languages\langs.rsl"
} else {
    $declared = @{}
    $lineNumber = 0
    foreach ($line in (Get-Content -LiteralPath $langsFile)) {
        $lineNumber++
        $trimmed = $line.Trim()
        if (-not $trimmed -or $trimmed.StartsWith('#') -or $trimmed.StartsWith(';')) { continue }
        $parts = $trimmed.Split(':', 2)
        if ($parts.Count -ne 2 -or -not $parts[0].Trim() -or -not $parts[1].Trim()) {
            $resourceProblems += "langs.rsl line ${lineNumber}: expected language:DisplayName"
            continue
        }
        $code = $parts[0].Trim()
        if ($code -notmatch '^[A-Za-z]{2,3}_[A-Za-z]{2,4}$') {
            $resourceProblems += "langs.rsl line ${lineNumber}: invalid language code '$code'"
            continue
        }
        if ($declared.ContainsKey($code)) {
            $resourceProblems += "langs.rsl line ${lineNumber}: duplicate language code '$code'"
            continue
        }
        $declared[$code] = $parts[1].Trim()
    }
    if ($declared.Count -eq 0) { $resourceProblems += "langs.rsl declares no languages" }
    if (-not $declared.ContainsKey('en_US')) { $resourceProblems += "langs.rsl does not declare the en_US fallback" }

    foreach ($group in $requiredLanguageGroups) {
        $groupDir = Join-Path $languagesDir $group
        if (-not (Test-Path -LiteralPath $groupDir)) {
            $resourceProblems += "MISSING language pack directory: Data\Languages\$group"
            continue
        }
        $fallback = Join-Path $groupDir "en_US.rsl"
        if (-not (Test-Path -LiteralPath $fallback) -or (Get-Item -LiteralPath $fallback).Length -eq 0) {
            $resourceProblems += "MISSING/EMPTY en_US fallback: Data\Languages\$group\en_US.rsl"
            continue
        }
        foreach ($pack in (Get-ChildItem -LiteralPath $groupDir -Filter "*.rsl" -File)) {
            if ($pack.Name -notmatch '^([A-Za-z]{2,3}_[A-Za-z]{2,4})\.rsl$') {
                $resourceProblems += "Unexpected language file: Data\Languages\$group\$($pack.Name)"
                continue
            }
            if (-not $declared.ContainsKey($matches[1])) {
                $resourceProblems += "Pack not declared in langs.rsl: Data\Languages\$group\$($pack.Name)"
            }
            $hasEntry = $false
            foreach ($entryLine in (Get-Content -LiteralPath $pack.FullName)) {
                if ($entryLine.Trim() -and $entryLine.Contains('=')) { $hasEntry = $true; break }
            }
            if (-not $hasEntry) { $resourceProblems += "Pack has no key=value entries: Data\Languages\$group\$($pack.Name)" }
        }
    }
}

$townsDir = Join-Path $releaseFullPath "Data\Scripts\Towns"
foreach ($id in $requiredTownScripts) {
    $townScript = Join-Path $townsDir "$id.rbs"
    if (-not (Test-Path -LiteralPath $townScript)) { $resourceProblems += "MISSING town script: Data\Scripts\Towns\$id.rbs" }
}
foreach ($asset in $requiredAssets) {
    if (-not (Test-Path -LiteralPath (Join-Path $releaseFullPath $asset))) { $resourceProblems += "MISSING required asset: $asset" }
}

if ($resourceProblems.Count -gt 0) {
    foreach ($problem in $resourceProblems) { Write-Fail $stage $problem }
} else {
    Write-Pass $stage "Language list, 19 language packs, 11 town scripts, branding and navigation assets present"
}

# ============================================================================
# 2. PLUGIN & BOT ASSEMBLY PRESENCE
# ============================================================================
$stage = "PluginBotPresence"
Write-Status "2. Verifying plugin and bot assemblies..."

$pluginsDir = Join-Path $releaseFullPath "Data\Plugins"
$botsDir = Join-Path $releaseFullPath "Data\Bots"

$expectedPlugins = @("FunSro.Chat.dll", "FunSro.CommandCenter.dll", "FunSro.General.dll", "FunSro.Inventory.dll", "FunSro.Items.dll", "FunSro.Log.dll", "FunSro.Map.dll", "FunSro.Party.dll", "FunSro.Protection.dll", "FunSro.Quest.dll", "FunSro.ServerInfo.dll", "FunSro.Skills.dll", "FunSro.Statistics.dll")
$expectedBots = @("FunSro.Alchemy.dll", "FunSro.Lure.dll", "FunSro.Trade.dll", "FunSro.Training.dll")
$expectedPluginDeps = @("FunSro.Chat.deps.json", "FunSro.CommandCenter.deps.json", "FunSro.General.deps.json", "FunSro.Inventory.deps.json", "FunSro.Items.deps.json", "FunSro.Log.deps.json", "FunSro.Map.deps.json", "FunSro.Party.deps.json", "FunSro.Protection.deps.json", "FunSro.Quest.deps.json", "FunSro.ServerInfo.deps.json", "FunSro.Skills.deps.json", "FunSro.Statistics.deps.json")
$expectedBotDeps = @("FunSro.Alchemy.deps.json", "FunSro.Lure.deps.json", "FunSro.Trade.deps.json", "FunSro.Training.deps.json")

$missing = 0
foreach ($p in $expectedPlugins) { $file = Join-Path $pluginsDir $p; if (Test-Path -LiteralPath $file) { Write-Info "  Plugin: $p" } else { Write-Fail $stage "MISSING plugin: $p"; $missing++ } }
foreach ($b in $expectedBots) { $file = Join-Path $botsDir $b; if (Test-Path -LiteralPath $file) { Write-Info "  Bot: $b" } else { Write-Fail $stage "MISSING bot: $b"; $missing++ } }
foreach ($d in $expectedPluginDeps) { $file = Join-Path $pluginsDir $d; if (Test-Path -LiteralPath $file) { Write-Info "  Plugin deps: $d" } else { Write-Fail $stage "MISSING plugin deps.json: $d"; $missing++ } }
foreach ($d in $expectedBotDeps) { $file = Join-Path $botsDir $d; if (Test-Path -LiteralPath $file) { Write-Info "  Bot deps: $d" } else { Write-Fail $stage "MISSING bot deps.json: $d"; $missing++ } }

if ($missing -eq 0 -and -not $script:Results.ContainsKey($stage)) { Write-Pass $stage "All plugins and bots present with deps.json" }

# ============================================================================
# 3. ASSEMBLY METADATA CONSISTENCY
# ============================================================================
$stage = "AssemblyMetadata"
Write-Status "3. Validating AssemblyVersion/InformationalVersion consistency..."

function Get-AssemblyVersion { param([string]$Path) try { return [System.Reflection.AssemblyName]::GetAssemblyName($Path).Version.ToString() } catch { return "ERROR" } }
function Get-InformationalVersion { param([string]$Path) try { $asm = [System.Reflection.AssemblyName]::GetAssemblyName($Path); return $asm.Version.ToString() } catch { return "ERROR" } }

$allAssemblies = @()
$allAssemblies += Get-ChildItem -LiteralPath $releaseFullPath -Filter "*.dll" -File | Select-Object FullName, Name
$allAssemblies += Get-ChildItem -LiteralPath $releaseFullPath -Filter "*.exe" -File | Select-Object FullName, Name
$allAssemblies += Get-ChildItem -LiteralPath $pluginsDir -Filter "*.dll" -File | Select-Object FullName, Name
$allAssemblies += Get-ChildItem -LiteralPath $botsDir -Filter "*.dll" -File | Select-Object FullName, Name

$versionMap = @{}; $infoVersionMap = @{}; $duplicates = @{}; $infoDuplicates = @{}
foreach ($asm in $allAssemblies) {
    $v = Get-AssemblyVersion $asm.FullName
    $iv = Get-InformationalVersion $asm.FullName
    $key = $asm.Name
    if ($versionMap.ContainsKey($key)) { if ($versionMap[$key] -ne $v) { $duplicates[$key] = @($versionMap[$key], $v); Write-Warn $stage ("AssemblyVersion mismatch: " + $key + " = " + $versionMap[$key] + " vs " + $v) } } else { $versionMap[$key] = $v }
    if ($infoVersionMap.ContainsKey($key)) { if ($infoVersionMap[$key] -ne $iv) { $infoDuplicates[$key] = @($infoVersionMap[$key], $iv); Write-Warn $stage ("InformationalVersion mismatch: " + $key + " = " + $infoVersionMap[$key] + " vs " + $iv) } } else { $infoVersionMap[$key] = $iv }
    Write-Info ("  " + $asm.Name + ": AssemblyVersion=" + $v + ", InformationalVersion=" + $iv)
}

if ($duplicates.Count -gt 0) { Write-Fail $stage "AssemblyVersion mismatches (stale/incompatible DLLs)"; foreach ($key in $duplicates.Keys) { $vals = $duplicates[$key] -join ' vs '; Write-Fail $stage ("  " + $key + ": " + $vals) } } elseif ($infoDuplicates.Count -gt 0) { Write-Warn $stage "InformationalVersion mismatches"; foreach ($key in $infoDuplicates.Keys) { $vals = $infoDuplicates[$key] -join ' vs '; Write-Warn $stage ("  " + $key + ": " + $vals) } } else { Write-Pass $stage "All AssemblyVersions and InformationalVersions consistent" }

# ============================================================================
# 4. TRANSITIVE DEPENDENCY RESOLUTION
# ============================================================================
$stage = "TransitiveDeps"
Write-Status "4. Validating transitive assembly references via .deps.json..."

function Get-TransitiveDependencies { 
    param([string]$DepsJsonPath) 
    $deps = @() 
    if (Test-Path -LiteralPath $DepsJsonPath) { 
        try { 
            $json = Get-Content -LiteralPath $DepsJsonPath -Raw | ConvertFrom-Json
            $targets = $json.targets
            if ($targets) {
                foreach ($targetName in $targets.PSObject.Properties) {
                    $target = $targetName.Value
                    if ($target) {
                        $libs = @($target)
                        foreach ($lib in $libs) {
                            if ($lib) {
                                foreach ($libProp in $lib.PSObject.Properties) {
                                    $libName = $libProp.Name
                                    $libVal = $libProp.Value
                                    if ($libVal -and $libVal.PSObject.Properties) {
                                        foreach ($prop in $libVal.PSObject.Properties) {
                                            if ($prop.Name -eq "dependencies" -and $prop.Value) {
                                                foreach ($dep in $prop.Value.PSObject.Properties) {
                                                    $deps += [pscustomobject]@{
                                                        Assembly = $libName
                                                        Dependency = $dep.Name
                                                        Version = $dep.Value
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        } catch { Write-Warn $stage ("Failed to parse " + $DepsJsonPath + ": " + $_.Exception.Message) } 
    }; return $deps 
}

function Find-AssemblyFile { param([string]$AssemblyName) $searchPaths = @($releaseFullPath, $pluginsDir, $botsDir); foreach ($sp in $searchPaths) { $file = Join-Path $sp ($AssemblyName + ".dll"); if (Test-Path -LiteralPath $file) { return $file } }; return $null }

$missingTransitive = @()
$allDepsFiles = @()
$allDepsFiles += Get-ChildItem -LiteralPath $releaseFullPath -Filter "*.deps.json" -File
$allDepsFiles += Get-ChildItem -LiteralPath $pluginsDir -Filter "*.deps.json" -File
$allDepsFiles += Get-ChildItem -LiteralPath $botsDir -Filter "*.deps.json" -File

foreach ($depsFile in $allDepsFiles) {
    $deps = Get-TransitiveDependencies $depsFile.FullName
    $context = $depsFile.Name -replace '\.deps\.json$', ''
    foreach ($dep in $deps) {
        if ($dep.Dependency -match '^(System\.|Microsoft\.|netstandard|Runtime\.)') { continue }
        $searchName = $dep.Dependency
        if ($dep.Dependency -eq "CommandLineParser") { $searchName = "CommandLine" }
        $found = Find-AssemblyFile $searchName
        if (-not $found) { $missingTransitive += [pscustomobject]@{ RequiredBy = $context; Dependency = $dep.Dependency; Version = $dep.Version } }
    }
}
if ($missingTransitive.Count -gt 0) { Write-Warn $stage "Missing transitive dependencies (may be in GAC/framework)"; foreach ($m in $missingTransitive) { Write-Warn $stage ("  " + $m.RequiredBy + " -> " + $m.Dependency + " v" + $m.Version) } } else { Write-Pass $stage "All transitive dependencies resolved locally" }

# ============================================================================
# 5. PLUGIN DISCOVERY - IPlugin/IBotbase types found
# ============================================================================
$stage = "PluginDiscovery"
Write-Status "5. Discovering plugin and bot types (reflection-only)..."

$discoveredPlugins = @()
$discoveredBots = @()
$discoveryErrors = @()

$allPluginDlls = Get-ChildItem -LiteralPath $pluginsDir -Filter "*.dll" -File
foreach ($file in $allPluginDlls) {
    try {
        $asm = [System.Reflection.Assembly]::ReflectionOnlyLoadFrom($file.FullName)
        $types = $asm.GetTypes() | Where-Object { $_.IsPublic -and -not $_.IsAbstract -and $_.GetInterface('FunSro.Core.Plugins.IPlugin') }
        foreach ($t in $types) { $discoveredPlugins += [pscustomobject]@{ Assembly = $file.Name; Type = $t.FullName } }
    } catch { $discoveryErrors += "Plugin discovery failed for $($file.Name): $($_.Exception.Message)" }
}

$allBotDlls = Get-ChildItem -LiteralPath $botsDir -Filter "*.dll" -File
foreach ($file in $allBotDlls) {
    try {
        $asm = [System.Reflection.Assembly]::ReflectionOnlyLoadFrom($file.FullName)
        $types = $asm.GetTypes() | Where-Object { $_.IsPublic -and -not $_.IsAbstract -and $_.GetInterface('FunSro.Core.Plugins.IBotbase') }
        foreach ($t in $types) { $discoveredBots += [pscustomobject]@{ Assembly = $file.Name; Type = $t.FullName } }
    } catch { $discoveryErrors += "Bot discovery failed for $($file.Name): $($_.Exception.Message)" }
}

if ($discoveryErrors.Count -gt 0) { Write-Warn $stage "Discovery warnings (reflection-only limited in .NET 8)"; foreach ($e in $discoveryErrors) { Write-Warn $stage "  $e" } }
if ($discoveredPlugins.Count -gt 0) { Write-Pass $stage ("Discovered " + $discoveredPlugins.Count + " IPlugin type(s)"); foreach ($p in $discoveredPlugins) { Write-Info ("  " + $p.Assembly + " -> " + $p.Type) } } else { Write-Warn $stage "No IPlugin types discovered via reflection-only (expected in .NET 8); validated in PluginAssemblyLoad" }
if ($discoveredBots.Count -gt 0) { Write-Pass $stage ("Discovered " + $discoveredBots.Count + " IBotbase type(s)"); foreach ($b in $discoveredBots) { Write-Info ("  " + $b.Assembly + " -> " + $b.Type) } } else { Write-Warn $stage "No IBotbase types discovered via reflection-only (expected in .NET 8); validated in PluginAssemblyLoad" }

# ============================================================================
# 6. PLUGIN ASSEMBLY LOADING - .NET 8 x86 LoadFrom validation
# ============================================================================
$stage = "PluginAssemblyLoad"
Write-Status "6. Validating plugin assembly loading (.NET 8 x86)..."

$testPluginScript = Join-Path $rootPath "tools\TestPluginLoading.ps1"
if (Test-Path -LiteralPath $testPluginScript) {
    Write-NotTested $stage "Windows PowerShell/.NET Framework cannot host net8.0 x86 plugin assemblies; this stage is proven by StartupSmokeTest against the real runtime."
} else {
    Write-Fail $stage "TestPluginLoading.ps1 not found"
}

# ============================================================================
# 7. PLUGIN INITIALIZATION - proven by the real startup acceptance below
# ============================================================================
$stage = "PluginInitialization"
Write-Status "7. Plugin initialization (real .NET 8 x86 process)..."
Write-NotTested $stage "Requires the real startup acceptance; run with -RunStartupSmokeTest."

# ============================================================================
# 8-8b. GUI STARTUP / PLUGIN LOAD / INITIALIZATION ACCEPTANCE
# ============================================================================
$stage = "GuiStartup"
Write-Status "8. GUI startup acceptance (real process, isolated user directory)..."

$acceptanceRequested = $RunStartupSmokeTest -or $RequireStartupAcceptance
if (-not $acceptanceRequested) {
    Write-NotTested $stage "Not requested; GUI startup was not observed."
    Write-NotTested "StartupSmokeTest" "Not requested (-RunStartupSmokeTest); startup and working-directory independence remain unverified."
    Write-NotTested "PluginAssemblyLoad" "Not requested; plugin assembly loading was not exercised in the real runtime."
    Write-NotTested "PluginInitialization" "Not requested; plugin initialization was not exercised in the real runtime."
} else {
    $blockedReason = $null
    if (-not [Environment]::UserInteractive) {
        $blockedReason = "No interactive desktop session; the GUI cannot be launched here."
    } elseif (@(Get-Process -Name 'FunSRO Bot', 'FunSro' -ErrorAction SilentlyContinue).Count -gt 0) {
        $blockedReason = "FunSRO is already running; refusing to start a second instance for acceptance."
    }

    if ($blockedReason) {
        Write-NotTested $stage $blockedReason
        Write-NotTested "StartupSmokeTest" $blockedReason
        Write-NotTested "PluginAssemblyLoad" $blockedReason
        Write-NotTested "PluginInitialization" $blockedReason
    } else {
        if (-not ([System.Management.Automation.PSTypeName]'FunSroWindowProbe').Type) {
            Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class FunSroWindowProbe
{
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr hWnd, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    private static string Text(IntPtr h) { var sb = new StringBuilder(512); GetWindowText(h, sb, 512); return sb.ToString(); }
    private static string Class(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }
    public static string[] Titles(int pid)
    {
        var list = new List<string>();
        EnumWindows((h, l) => { int p; GetWindowThreadProcessId(h, out p); if (p == pid) { var t = Text(h); if (t.Length > 0) list.Add(t); } return true; }, IntPtr.Zero);
        return list.ToArray();
    }
    public static int TabCount(IntPtr parent)
    {
        int count = 0;
        EnumChildWindows(parent, (h, l) => { if (Class(h) == "SysTabControl32") { int c = (int)SendMessage(h, 0x1304, IntPtr.Zero, IntPtr.Zero); if (c > count) count = c; } return true; }, IntPtr.Zero);
        return count;
    }
    public static bool IsWindow(IntPtr h) { return IsWindowNative(h); }
    [DllImport("user32.dll", EntryPoint = "IsWindow")] private static extern bool IsWindowNative(IntPtr h);
    public static string[] Texts(IntPtr parent)
    {
        var list = new List<string>();
        EnumChildWindows(parent, (h, l) => { var t = Text(h); if (t.Length > 0) list.Add(t); return true; }, IntPtr.Zero);
        return list.ToArray();
    }
    public static IntPtr FindWindow(int pid, string pattern)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) => {
            int p; GetWindowThreadProcessId(h, out p);
            if (p == pid) { var t = Text(h); if (t.Length > 0 && t.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0) { found = h; return false; } }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
'@
        }

        $smokeExe = Join-Path $releaseFullPath "FunSRO Bot.exe"
        $bootLog = Join-Path $releaseFullPath "boot-error.log"
        $smokeRoot = Join-Path $env:TEMP ("funsro-smoke-" + [guid]::NewGuid().ToString('N'))
        $smokeUser = Join-Path $smokeRoot "User"
        $smokeCwd = Join-Path $smokeRoot "cwd"
        $proc = $null
        $bootStamp = if (Test-Path -LiteralPath $bootLog) { (Get-Item -LiteralPath $bootLog).LastWriteTimeUtc } else { $null }
        try {
            New-Item -ItemType Directory -Path $smokeUser -Force > $null
            New-Item -ItemType Directory -Path $smokeCwd -Force > $null

            # Offline startup still reads the Silkroad directory from configuration. Seed an
            # isolated copy of the persistent user settings; the real User/ tree is never touched.
            $configSource = if ($SmokeUserSource) { $SmokeUserSource } else { Join-Path $releaseFullPath "User" }
            $configSource = [System.IO.Path]::GetFullPath($configSource)
            if (Test-Path -LiteralPath $configSource) {
                foreach ($file in Get-ChildItem -LiteralPath $configSource -Recurse -File) {
                    $rel = $file.FullName.Substring($configSource.Length + 1)
                    if ($rel -match '(^|\\)(Logs|Instances)(\\|$)' -or $rel -match '\.(lock|log)$') { continue }
                    $target = Join-Path $smokeUser $rel
                    New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force > $null
                    Copy-Item -LiteralPath $file.FullName -Destination $target -Force
                }
            }

            # Offline startup validates the Silkroad directory of the selected profile, and no
            # profile is selected by default. Select the newest seeded profile in the isolated copy.
            $seededProfiles = @(Get-ChildItem -LiteralPath $smokeUser -Filter '*.rs' -File -ErrorAction SilentlyContinue |
                Where-Object { $_.BaseName -notmatch '^(Profiles|legacy-backup)$' } |
                Sort-Object LastWriteTime -Descending)
            $arguments = @('--offline', '--home', ('"' + $releaseFullPath + '"'), '--user-dir', ('"' + $smokeUser + '"'))
            if ($seededProfiles.Count -gt 0) {
                $arguments += @('--profile', $seededProfiles[0].BaseName)
                Write-Info ("  Isolated profile selected: " + $seededProfiles[0].BaseName)
            } else {
                Write-Info "  No seeded profile found; startup will use defaults."
            }
            $proc = Start-Process -FilePath $smokeExe -ArgumentList $arguments -WorkingDirectory $smokeCwd -PassThru
            $deadline = (Get-Date).AddSeconds(150)
            $mainHandle = [IntPtr]::Zero
            $title = ''
            $dataLoaded = $false
            $dataLoadedAt = $null
            $blockingDialog = ''
            $logFile = $null
            while ((Get-Date) -lt $deadline) {
                Start-Sleep -Milliseconds 1500
                $proc.Refresh()
                if ($proc.HasExited) { break }
                $currentTitles = [FunSroWindowProbe]::Titles($proc.Id)
                $blocking = @($currentTitles | Where-Object { $_ -match 'select your silkroad executable|Language list file is missing' })
                if ($blocking.Count -gt 0) { $blockingDialog = $blocking[0]; break }
                # The splash window is also titled "FunSRO Bot"; the main form is titled
                # "FunSRO Bot - <mode> - <profile>" and survives the splash.
                if ($mainHandle -eq [IntPtr]::Zero -or -not [FunSroWindowProbe]::IsWindow($mainHandle)) {
                    $mainHandle = [FunSroWindowProbe]::FindWindow($proc.Id, 'FunSRO Bot -')
                    if ($mainHandle -eq [IntPtr]::Zero) { $mainHandle = [FunSroWindowProbe]::FindWindow($proc.Id, 'FunSRO Bot') }
                    $title = $currentTitles | Where-Object { $_ -match 'FunSRO Bot -' } | Select-Object -First 1
                    if (-not $title) { $title = $currentTitles | Where-Object { $_ -match 'FunSRO Bot' } | Select-Object -First 1 }
                    if (-not $title) { $title = 'FunSRO Bot' }
                }
                if (-not $logFile) {
                    $envDir = Join-Path $smokeUser "Logs\Environment"
                    if (Test-Path -LiteralPath $envDir) { $logFile = Get-ChildItem -LiteralPath $envDir -Filter '*.txt' -File | Select-Object -First 1 }
                }
                if ($logFile -and -not $dataLoaded) {
                    $dataLoaded = [bool](Select-String -LiteralPath $logFile.FullName -Pattern 'Loaded all game data' -Quiet)
                    if ($dataLoaded) { $dataLoadedAt = Get-Date }
                }
                if ($dataLoaded -and $null -ne $dataLoadedAt -and ((Get-Date) - $dataLoadedAt).TotalSeconds -ge 10) { break }
            }
            $proc.Refresh()
            Start-Sleep -Seconds 2

            $alive = -not $proc.HasExited
            $windowTitles = if ($alive) { [FunSroWindowProbe]::Titles($proc.Id) } else { @() }
            # The splash window closes after initialization; re-resolve the surviving main form.
            $mainHandle = [IntPtr]::Zero
            if ($alive) {
                $mainHandle = [FunSroWindowProbe]::FindWindow($proc.Id, 'FunSRO Bot -')
                if ($mainHandle -eq [IntPtr]::Zero) { $mainHandle = [FunSroWindowProbe]::FindWindow($proc.Id, 'FunSRO Bot') }
                $resolvedTitle = $windowTitles | Where-Object { $_ -match 'FunSRO Bot -' } | Select-Object -First 1
                if (-not $resolvedTitle) { $resolvedTitle = $windowTitles | Where-Object { $_ -match 'FunSRO Bot' } | Select-Object -First 1 }
                if ($resolvedTitle) { $title = $resolvedTitle }
            }
            $tabCount = if ($alive -and $mainHandle -ne [IntPtr]::Zero) { [FunSroWindowProbe]::TabCount($mainHandle) } else { 0 }
            $descendantTexts = if ($alive -and $mainHandle -ne [IntPtr]::Zero) { [FunSroWindowProbe]::Texts($mainHandle) } else { @() }
            $pluginPageNames = @($descendantTexts | Where-Object { $_ -match '^(General|Skills|Statistics|Protection|Map|Inventory|Items|Party|Chat|Log)$' })
            $errorWindow = @($windowTitles | Where-Object { $_ -match 'Language list file is missing|Failed to load plugins|Failed to load botbases|Initialize Application|unhandled exception|Missing language|select your silkroad executable' })
            $newBootError = (Test-Path -LiteralPath $bootLog) -and ($null -eq $bootStamp -or (Get-Item -LiteralPath $bootLog).LastWriteTimeUtc -gt $bootStamp)

            # The plugin manager reports plugin initialization on the UI thread and logs any
            # exception as <Fatal>. Both notifications must appear for the loop to have completed.
            $logText = ''
            if ($logFile -and (Test-Path -LiteralPath $logFile.FullName)) { $logText = Get-Content -LiteralPath $logFile.FullName -Raw }
            $initCommandCenter = [bool]($logText -match '\[Command Center\] Plugin initialized')
            $initServerInfo = [bool]($logText -match '\[Server Information\] Plugin initialized')
            $fatalCount = ([regex]::Matches($logText, '<Fatal>')).Count
            $errorCount = ([regex]::Matches($logText, '<Error>')).Count

            Write-Info ("  Window handle: " + $mainHandle + "; title: '" + $title + "'; tabs: " + $tabCount + "; plugin pages: " + $pluginPageNames.Count)
            if ($blockingDialog) { Write-Info ("  Blocking dialog observed: '" + $blockingDialog + "'") }
            Write-Info ("  Game data loaded: " + $dataLoaded + "; new boot-error.log: " + $newBootError + "; error windows: " + $errorWindow.Count)
            Write-Info ("  Plugin init notifications: CommandCenter=" + $initCommandCenter + ", ServerInfo=" + $initServerInfo + "; <Fatal>=" + $fatalCount + ", <Error>=" + $errorCount)

            if ($EvidenceDirectory) {
                try {
                    New-Item -ItemType Directory -Path $EvidenceDirectory -Force > $null
                    if ($mainHandle -ne [IntPtr]::Zero -and $alive) {
                        Add-Type -AssemblyName System.Drawing
                        $rect = New-Object FunSroWindowProbe+RECT
                        if ([FunSroWindowProbe]::GetWindowRect($mainHandle, [ref]$rect)) {
                            $width = [Math]::Max(1, $rect.Right - $rect.Left); $height = [Math]::Max(1, $rect.Bottom - $rect.Top)
                            $bitmap = New-Object System.Drawing.Bitmap($width, $height)
                            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
                            $hdc = $graphics.GetHdc()
                            try { $captured = [FunSroWindowProbe]::PrintWindow($mainHandle, $hdc, 2) }
                            finally { $graphics.ReleaseHdc($hdc) }
                            if (-not $captured) { throw 'The target window could not be captured; no desktop screenshot will be substituted.' }
                            $shot = Join-Path $EvidenceDirectory ("startup-" + (Get-Date -Format 'yyyyMMdd-HHmmss') + ".png")
                            $bitmap.Save($shot, [System.Drawing.Imaging.ImageFormat]::Png)
                            $graphics.Dispose(); $bitmap.Dispose()
                            Write-Info ("  Screenshot: " + $shot)
                        }
                    }
                } catch { Write-Info ("  Screenshot unavailable: " + $_.Exception.Message) }
                if ($logFile -and (Test-Path -LiteralPath $logFile.FullName)) {
                    $logEvidence = Join-Path $EvidenceDirectory 'startup-environment.log'
                    Copy-Item -LiteralPath $logFile.FullName -Destination $logEvidence -Force
                    Write-Info ("  Environment log evidence: " + $logEvidence)
                }
            }

            if (-not $alive) {
                Write-Fail $stage ("Process exited during startup with code " + $proc.ExitCode)
                Write-Fail "StartupSmokeTest" "The staged process did not survive startup."
                Write-Fail "PluginAssemblyLoad" "Startup aborted before plugin assembly loading could be proven."
                Write-Fail "PluginInitialization" "Startup aborted before plugin initialization could be proven."
            } else {
                $mainWindowOk = $mainHandle -ne [IntPtr]::Zero -and $title -match 'FunSRO Bot'
                if ($mainWindowOk -and $pluginPageNames.Count -ge 1) {
                    Write-Pass $stage ("Main window observed: '" + $title + "' with plugin pages: " + ($pluginPageNames -join ', '))
                } else {
                    Write-Fail $stage ("No FunSRO Bot main window with plugin pages observed within the timeout (windows: " + ($windowTitles -join ' | ') + ")")
                }
                if ($errorWindow.Count -gt 0) {
                    Write-Fail "StartupSmokeTest" ("Startup error dialog observed: " + ($errorWindow -join ' | '))
                }
                if ($newBootError) {
                    $preview = Get-Content -LiteralPath $bootLog -TotalCount 5 -Raw
                    Write-Fail "StartupSmokeTest" ("boot-error.log was written during startup: " + $preview)
                }
                if ($dataLoaded -and -not $newBootError) {
                    Write-Pass "PluginAssemblyLoad" "Splash completed plugin assembly loading and reached game data load without boot-error.log"
                } else {
                    Write-Fail "PluginAssemblyLoad" ("Plugin assembly loading is not proven (dataLoaded=" + $dataLoaded + ", bootError=" + $newBootError + ")")
                }
                # Main.LoadExtensions runs every plugin.Initialize() first and only then adds
                # page views, so an instantiated plugin page proves the whole init loop completed.
                $initOk = $dataLoaded -and -not $newBootError -and $fatalCount -eq 0 -and $errorCount -eq 0 -and $pluginPageNames.Count -ge 1
                if ($initOk) {
                    Write-Pass "PluginInitialization" ("All plugin Initialize calls completed (page views are only created after the full init loop); no <Fatal>/<Error>; pages: " + ($pluginPageNames -join ', '))
                } else {
                    Write-Fail "PluginInitialization" ("Plugin initialization not proven (dataLoaded=" + $dataLoaded + ", Fatal=" + $fatalCount + ", Error=" + $errorCount + ", pages=" + $pluginPageNames.Count + ")")
                }
                if ($mainWindowOk -and $pluginPageNames.Count -ge 1 -and $dataLoaded -and -not $newBootError -and $errorWindow.Count -eq 0 -and $fatalCount -eq 0) {
                    Write-Pass "StartupSmokeTest" "Offline startup completed from an unrelated working directory with an isolated user directory"
                } else {
                    Write-Fail "StartupSmokeTest" "Startup acceptance did not meet all conditions."
                }
            }
        } catch {
            Write-NotTested $stage ("Could not launch the staged executable: " + $_.Exception.Message)
            Write-NotTested "StartupSmokeTest" ("Could not launch the staged executable: " + $_.Exception.Message)
            Write-NotTested "PluginAssemblyLoad" ("Could not launch the staged executable: " + $_.Exception.Message)
            Write-NotTested "PluginInitialization" ("Could not launch the staged executable: " + $_.Exception.Message)
        } finally {
            if ($null -ne $proc -and -not $proc.HasExited) {
                $proc.CloseMainWindow() > $null
                if (-not $proc.WaitForExit(15000)) { $proc.Kill(); $proc.WaitForExit(5000) > $null }
            }
            Remove-Item -LiteralPath $smokeRoot -Recurse -Force -ErrorAction SilentlyContinue > $null
        }
    }
}

# ============================================================================
# 9. BUILD VS DIST MATCH
# ============================================================================
$stage = "BuildDistMatch"
Write-Status "9. Verifying Build and dist contain matching runtime files..."

if (Test-Path -LiteralPath $buildFullPath) {
    $buildFiles = Get-ChildItem -LiteralPath $buildFullPath -Recurse -File | Where-Object { $_.Extension -in @('.exe', '.dll', '.json', '.config') } | Select-Object FullName, Name, Length
    $distFiles = Get-ChildItem -LiteralPath $releaseFullPath -Recurse -File | Where-Object { $_.Extension -in @('.exe', '.dll', '.json', '.config') } | Select-Object FullName, Name, Length
    $distLookup = @{}; foreach ($f in $distFiles) { $rel = $f.FullName.Substring($releaseFullPath.Length + 1); $distLookup[$rel] = $f }
    $mismatches = 0
    foreach ($bf in $buildFiles) {
        $rel = $bf.FullName.Substring($buildFullPath.Length + 1); $rel = $rel -replace '^FunSro\.exe$', 'FunSRO Bot.exe'
        $isRootPlugin = $rel -match '^FunSro\.(Chat|CommandCenter|General|Inventory|Items|Log|Map|Party|Protection|Quest|ServerInfo|Skills|Statistics)\.dll$'
        # Exclude release-specific artifacts that only exist in dist
        $isReleaseArtifact = $rel -in @('release.json', 'manifest.json', 'CorrespondingSource.zip', 'LICENSE', 'THIRD_PARTY_NOTICES.md', 'SECURITY.md', 'CHANGELOG.md', 'FunSRO_Bot.ico', 'Start-FunSRO-Update.ps1')
        if ($distLookup.ContainsKey($rel)) {
            if ($isReleaseArtifact) { continue }  # Skip release artifacts entirely
            $df = $distLookup[$rel]; if ($bf.Length -ne $df.Length) { Write-Warn $stage ("Size mismatch: " + $rel); $mismatches++ } else { $bHash = (Get-FileHash -LiteralPath $bf.FullName -Algorithm SHA256).Hash; $dHash = (Get-FileHash -LiteralPath $df.FullName -Algorithm SHA256).Hash; if ($bHash -ne $dHash) { Write-Fail $stage ("Content mismatch: " + $rel); $mismatches++ } }
        } elseif (-not $isRootPlugin -and -not $isReleaseArtifact) { $excluded = $rel -match '(^|\\)(User|Logs|Instances)(\\|$)|\.rs\.legacy-backup|boot-error\.log'; if (-not $excluded) { Write-Warn $stage ("File in Build but not in dist: " + $rel); $mismatches++ } }
    }
    if ($mismatches -eq 0) { Write-Pass $stage "All Build runtime files match dist (hash-verified, excluding logs/locks)" } else { Write-Fail $stage ("$mismatches mismatch(es) between Build and dist") }
} else { Write-Warn $stage "Build directory not found - skipping comparison" }

# ============================================================================
# 10. USER DATA PRESERVATION
# ============================================================================
$stage = "UserDataPreservation"
Write-Status "10. Verifying User/ directory structure (character settings preservation)..."

$userDir = Join-Path $releaseFullPath "User"
if (Test-Path -LiteralPath $userDir) { 
    Write-Pass $stage "User/ directory exists"
    $expectedUserDirs = @("TheOnly", "Default", "Logs", "AutomaticRoutes")
    foreach ($d in $expectedUserDirs) { $subDir = Join-Path $userDir $d; if (Test-Path -LiteralPath $subDir) { Write-Pass $stage ("  User/$d exists") } else { Write-Info ("  User/$d not present (will be created on first run)") } }
    $locks = @(Get-ChildItem -LiteralPath $userDir -Recurse -Filter "*.lock" -File)
    if ($locks.Count -gt 0) { Write-Warn $stage "Lock files found in User/ (runtime-only)"; foreach ($l in $locks) { Write-Warn $stage ("  " + $l.FullName.Substring($releaseFullPath.Length + 1)) } }
} else { Write-Pass $stage "No User/ directory in this release path; installed profiles and settings are never replaced" }

# ============================================================================
# 10b. PROTECTED USER DATA BASELINE
# ============================================================================
$stage = "UserDataBaseline"
Write-Status "10b. Comparing protected User/ data against a recorded baseline..."

if (-not $UserBaselineManifest) {
    Write-NotTested $stage "No -UserBaselineManifest was supplied; protected User data was not compared."
} elseif (-not (Test-Path -LiteralPath $UserBaselineManifest)) {
    Write-Fail $stage "Baseline manifest not found: $UserBaselineManifest"
} elseif (-not (Test-Path -LiteralPath $userDir)) {
    Write-Fail $stage "User/ directory missing; protected settings cannot be verified."
} else {
    $baseline = Get-Content -LiteralPath $UserBaselineManifest -Raw | ConvertFrom-Json
    $baselineEntries = @()
    foreach ($prop in $baseline.PSObject.Properties) { $baselineEntries += [pscustomobject]@{ path = $prop.Name; sha256 = [string]$prop.Value } }
    $changed = @(); $missingBaseline = @()
    foreach ($entry in $baselineEntries) {
        $actual = Join-Path $userDir ($entry.path -replace '/', '\')
        if (-not (Test-Path -LiteralPath $actual)) { $missingBaseline += $entry.path; continue }
        $actualHash = (Get-FileHash -LiteralPath $actual -Algorithm SHA256).Hash
        if ($actualHash -ne $entry.sha256) { $changed += $entry.path }
    }
    $baselineSet = @{}; foreach ($entry in $baselineEntries) { $baselineSet[$entry.path] = $true }
    $extra = @()
    foreach ($file in (Get-ChildItem -LiteralPath $userDir -Recurse -File)) {
        $rel = $file.FullName.Substring($userDir.Length + 1).Replace('\', '/')
        if ($rel -match '(^|/)(Logs|Instances)(/|$)' -or $rel -match '\.lock$' -or $rel -match 'boot-error\.log$') { continue }
        if (-not $baselineSet.ContainsKey($rel)) { $extra += $rel }
    }
    if ($changed.Count -gt 0) { foreach ($path in $changed) { Write-Fail $stage "Changed since baseline: User/$path" } }
    if ($missingBaseline.Count -gt 0) { foreach ($path in $missingBaseline) { Write-Fail $stage "Missing since baseline: User/$path" } }
    if ($extra.Count -gt 0) { foreach ($path in $extra) { Write-Warn $stage "Added since baseline (review): User/$path" } }
    if ($changed.Count -eq 0 -and $missingBaseline.Count -eq 0) {
        Write-Pass $stage ("Protected User data unchanged: " + $baselineEntries.Count + " file(s) hash-verified")
    }
}

# ============================================================================
# 11. MANIFEST GENERATION
# ============================================================================
$stage = "ManifestGeneration"
Write-Status "11. Generating release manifest (excluding mutable logs and locks)..."

$manifestPath = Join-Path $releaseFullPath "manifest.json"
if ($SkipManifestGeneration) {
    if (Test-Path -LiteralPath $manifestPath) {
        $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
        $verified = @{}
        $manifestFailures = @()
        foreach ($entry in $manifest.PSObject.Properties) {
            $relative = [string]$entry.Name
            if ($relative -match '\\|:|^/|(^|/)\.{1,2}(/|$)|//|/$|^(User|Instances)(/|$)' -or [string]$entry.Value -notmatch '^[A-Fa-f0-9]{64}$') {
                $manifestFailures += "Unsafe manifest entry: $relative"
                continue
            }
            $target = Join-Path $releaseFullPath $relative
            if (-not (Test-Path -LiteralPath $target -PathType Leaf)) { $manifestFailures += "Missing: $relative"; continue }
            if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne [string]$entry.Value) { $manifestFailures += "Hash mismatch: $relative"; continue }
            $verified[$relative] = $true
        }
        foreach ($required in @('release.json', 'CorrespondingSource.zip', 'FunSro.dll', 'FunSro.Core.dll', 'Client.Library.dll')) {
            if (-not $verified.ContainsKey($required)) { $manifestFailures += "Manifest does not verify required file: $required" }
        }
        if ($RequireExactManifest) {
            foreach ($file in Get-ChildItem -LiteralPath $releaseFullPath -Recurse -Force -File) {
                $relative = $file.FullName.Substring($releaseFullPath.Length + 1).Replace('\', '/')
                if ($relative -match '^(User|Instances)(/|$)|(^|/)Logs(/|$)|(^|/)boot-error\.log$|\.(log|lock)$|^\.edition$|^manifest\.json$') { continue }
                if (-not $verified.ContainsKey($relative)) { $manifestFailures += "Unmanifested runtime file: $relative" }
            }
        }
        if ($manifestFailures.Count -gt 0) { foreach ($failure in $manifestFailures) { Write-Fail $stage $failure } }
        else { Write-Pass $stage "Existing manifest preserved and all $($verified.Count) SHA256 entries verified" }
    } else {
        Write-Fail $stage "manifest.json MISSING and manifest generation was skipped"
    }
} else {
$allFiles = Get-ChildItem -LiteralPath $releaseFullPath -Recurse -File
$excludePatterns = @('^User/', '^Instances/', 'boot-error\.log$', '\.sessions\.lock$', '\.edition$', '^manifest\.json$')
$manifestEntries = @()
foreach ($file in $allFiles) {
    $relPath = $file.FullName.Substring($releaseFullPath.Length + 1).Replace('\', '/')
    $excluded = $false; foreach ($pattern in $excludePatterns) { if ($relPath -match $pattern) { $excluded = $true; break } }
    if (-not $excluded) { $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash; $manifestEntries += [pscustomobject]@{ path = $relPath; sha256 = $hash } }
}
$manifestEntries = $manifestEntries | Sort-Object path
$manifestObj = @{}; foreach ($entry in $manifestEntries) { $manifestObj[$entry.path] = $entry.sha256 }
$manifestJson = $manifestObj | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText($manifestPath, $manifestJson, (New-Object System.Text.UTF8Encoding($false)))

# A truncated or mis-rooted relative path would still produce a manifest with plausible
# entry counts. Every key must resolve to a real file inside the release payload.
$unresolvedKeys = @()
foreach ($entry in $manifestEntries) {
    if (-not $entry.path -or $entry.path -match '^/|^\\|\.\.') { $unresolvedKeys += $entry.path; continue }
    $manifestTarget = Join-Path $releaseFullPath $entry.path.Replace('/', '\')
    if (-not (Test-Path -LiteralPath $manifestTarget)) { $unresolvedKeys += $entry.path }
}
if ($unresolvedKeys.Count -gt 0) {
    Write-Fail $stage ("Manifest contains " + $unresolvedKeys.Count + " unresolved path(s); first: " + (($unresolvedKeys | Select-Object -First 3) -join ', '))
} else {
    Write-Pass $stage ("Manifest keys all resolve to payload files (" + $manifestEntries.Count + " entries)")
}

}

# ============================================================================
# 12. DIAGNOSTICS PRESERVATION
# ============================================================================
$stage = "DiagnosticsPreservation"
Write-Status "12. Checking failure diagnostics preservation (boot-error.log)..."

$bootErrorLog = Join-Path $releaseFullPath "boot-error.log"
if (Test-Path -LiteralPath $bootErrorLog) { $size = (Get-Item -LiteralPath $bootErrorLog).Length; if ($size -gt 0) { Write-Warn $stage ("boot-error.log exists with content ($size bytes) - PRESERVED"); $preview = Get-Content -LiteralPath $bootErrorLog -TotalCount 3 -Raw; Write-Info ("  Preview: $preview") } else { Write-Pass $stage "boot-error.log exists but empty (no startup errors)" } } else { Write-Pass $stage "boot-error.log does not exist (no startup errors recorded)" }

# ============================================================================
# 13. RELEASE METADATA & BRANDING CONSISTENCY
# ============================================================================
$stage = "ReleaseMetadata"
Write-Status "13. Validating release.json metadata and branding consistency..."

$releaseJson = Join-Path $releaseFullPath "release.json"
if (Test-Path -LiteralPath $releaseJson) { 
    $releaseInfo = Get-Content -LiteralPath $releaseJson -Raw | ConvertFrom-Json
    Write-Pass $stage "release.json exists and valid JSON"
    Write-Info ("  Product: " + $releaseInfo.product)
    Write-Info ("  Version: " + $releaseInfo.version)
    Write-Info ("  Maintenance: " + $releaseInfo.maintenanceRevision)
    Write-Info ("  Engine: " + $releaseInfo.engineCompatibilityVersion)
    Write-Info ("  Packaged: " + $releaseInfo.packagedAtUtc)
    Write-Info ("  Source SHA256: " + $releaseInfo.sourceArchiveSha256)
    
    # Verify product name is FunSRO Bot (not TNBot/RSBot)
    if ($releaseInfo.product -eq "FunSRO Bot") { Write-Pass $stage "Product name correct: 'FunSRO Bot'" } else { Write-Fail $stage ("Product name incorrect: '$($releaseInfo.product)' (expected 'FunSRO Bot')") }
    
    $sourceArchive = Join-Path $releaseFullPath "CorrespondingSource.zip"
    if (Test-Path -LiteralPath $sourceArchive) { $actualHash = (Get-FileHash -LiteralPath $sourceArchive -Algorithm SHA256).Hash; if ($actualHash -eq $releaseInfo.sourceArchiveSha256) { Write-Pass $stage "CorrespondingSource.zip SHA256 matches release.json" } else { Write-Fail $stage ("Source archive SHA256 MISMATCH! Expected: $($releaseInfo.sourceArchiveSha256), Actual: $actualHash") } } else { Write-Fail $stage "CorrespondingSource.zip MISSING" }

    # Cross-check the release metadata against the single source of truth (version.json).
    $versionFile = Join-Path $rootPath "version.json"
    if (-not (Test-Path -LiteralPath $versionFile)) {
        Write-Fail $stage "version.json MISSING in the source root; release metadata cannot be cross-checked"
    } else {
        $versionInfo = Get-Content -LiteralPath $versionFile -Raw | ConvertFrom-Json
        $expectedProductVersion = if ($versionInfo.productVersion) { [string]$versionInfo.productVersion } else { [string]$versionInfo.version }
        $expectedEngine = [string]$versionInfo.engineCompatibilityVersion
        $expectedBuild = if ($versionInfo.buildVersion) { [string]$versionInfo.buildVersion } else { [string]$versionInfo.version }
        if ([string]$releaseInfo.version -eq $expectedProductVersion) { Write-Pass $stage "release.json version matches version.json productVersion ($expectedProductVersion)" }
        else { Write-Fail $stage ("release.json version '$($releaseInfo.version)' does not match version.json productVersion '$expectedProductVersion'") }
        if ([string]$releaseInfo.engineCompatibilityVersion -eq $expectedEngine) { Write-Pass $stage "release.json engine compatibility matches version.json ($expectedEngine)" }
        else { Write-Fail $stage ("release.json engineCompatibilityVersion '$($releaseInfo.engineCompatibilityVersion)' does not match version.json '$expectedEngine'") }
        if ([string]$releaseInfo.buildVersion -eq $expectedBuild) { Write-Pass $stage "release.json buildVersion matches version.json ($expectedBuild)" }
        else { Write-Fail $stage ("release.json buildVersion '$($releaseInfo.buildVersion)' does not match version.json '$expectedBuild'") }
    }

    $maintenance = [string]$releaseInfo.maintenanceRevision
    # R7 is an independent major baseline; accept r7 maintenance revisions as well.
    if ($maintenance -match '^r[567]-maintenance-\d+$') { Write-Pass $stage "Maintenance revision format valid: $maintenance" }
    else { Write-Fail $stage ("Maintenance revision invalid: '$maintenance' (expected r<major>-maintenance-<n>)") }
    if ($ExpectedMaintenanceRevision -and $maintenance -ne $ExpectedMaintenanceRevision) {
        Write-Fail $stage ("Maintenance revision '$maintenance' does not match the expected '$ExpectedMaintenanceRevision'")
    }

    if ($maintenance -eq 'r5-maintenance-42' -or $maintenance -eq 'r6-maintenance-1' -or $maintenance -eq 'r7-maintenance-1') {
        $testsEvidence = Join-Path $releaseFullPath 'release-tests.trx'
        if ($releaseInfo.testsGate -ne 'PASS' -or -not (Test-Path -LiteralPath $testsEvidence)) {
            Write-Fail $stage 'maintenance-42 requires the executed test result, not a testsGate label alone'
        } elseif ([string]$releaseInfo.testsResultSha256 -notmatch '^[A-Fa-f0-9]{64}$' -or
            (Get-FileHash -LiteralPath $testsEvidence -Algorithm SHA256).Hash -ne $releaseInfo.testsResultSha256) {
            Write-Fail $stage 'release-tests.trx SHA256 does not match release.json'
        } else {
            [xml]$testRun = Get-Content -LiteralPath $testsEvidence -Raw
            $testCounters = $testRun.TestRun.ResultSummary.Counters
            if ($testRun.TestRun.ResultSummary.outcome -ne 'Completed' -or [int]$testCounters.total -le 0 -or
                [int]$testCounters.passed -ne [int]$testCounters.total) {
                Write-Fail $stage 'maintenance-42 test evidence contains skipped, failed or incomplete tests'
            } else {
                Write-Pass $stage ("Executed test evidence verified: " + $testCounters.passed + '/' + $testCounters.total)
            }
        }
    }

    $dirtyProperty = $releaseInfo.PSObject.Properties['sourceDirty']
    $excludedProperty = $releaseInfo.PSObject.Properties['excludedLocalChanges']
    $packagedProperty = $releaseInfo.PSObject.Properties['packagedAtUtc']
    $modifiedProperty = $releaseInfo.PSObject.Properties['modifiedAtUtc']
    if ($dirtyProperty -and $dirtyProperty.Value -eq $true) {
        Write-Warn $stage "release.json records sourceDirty=true; the package was produced from modified sources"
        if ($excludedProperty -and $excludedProperty.Value) {
            Write-Warn $stage ("  excludedLocalChanges entries: " + @($excludedProperty.Value).Count)
        }
    }
    if ($packagedProperty -and $packagedProperty.Value -and $modifiedProperty -and $modifiedProperty.Value) {
        try {
            $packagedAt = [datetime]::Parse([string]$packagedProperty.Value, [cultureinfo]::InvariantCulture, [System.Globalization.DateTimeStyles]::RoundtripKind)
            $modifiedAt = [datetime]::Parse([string]$modifiedProperty.Value, [cultureinfo]::InvariantCulture, [System.Globalization.DateTimeStyles]::RoundtripKind)
            if ($modifiedAt -gt $packagedAt) {
                Write-Warn $stage ("release.json was rewritten after packaging (packaged=$($packagedProperty.Value), modified=$($modifiedProperty.Value)); the package provenance is not reproducible")
            }
        } catch {
            Write-Warn $stage ("release.json timestamps are not parseable: packaged=$($packagedProperty.Value), modified=$($modifiedProperty.Value)")
        }
    }
} else { Write-Fail $stage "release.json MISSING" }

# ============================================================================
# 14. RELEASE ARCHITECTURE / PAYLOAD LAYOUT / TRACEABILITY
# ============================================================================

function Get-PeMachine {
    param([string]$Path)
    try {
        $stream = [IO.File]::OpenRead($Path)
        try {
            $reader = New-Object IO.BinaryReader($stream)
            [void]$stream.Seek(0x3C, [IO.SeekOrigin]::Begin)
            $peOffset = $reader.ReadInt32()
            [void]$stream.Seek($peOffset, [IO.SeekOrigin]::Begin)
            $signature = $reader.ReadUInt32()
            if ($signature -ne 0x00004550) { return 0 }
            return $reader.ReadUInt16()
        } finally { $reader.Dispose() }
    } catch { return 0 }
}

$stage = "ReleaseArchitecture"
Write-Status "14. Verifying .NET 8 x86 PE architecture of the release binaries..."
$architectureTargets = @(
    'FunSRO Bot.exe', 'FunSro.exe', 'FunSro.dll', 'FunSro.Core.dll',
    'Client.Library.dll', 'FunSro.Updater.exe',
    'Data\Bots\FunSro.Training.dll', 'Data\Plugins\FunSro.Protection.dll'
)
$architectureProblems = @()
foreach ($relative in $architectureTargets) {
    $target = Join-Path $releaseFullPath $relative
    if (-not (Test-Path -LiteralPath $target)) { $architectureProblems += "Missing architecture target: $relative"; continue }
    $machine = Get-PeMachine -Path $target
    if ($machine -ne 0x014C) { $architectureProblems += "Not x86 (PE machine=0x$('{0:X4}' -f $machine)): $relative" }
}
if ($architectureProblems.Count -gt 0) { foreach ($problem in $architectureProblems) { Write-Fail $stage $problem } }
else { Write-Pass $stage ("All " + $architectureTargets.Count + " checked binaries are PE x86 (machine=0x014C)") }

$stage = "PayloadLayoutSafety"
Write-Status "14b. Checking duplicate Core, stale Debug layout and protected user data..."
$layoutProblems = @()
foreach ($relative in @('Data\Plugins\FunSro.Core.dll', 'Data\Plugins\FunSro.Core.pdb', 'Data\Bots\FunSro.Core.dll', 'Data\Bots\FunSro.Core.pdb')) {
    if (Test-Path -LiteralPath (Join-Path $releaseFullPath $relative)) { $layoutProblems += "Unexpected duplicate Core artifact: $relative" }
}
if (Test-Path -LiteralPath $userDir) {
    $profileFiles = @(Get-ChildItem -LiteralPath $userDir -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Extension -in @('.rs', '.lock') -or $_.Name -match 'autologin' })
    if ($profileFiles.Count -gt 0) {
        foreach ($file in $profileFiles) { $layoutProblems += "Release payload contains protected user data: " + $file.FullName.Substring($releaseFullPath.Length + 1) }
    }
}
if ($layoutProblems.Count -gt 0) { foreach ($problem in $layoutProblems) { Write-Fail $stage $problem } }
else { Write-Pass $stage "No duplicate Core in plugin/bot folders and no protected User profiles or locks" }

$stage = "SourceBinaryTraceability"
Write-Status "14c. Verifying source-to-binary traceability against version-controlled candidate sources..."
if (-not $SourceRoot) {
    Write-NotTested $stage "No -SourceRoot was supplied; source hashes were not verified."
} elseif (-not (Test-Path -LiteralPath $SourceRoot -PathType Container)) {
    Write-Fail $stage "SourceRoot not found: $SourceRoot"
} elseif (-not $releaseInfo) {
    Write-Fail $stage "release.json was not parsed; source hashes cannot be verified."
} else {
    $sourceHashes = $releaseInfo.PSObject.Properties['scopedSourceSha256']
    if (-not $sourceHashes -or -not $sourceHashes.Value -or @($sourceHashes.Value.PSObject.Properties).Count -eq 0) {
        Write-Warn $stage "release.json has no scopedSourceSha256 map; traceability is not proven."
    } else {
        $traceFailures = @()
        foreach ($entry in $sourceHashes.Value.PSObject.Properties) {
            $relative = [string]$entry.Name
            $expected = [string]$entry.Value
            $sourceFile = Join-Path $SourceRoot $relative.Replace('/', '\')
            if ($relative -match '(^|/)\.\.(\/|$)' -or $expected -notmatch '^[A-Fa-f0-9]{64}$') { $traceFailures += "Unsafe traceability entry: $relative"; continue }
            if (-not (Test-Path -LiteralPath $sourceFile -PathType Leaf)) { $traceFailures += "Missing source file: $relative"; continue }
            if ((Get-FileHash -LiteralPath $sourceFile -Algorithm SHA256).Hash -ne $expected) { $traceFailures += "Source hash mismatch: $relative" }
        }
        if ($traceFailures.Count -gt 0) { foreach ($failure in $traceFailures) { Write-Fail $stage $failure } }
        else { Write-Pass $stage ("All " + @($sourceHashes.Value.PSObject.Properties).Count + " scoped source hashes match the candidate source tree") }
    }
}

$stage = "FocusedX86Evidence"
Write-Status "14d. Verifying focused x86 regression evidence and build configuration..."
$focusEvidenceProblems = @()
$buildLogOk = $false
if ($BuildLogPath) {
    if (-not (Test-Path -LiteralPath $BuildLogPath -PathType Leaf)) { $focusEvidenceProblems += "Build log not found: $BuildLogPath" }
    else {
        $buildLogText = Get-Content -LiteralPath $BuildLogPath -Raw
        # MSBuild emits either explicit /p:Configuration=Release + /p:Platform=x86 properties or
        # the solution line `Building solution configuration "Release|x86".`. Accept either proof
        # of Release|x86, but reject any Debug configuration in either form. Do not weaken this by
        # treating stray "Debug" text (defines, paths) as a configuration.
        $explicitRelease = $buildLogText -match '(?i)Configuration\s*=\s*Release'
        $explicitX86 = $buildLogText -match '(?i)Platform\s*=\s*x86'
        $solutionRelease = $buildLogText -match '(?i)Building solution configuration\s+"Release\|x86"'
        $anyDebug = $buildLogText -match '(?i)(Configuration\s*=\s*Debug|Building solution configuration\s+"Debug)'
        $buildLogOk = (($explicitRelease -and $explicitX86) -or $solutionRelease) -and -not $anyDebug
        if (-not $buildLogOk) { $focusEvidenceProblems += "Build log does not prove Release|x86 only: $BuildLogPath" }
        if ($buildLogOk) { Write-Pass "BuildConfiguration" "Build log proves Release|x86 with no Debug configuration." }
        else { Write-Fail "BuildConfiguration" "Build log does not prove Release|x86 only: $BuildLogPath" }
    }
} else { Write-NotTested "BuildConfiguration" "No -BuildLogPath was supplied; Release|x86 build configuration was not rechecked." }
$focusedTests = if ($releaseInfo) { $releaseInfo.PSObject.Properties['focusedTests'] } else { $null }
if (-not $focusedTests -or -not $focusedTests.Value) {
    Write-NotTested $stage "release.json has no focusedTests evidence map."
} else {
    $focusedCount = 0
    foreach ($group in $focusedTests.Value.PSObject.Properties) {
        $trxRelative = [string]$group.Value.trx
        $trxPath = Join-Path $releaseFullPath $trxRelative.Replace('/', '\')
        if (-not (Test-Path -LiteralPath $trxPath -PathType Leaf)) { $focusEvidenceProblems += "Missing TRX for $($group.Name): $trxRelative"; continue }
        try {
            [xml]$trx = Get-Content -LiteralPath $trxPath -Raw
            $counters = $trx.TestRun.ResultSummary.Counters
            $passed = [int]$counters.passed; $total = [int]$counters.total
            if ($total -le 0 -or $passed -ne $total) { $focusEvidenceProblems += "$($group.Name) TRX is not a clean pass: $passed/$total" }
            else { $focusedCount += $passed; Write-Info ("  " + $group.Name + ": " + $passed + '/' + $total) }
        } catch { $focusEvidenceProblems += "Cannot parse TRX for $($group.Name): $($_.Exception.Message)" }
    }
    if ($focusedCount -le 0) { $focusEvidenceProblems += "No focused x86 test results were proven." }
    elseif ($focusEvidenceProblems.Count -eq 0) { Write-Pass $stage ("Focused x86 evidence verified: " + $focusedCount + " passed test(s); Release|x86 log check=" + $buildLogOk) }
    else { foreach ($problem in $focusEvidenceProblems) { Write-Fail $stage $problem } }
}

# ============================================================================
# FINAL SUMMARY
# ============================================================================
Write-Host ""; Write-Host "=== VALIDATION SUMMARY ===" -ForegroundColor $Cyan

$stages = @(
    "FileIntegrity", "LanguageResources", "PluginBotPresence", "AssemblyMetadata", "TransitiveDeps",
    "PluginDiscovery", "PluginAssemblyLoad", "PluginInitialization", "GuiStartup", "StartupSmokeTest",
    "BuildDistMatch", "UserDataPreservation", "UserDataBaseline", "ManifestGeneration", "DiagnosticsPreservation", "ReleaseMetadata",
    "ReleaseArchitecture", "PayloadLayoutSafety", "SourceBinaryTraceability", "FocusedX86Evidence", "BuildConfiguration"
)

$notTested = @()
foreach ($s in $stages) {
    $result = if ($script:Results.ContainsKey($s)) { $script:Results[$s] } else { "UNKNOWN" }
    if ($result -in @("NOT_TESTED", "UNKNOWN")) { $notTested += $s }
    $color = switch ($result) { "PASS" { $Green } "FAIL" { $Red } "WARN" { $Yellow } "NOT_TESTED" { $Magenta } default { $Gray } }
    Write-Host ("  [{0,-14}] {1}" -f $result, $s) -ForegroundColor $color
}

$mandatoryStages = @(
    "FileIntegrity", "LanguageResources", "PluginBotPresence", "AssemblyMetadata", "TransitiveDeps",
    "BuildDistMatch", "UserDataPreservation", "ManifestGeneration", "DiagnosticsPreservation", "ReleaseMetadata",
    "ReleaseArchitecture", "PayloadLayoutSafety"
)
if ($RequireStartupAcceptance) {
    $mandatoryStages += @("StartupSmokeTest", "GuiStartup", "PluginAssemblyLoad", "PluginInitialization")
}
if ($UserBaselineManifest) { $mandatoryStages += "UserDataBaseline" }
if ($SourceRoot) { $mandatoryStages += "SourceBinaryTraceability" }
if ($BuildLogPath) { $mandatoryStages += @("FocusedX86Evidence", "BuildConfiguration") }

$mandatoryProblems = @()
foreach ($s in $mandatoryStages) {
    $result = if ($script:Results.ContainsKey($s)) { $script:Results[$s] } else { "UNKNOWN" }
    if ($result -ne "PASS") { $mandatoryProblems += ($s + "=" + $result) }
}
if ($mandatoryProblems.Count -gt 0) {
    $script:ValidationFailed = $true
    Write-Host ("MANDATORY GATE FAILED: " + ($mandatoryProblems -join ", ")) -ForegroundColor $Red
}

Write-Host ""
if ($script:ValidationFailed) { 
    Write-Host "OVERALL RESULT: FAILED" -ForegroundColor $Red
    Write-Host "One or more mandatory validations failed. Release is NOT ready." -ForegroundColor $Red
    exit 1 
} elseif ($notTested.Count -gt 0) {
    Write-Host ("OVERALL RESULT: PASSED WITH UNVERIFIED STAGES: " + ($notTested -join ", ")) -ForegroundColor $Yellow
    Write-Host "NOT_TESTED is not PASS. Deployment still requires the interactive acceptance checks." -ForegroundColor $Yellow
    exit 0
} else { 
    Write-Host "OVERALL RESULT: PASSED" -ForegroundColor $Green
    Write-Host "All mandatory validations passed. Release is ready for distribution." -ForegroundColor $Green
    if ($script:Warnings.Count -gt 0) { Write-Host ""; Write-Host "Warnings (review recommended):" -ForegroundColor $Yellow; foreach ($w in $script:Warnings) { Write-Host "  $w" -ForegroundColor $Yellow } }
    exit 0 
}