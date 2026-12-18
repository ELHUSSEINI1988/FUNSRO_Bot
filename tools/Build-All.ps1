<#
.SYNOPSIS
    Builds every C# project of FunSro with `dotnet build` and writes a per-project log.

.DESCRIPTION
    LEGACY diagnostic helper only. NEVER use this script for production or release candidates:
    it uses raw `dotnet build`, omits the version.json-aligned MSBuild properties and the C++
    loader, and can mix stale outputs. The single canonical release build is `build.ps1`
    (MSBuild, Release|x86, version.json aligned). This helper remains only for historical
    per-project diagnostics.

    Phase 6 helper. The C++ loader is built separately (MSBuild / Visual Studio); this script
    covers the 23 SDK-style C# projects and produces a pass/fail matrix for one or both
    configurations.

    The machine has no MSBuild/Visual Studio, so `dotnet build` is used (decision from Phase 1).
    Logs are written to tools\build-logs\<configuration>\<project>.log.

.PARAMETER Configuration
    One or both of Debug, Release. Defaults to Debug.

.PARAMETER ProjectRoot
    FunSro root. Defaults to the parent of the tools folder.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\Build-All.ps1 -Configuration Debug,Release
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string[]]$Configuration = @('Debug'),

    [string]$ProjectRoot,

    [switch]$Rebuild
)

$ErrorActionPreference = 'Stop'

if (-not $ProjectRoot)
{
    $ProjectRoot = Split-Path -Parent $PSScriptRoot
}

$ProjectRoot = (Resolve-Path -LiteralPath $ProjectRoot).Path
$logRoot = Join-Path $PSScriptRoot 'build-logs'

$projects = Get-ChildItem -LiteralPath $ProjectRoot -Recurse -Filter '*.csproj' -File |
    Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' } |
    Sort-Object FullName

if ($projects.Count -eq 0)
{
    throw "No C# project found under $ProjectRoot"
}

Write-Host "Found $($projects.Count) C# projects under $ProjectRoot"

$results = @()

foreach ($currentConfiguration in $Configuration)
{
    Write-Host ''
    Write-Host "=== $currentConfiguration ===" -ForegroundColor Cyan

    foreach ($project in $projects)
    {
        $name = [IO.Path]::GetFileNameWithoutExtension($project.Name)
        $logDirectory = Join-Path $logRoot $currentConfiguration
        $logPath = Join-Path $logDirectory "$name.log"

        New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null

        $stopwatch = [Diagnostics.Stopwatch]::StartNew()

        $buildArguments = @($project.FullName, '-c', $currentConfiguration, '--nologo', '-v:m')
        if ($Rebuild)
        {
            $buildArguments += '-t:Rebuild'
        }

        $output = & dotnet build @buildArguments 2>&1
        $exitCode = $LASTEXITCODE
        $stopwatch.Stop()

        $output | Set-Content -LiteralPath $logPath -Encoding UTF8

        # A project build also compiles its project references; only count the diagnostics that
        # belong to this project (and de-duplicate, MSBuild repeats the summary lines).
        $projectDirectory = Split-Path -Parent $project.FullName
        $errors = @($output |
                Where-Object { $_ -is [string] -and $_ -match ': error ' } |
                Sort-Object -Unique).Count
        $warnings = @($output |
                Where-Object { $_ -is [string] -and $_ -match ': warning ' -and $_.StartsWith($projectDirectory, [StringComparison]::OrdinalIgnoreCase) } |
                Sort-Object -Unique).Count
        $result = if ($exitCode -eq 0) { 'OK' } else { 'FAIL' }

        $results += [pscustomobject]@{
            Configuration = $currentConfiguration
            Project       = $name
            Result        = $result
            Errors        = $errors
            Warnings      = $warnings
            Seconds       = [math]::Round($stopwatch.Elapsed.TotalSeconds, 1)
        }

        $color = if ($exitCode -eq 0) { 'Green' } else { 'Red' }
        Write-Host ("[{0}] {1,-34} {2,-4} errors={3} warnings={4} {5}s" -f `
                $currentConfiguration, $name, $result, $errors, $warnings, [math]::Round($stopwatch.Elapsed.TotalSeconds, 1)) -ForegroundColor $color
    }
}

Write-Host ''
$results | Format-Table -AutoSize

$failed = @($results | Where-Object { $_.Result -ne 'OK' })

Write-Host ("TOTAL: {0}/{1} builds OK, {2} failed, {3} warnings" -f `
        ($results.Count - $failed.Count), $results.Count, $failed.Count, (($results | Measure-Object Warnings -Sum).Sum))

if ($failed.Count -gt 0)
{
    Write-Host 'FAILED PROJECTS:' -ForegroundColor Red
    $failed | Format-Table Configuration, Project -AutoSize
    exit 1
}

exit 0
