<#
.SYNOPSIS
    Phase 6 runtime smoke test: starts FunSro without launching the game client.

.DESCRIPTION
    Copies FunSro\Build to a temp folder and pre-configures a profile pointing at a real
    Silkroad installation (only media/data pk2 files are read; sro_client.exe is NOT started).

    Verifies:
      * the main window "FunSro" appears,
      * the splash screen loads botbases and the reference data from media.pk2,
      * User\Logs is written and contains no error entries,
      * the updater stays silent with the default "source": "off",
      * update housekeeping removes stale leftovers but keeps fresh ones,
      * the window closes gracefully (WM_CLOSE).

.PARAMETER GameDirectory
    Silkroad installation that contains media.pk2 and data.pk2.

.PARAMETER ClientType
    GameClientType used for the temporary profile (default: Global for iSRO).

.PARAMETER Edition
    Build edition that was compiled into Build\ (Full or Lite). The Item Mall view only exists in
    the Full edition, so its log assertion is skipped for Lite.

.PARAMETER KeepTemp
    Keep the temp copy for inspection.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\phase6\Test-Smoke.ps1
#>
[CmdletBinding()]
param(
    [string]$GameDirectory = 'E:\Silkroad Origin',
    [string]$ClientType = 'Global',
    [ValidateSet('Full', 'Lite')]
    [string]$Edition = 'Full',
    [int]$TimeoutSeconds = 150,
    [switch]$KeepTemp
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$buildDirectory = Join-Path $root 'Build'
$workDirectory = Join-Path $env:TEMP 'FunSro-phase6-smoke'

$script:failures = New-Object System.Collections.Generic.List[string]
$process = $null

function Step([string]$name)
{
    Write-Host ''
    Write-Host "== $name" -ForegroundColor Cyan
}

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

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

function Get-BotWindows([int]$processId)
{
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty,
        $processId
    )

    return [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children,
        $condition
    )
}

if (-not (Test-Path -LiteralPath (Join-Path $buildDirectory 'FunSro.exe')))
{
    throw "FunSro.exe not found in $buildDirectory"
}

if (-not (Test-Path -LiteralPath (Join-Path $GameDirectory 'media.pk2')))
{
    throw "media.pk2 not found in $GameDirectory"
}

# A bot left over from an earlier run would keep the temporary User directory locked. The new
# process would only show the "configuration directory is in use" message box and never reach its
# main window, which looks like a start-up hang.
Get-Process FunSro -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($workDirectory, [StringComparison]::OrdinalIgnoreCase) } |
    Stop-Process -Force

if (Test-Path -LiteralPath $workDirectory)
{
    Remove-Item -LiteralPath $workDirectory -Recurse -Force
}

New-Item -ItemType Directory -Path $workDirectory -Force | Out-Null

try
{
    Step 'Preparing a disposable copy of Build'
    Copy-Item -Path (Join-Path $buildDirectory '*') -Destination $workDirectory -Recurse -Force

    $profile = @(
        "FunSro.SilkroadDirectory{$GameDirectory}"
        'FunSro.SilkroadExecutable{sro_client.exe}'
        "FunSro.Game.ClientType{$ClientType}"
        'FunSro.Language{en_US}'
        # Release builds hide the debug log level; enable it so the assertions below can also
        # verify the debug-level start-up entries (botbases, Item Mall view).
        'FunSro.DebugEnvironment{true}'
    ) -join "`r`n"

    [IO.File]::WriteAllText((Join-Path $workDirectory 'User\Default.rs'), $profile)
    Assert (Test-Path -LiteralPath (Join-Path $workDirectory 'User\Default.rs')) 'temporary profile written'

    # Select that profile explicitly: the copy contains the developer's Profiles.rs, which may point
    # at a profile whose client directory does not exist on this machine.
    $profilesConfig = @(
        'FunSro.Profiles{Default}'
        'FunSro.SelectedProfile{Default}'
        'FunSro.ShowProfileDialog{False}'
    ) -join "`r`n"

    [IO.File]::WriteAllText((Join-Path $workDirectory 'User\Profiles.rs'), $profilesConfig)

    # Keep the test offline and deterministic: the release check would otherwise query GitHub and
    # could show the update prompt when a newer release exists.
    New-Item -ItemType Directory -Path (Join-Path $workDirectory 'update') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $workDirectory 'update\settings.json') `
        -Value '{"feedUrl":"","checkOnStartup":false,"skippedVersion":""}' -Encoding ascii

    Step 'Preparing update leftovers for the housekeeping check'
    $staleTemp = Join-Path $env:TEMP 'FunSro-update-smoke-stale'
    $freshTemp = Join-Path $env:TEMP 'FunSro-update-smoke-fresh'
    $staleBackup = Join-Path $workDirectory '.funsro-update-backup-smoke-stale'
    $freshBackup = Join-Path $workDirectory '.funsro-update-backup-smoke-fresh'

    foreach ($directory in @($staleTemp, $freshTemp, $staleBackup, $freshBackup))
    {
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $directory 'marker.txt') -Value 'test' -Encoding ASCII
    }

    (Get-Item -LiteralPath $staleTemp).LastWriteTime = (Get-Date).AddDays(-2)
    (Get-Item -LiteralPath $staleBackup).LastWriteTime = (Get-Date).AddDays(-8)
    Assert (Test-Path -LiteralPath $staleTemp) 'stale update leftover prepared'

    Step 'Starting FunSro.exe'
    $startTime = Get-Date
    $process = Start-Process -FilePath (Join-Path $workDirectory 'FunSro.exe') -WorkingDirectory $workDirectory -PassThru

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $mainWindowFound = $false
    $unexpectedWindows = New-Object System.Collections.Generic.List[string]

    while ((Get-Date) -lt $deadline)
    {
        Start-Sleep -Milliseconds 750

        if ($process.HasExited)
        {
            break
        }

        foreach ($window in Get-BotWindows $process.Id)
        {
            $windowName = $window.Current.Name

            if ($windowName -eq 'FunSro')
            {
                $mainWindowFound = $true
            }
            elseif ($windowName -and $windowName -ne 'FunSro update' -and -not $unexpectedWindows.Contains($windowName))
            {
                $unexpectedWindows.Add($windowName)
            }
        }

        if ($mainWindowFound)
        {
            break
        }
    }

    Assert (-not $process.HasExited) 'FunSro is still running'
    Assert $mainWindowFound "main window 'FunSro' appeared"
    Assert (-not ($unexpectedWindows -contains 'Open')) 'no first-run sro_client.exe file dialog'
    Assert (-not ($unexpectedWindows -contains 'FunSro update')) 'no update prompt with the default updater settings'

    Step 'Verifying update housekeeping'
    Assert (-not (Test-Path -LiteralPath $staleTemp)) 'stale %TEMP%\FunSro-update-* removed at startup'
    Assert (Test-Path -LiteralPath $freshTemp) 'fresh %TEMP%\FunSro-update-* kept'
    Assert (-not (Test-Path -LiteralPath $staleBackup)) 'stale .funsro-update-backup-* removed at startup'
    Assert (Test-Path -LiteralPath $freshBackup) 'fresh .funsro-update-backup-* kept'

    if ($unexpectedWindows.Count -gt 0)
    {
        Write-Host ("INFO  other windows: " + ($unexpectedWindows -join ', '))
    }

    Step 'Waiting for reference data and reading the log'
    $logDirectory = Join-Path $workDirectory 'User\Logs'
    $logDeadline = (Get-Date).AddSeconds(90)
    $logFile = $null
    $logText = ''

    while ((Get-Date) -lt $logDeadline)
    {
        $logFile = Get-ChildItem -Path $logDirectory -Recurse -File -Filter '*.txt' -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 1

        if ($logFile)
        {
            $logText = Get-Content -LiteralPath $logFile.FullName -Raw
            if ($logText -match 'Loaded all game data')
            {
                break
            }
        }

        Start-Sleep -Milliseconds 500
    }

    Assert ($null -ne $logFile) 'log file created under User\Logs'
    Assert ($logText -match 'Loaded IBotbase \[FunSro\.Training\]') 'Training botbase loaded'
    Assert ($logText -match 'Loaded all game data in \d+ms') 'reference data loaded from media.pk2'

    if ($Edition -eq 'Full') {
        Assert ($logText -match '\[ItemMall\] View reloaded: \d+ product row') 'Item Mall view built its product rows'
    }
    else {
        Write-Host 'SKIP  Item Mall assertion (Lite edition)' -ForegroundColor DarkGray
        Assert ($logText -notmatch '\[ItemMall\]') 'Lite edition does not initialise the Item Mall'
    }

    Assert ($logText -notmatch '<Error>') 'no error entries in the log'

    if ($logText -match 'Loaded all game data in (\d+)ms')
    {
        Write-Host ("INFO  reference data load time: " + $Matches[1] + ' ms')
    }

    Step 'Closing the window gracefully'
    $closed = $process.CloseMainWindow()
    $exited = $process.WaitForExit(20000)

    if (-not $exited)
    {
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    }

    Assert $closed 'WM_CLOSE accepted'
    Assert $exited 'FunSro exited after the window was closed'
}
catch
{
    Write-Host ''
    Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red
    $script:failures.Add($_.Exception.Message)
}
finally
{
    if ($process -and -not $process.HasExited)
    {
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    }

    foreach ($leftover in @($staleTemp, $freshTemp))
    {
        if ($leftover -and (Test-Path -LiteralPath $leftover))
        {
            Remove-Item -LiteralPath $leftover -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    if (-not $KeepTemp)
    {
        Start-Sleep -Milliseconds 300
        Remove-Item -LiteralPath $workDirectory -Recurse -Force -ErrorAction SilentlyContinue
    }
    else
    {
        Write-Host "Test files kept at $workDirectory"
    }
}

Write-Host ''
if ($script:failures.Count -eq 0)
{
    Write-Host 'SMOKE TEST PASSED' -ForegroundColor Green
    exit 0
}

Write-Host ("SMOKE TEST FAILED ({0} failure(s)):" -f $script:failures.Count) -ForegroundColor Red
$script:failures | ForEach-Object { Write-Host " - $_" -ForegroundColor Red }
exit 1
