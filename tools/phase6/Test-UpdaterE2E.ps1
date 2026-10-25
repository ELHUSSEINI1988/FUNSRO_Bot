<#
.SYNOPSIS
    Phase 6 end-to-end test of the signed-manifest updater, without an external update server.

.DESCRIPTION
    1. Copies TNBot\Build to a temp folder (the real build is never modified).
    2. Creates a "new build" by appending a marker to TNBot.exe and packs it as a zip.
    3. Signs a manifest with tools\Sign-UpdateManifest.ps1 (fresh ECDSA P-256 key).
    4. Serves the feed on http://localhost:<random port>/ (loopback http is allowed by the updater).
    5. Starts TNBot.exe, waits for the real "TNBot update" prompt, clicks "Update now" through
       UI Automation, and verifies: download, SHA-256 check, staging, apply script, backup,
       replacement, restart and removal of the temporary staging directory.

    Run: powershell -ExecutionPolicy Bypass -File tools\phase6\Test-UpdaterE2E.ps1
#>
[CmdletBinding()]
param(
    [switch]$KeepTemp,
    [int]$TimeoutSeconds = 90
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$buildDirectory = Join-Path $root 'Build'
$workDirectory = Join-Path $env:TEMP 'TNBot-phase6-updater-e2e'
$appDirectory = Join-Path $workDirectory 'app'
$feedDirectory = Join-Path $workDirectory 'feed'
$packageDirectory = Join-Path $workDirectory 'package'
$targetBuildId = 'TNBot-phase6-e2e'
$currentBuildId = 'TNBot-2.10.0'
$serverScript = Join-Path $PSScriptRoot 'Serve-UpdateFeed.ps1'
$signScript = Join-Path (Split-Path -Parent $PSScriptRoot) 'Sign-UpdateManifest.ps1'

$script:failures = New-Object System.Collections.Generic.List[string]
$serverProcess = $null
$botProcess = $null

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

function Find-AutomationElement([string]$name, $rootElement)
{
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $name
    )

    return $rootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Stop-BotProcesses([string]$exePath)
{
    Get-Process -Name 'TNBot' -ErrorAction SilentlyContinue | ForEach-Object {
        try
        {
            if ($_.Path -eq $exePath)
            {
                Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
            }
        }
        catch
        {
            # Process exited while enumerating.
        }
    }
}

if (-not (Test-Path -LiteralPath (Join-Path $buildDirectory 'TNBot.exe')))
{
    throw "TNBot.exe not found in $buildDirectory. Build the solution first."
}

# A previous run may have left the restarted bot alive; it locks the DLLs of the temp copy.
Get-Process -Name 'TNBot' -ErrorAction SilentlyContinue | ForEach-Object {
    try
    {
        if ($_.Path -like "$workDirectory*")
        {
            Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
        }
    }
    catch
    {
        # Process exited while enumerating.
    }
}

Start-Sleep -Milliseconds 500

if (Test-Path -LiteralPath $workDirectory)
{
    Remove-Item -LiteralPath $workDirectory -Recurse -Force
}

New-Item -ItemType Directory -Path $appDirectory, $feedDirectory, $packageDirectory -Force | Out-Null

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

try
{
    Step 'Preparing a disposable copy of Build'
    Copy-Item -Path (Join-Path $buildDirectory '*') -Destination $appDirectory -Recurse -Force
    $botExe = Join-Path $appDirectory 'TNBot.exe'
    $originalHash = (Get-FileHash -LiteralPath $botExe -Algorithm SHA256).Hash
    Assert (Test-Path -LiteralPath $botExe) "TNBot.exe copied to $appDirectory"

    Step 'Creating the update package'
    $packageExe = Join-Path $packageDirectory 'TNBot.exe'
    Copy-Item -LiteralPath $botExe -Destination $packageExe -Force
    Add-Content -LiteralPath $packageExe -Value ("PHASE6-E2E-" + (Get-Date -Format 'o')) -Encoding ASCII
    $exeHash = (Get-FileHash -LiteralPath $packageExe -Algorithm SHA256).Hash

    $packageZip = Join-Path $feedDirectory "$targetBuildId.zip"
    Compress-Archive -LiteralPath $packageExe -DestinationPath $packageZip -CompressionLevel Optimal -Force

    # The manifest describes the downloaded archive, not the unpacked executable.
    $packageSize = (Get-Item -LiteralPath $packageZip).Length
    $packageHash = (Get-FileHash -LiteralPath $packageZip -Algorithm SHA256).Hash
    Assert (Test-Path -LiteralPath $packageZip) "package created ($packageSize bytes, SHA-256 $packageHash)"

    Step 'Signing the manifest'
    $manifest = [ordered]@{
        schemaVersion    = 1
        targetBuildId    = $targetBuildId
        displayVersion   = '2.11.0-e2e'
        packageUrl       = "$targetBuildId.zip"
        packageSha256    = $packageHash
        packageSize      = $packageSize
        eligibleBuildIds = @($currentBuildId, $targetBuildId)
        notes            = @('Phase 6 end-to-end test', 'Local signed feed (loopback)')
    }

    $unsignedManifest = Join-Path $feedDirectory 'unsigned.json'
    $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $unsignedManifest -Encoding UTF8

    $keyPath = Join-Path $workDirectory 'update-key.json'
    $publicKeyPath = Join-Path $workDirectory 'update-key.pub'
    $manifestPath = Join-Path $feedDirectory 'latest.json'

    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $signScript `
        -ManifestPath $unsignedManifest -KeyPath $keyPath -PublicKeyPath $publicKeyPath `
        -OutputPath $manifestPath -NewKey | Out-Null

    Assert ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $manifestPath)) 'manifest signed'

    $publicKey = (Get-Content -LiteralPath $publicKeyPath -Raw).Trim()

    Step 'Starting the local update feed'
    $readyFile = Join-Path $workDirectory 'feed-port.txt'
    $requestLog = Join-Path $workDirectory 'feed-requests.log'
    $serverArguments = '-NoProfile -ExecutionPolicy Bypass -File "{0}" -Root "{1}" -ReadyFile "{2}" -LogPath "{3}"' -f `
        $serverScript, $feedDirectory, $readyFile, $requestLog

    $serverProcess = Start-Process -FilePath 'powershell.exe' -ArgumentList $serverArguments -PassThru -WindowStyle Hidden

    $portDeadline = (Get-Date).AddSeconds(20)
    while (-not (Test-Path -LiteralPath $readyFile) -and (Get-Date) -lt $portDeadline)
    {
        Start-Sleep -Milliseconds 200
    }

    if (-not (Test-Path -LiteralPath $readyFile))
    {
        throw 'The local update feed did not start.'
    }

    $port = (Get-Content -LiteralPath $readyFile -Raw).Trim()
    Assert ($port -match '^\d+$') "feed listening on http://127.0.0.1:$port/"

    Step 'Configuring User\BotUpdate.json'
    $settings = [ordered]@{
        source            = 'signedManifest'
        feedUrl           = "http://127.0.0.1:$port/latest.json"
        publicKey         = $publicKey
        currentBuildId    = $currentBuildId
        allowedHosts      = @()
        packageFiles      = @('TNBot.exe')
        restartExecutable = 'TNBot.exe'
        timeoutSeconds    = 30
        gitHubReleaseApi  = ''
    }

    $settings | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $appDirectory 'User\BotUpdate.json') -Encoding UTF8

    Step 'Starting TNBot.exe and waiting for the update prompt'
    $startTime = Get-Date
    $botProcess = Start-Process -FilePath $botExe -WorkingDirectory $appDirectory -PassThru

    $dialog = $null
    $promptDeadline = (Get-Date).AddSeconds(30)

    while ($null -eq $dialog -and (Get-Date) -lt $promptDeadline)
    {
        Start-Sleep -Milliseconds 500

        if ($botProcess.HasExited)
        {
            throw "TNBot exited before showing the update prompt (exit code $($botProcess.ExitCode))."
        }

        $dialog = Find-AutomationElement 'TNBot update' ([System.Windows.Automation.AutomationElement]::RootElement)
    }

    Assert ($null -ne $dialog) 'update prompt "TNBot update" appeared'

    if ($null -eq $dialog)
    {
        throw 'The update prompt did not appear.'
    }

    $updateButton = Find-AutomationElement 'Update now' $dialog
    Assert ($null -ne $updateButton) 'button "Update now" found'

    Step 'Clicking "Update now"'
    $invokePattern = $updateButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $invokePattern.Invoke()

    $exited = $botProcess.WaitForExit($TimeoutSeconds * 1000)
    Assert $exited "TNBot exited within $TimeoutSeconds s so the apply script can replace the files"

    if (-not $exited)
    {
        Write-Host '--- windows/dialogs while the installer is stuck ---' -ForegroundColor Yellow
        foreach ($window in Get-BotWindows $botProcess.Id)
        {
            Write-Host ("WINDOW '" + $window.Current.Name + "' class=" + $window.Current.ClassName)

            try
            {
                $elements = $window.FindAll(
                    [System.Windows.Automation.TreeScope]::Descendants,
                    [System.Windows.Automation.Condition]::TrueCondition
                )

                foreach ($element in $elements)
                {
                    if ($element.Current.Name)
                    {
                        Write-Host ("  " + $element.Current.ControlType.ProgrammaticName + " : " + $element.Current.Name)
                    }
                }
            }
            catch
            {
                # Best effort only.
            }
        }
    }
    Assert ($requestLog -and (Test-Path -LiteralPath $requestLog) -and ((Get-Content -LiteralPath $requestLog -Raw) -match 'latest\.json')) 'manifest requested from the local feed'
    Assert ($requestLog -and (Test-Path -LiteralPath $requestLog) -and ((Get-Content -LiteralPath $requestLog -Raw) -match [regex]::Escape("$targetBuildId.zip"))) 'package requested from the local feed'

    Step 'Verifying replacement, backup and restart'
    $replacementDeadline = (Get-Date).AddSeconds(60)
    $replacedHash = $originalHash

    while ((Get-Date) -lt $replacementDeadline)
    {
        $replacedHash = (Get-FileHash -LiteralPath $botExe -Algorithm SHA256).Hash
        if ($replacedHash -eq $exeHash)
        {
            break
        }

        Start-Sleep -Milliseconds 500
    }

    Assert ($replacedHash -eq $exeHash) 'TNBot.exe replaced with the staged package'

    $backupExe = Join-Path $appDirectory ".tnbot-update-backup-$targetBuildId\TNBot.exe"
    Assert (Test-Path -LiteralPath $backupExe) 'backup of the previous executable exists'

    if (Test-Path -LiteralPath $backupExe)
    {
        $backupHash = (Get-FileHash -LiteralPath $backupExe -Algorithm SHA256).Hash
        Assert ($backupHash -eq $originalHash) 'backup contains the previous executable'
    }

    $newTempEffects = @(Get-ChildItem -Path $env:TEMP -Directory -Filter 'TNBot-update-*' -ErrorAction SilentlyContinue |
        Where-Object { $_.LastWriteTime -ge $startTime } |
        Sort-Object LastWriteTime -Descending)

    $applyLog = Join-Path $appDirectory 'User\Logs\Update\apply-update.log'

    # The executable can be replaced before the script writes its log line, so wait for the entry
    # instead of asserting immediately.
    $applyLogDeadline = (Get-Date).AddSeconds(20)
    $logText = ''

    while ((Get-Date) -lt $applyLogDeadline)
    {
        if (Test-Path -LiteralPath $applyLog)
        {
            $logText = Get-Content -LiteralPath $applyLog -Raw

            if ($logText -match 'applied')
            {
                break
            }
        }

        Start-Sleep -Milliseconds 250
    }

    Assert (Test-Path -LiteralPath $applyLog) 'apply-update.log was created under User\Logs\Update'
    Assert ($logText -match 'applied') 'apply script logged a successful update'

    # The apply script removes its own staging directory once the files were replaced.
    $tempCleanupDeadline = (Get-Date).AddSeconds(20)
    $leftoverTemp = $newTempEffects

    while ($leftoverTemp.Count -gt 0 -and (Get-Date) -lt $tempCleanupDeadline)
    {
        Start-Sleep -Milliseconds 500
        $leftoverTemp = @(Get-ChildItem -Path $env:TEMP -Directory -Filter 'TNBot-update-*' -ErrorAction SilentlyContinue |
            Where-Object { $_.LastWriteTime -ge $startTime })
    }

    Assert ($leftoverTemp.Count -eq 0) 'temporary update directory removed after applying'

    $restartDeadline = (Get-Date).AddSeconds(20)
    $restarted = @()

    while ($restarted.Count -eq 0 -and (Get-Date) -lt $restartDeadline)
    {
        Start-Sleep -Milliseconds 500
        $restarted = @(Get-Process -Name 'TNBot' -ErrorAction SilentlyContinue | Where-Object {
                try { $_.Path -eq $botExe } catch { $false }
            })
    }

    Assert ($restarted.Count -gt 0) 'TNBot was restarted from the updated executable'
}
catch
{
    Write-Host ''
    Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red
    $script:failures.Add($_.Exception.Message)

    try
    {
        $logDirectory = Join-Path $appDirectory 'User\Logs'
        $logFile = Get-ChildItem -Path $logDirectory -Recurse -File -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 1

        if ($logFile)
        {
            Write-Host '--- application log (tail) ---' -ForegroundColor Yellow
            Get-Content -LiteralPath $logFile.FullName -Tail 40
        }

        if ($requestLog -and (Test-Path -LiteralPath $requestLog))
        {
            Write-Host '--- feed requests ---' -ForegroundColor Yellow
            Get-Content -LiteralPath $requestLog
        }

        if ($botProcess -and -not $botProcess.HasExited)
        {
            Write-Host '--- open bot windows ---' -ForegroundColor Yellow
            foreach ($window in Get-BotWindows $botProcess.Id)
            {
                Write-Host ("  '" + $window.Current.Name + "' class=" + $window.Current.ClassName)
            }
        }
    }
    catch
    {
        # Diagnostics are best effort only.
    }
}
finally
{
    Write-Host ''
    Write-Host '== Cleanup' -ForegroundColor Cyan

    if ($botProcess -and -not $botProcess.HasExited)
    {
        Stop-Process -Id $botProcess.Id -Force -ErrorAction SilentlyContinue
    }

    Stop-BotProcesses (Join-Path $appDirectory 'TNBot.exe')
    Start-Sleep -Milliseconds 500
    Stop-BotProcesses (Join-Path $appDirectory 'TNBot.exe')

    if ($serverProcess -and -not $serverProcess.HasExited)
    {
        Stop-Process -Id $serverProcess.Id -Force -ErrorAction SilentlyContinue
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
    Write-Host 'UPDATER E2E PASSED' -ForegroundColor Green
    exit 0
}

Write-Host ("UPDATER E2E FAILED ({0} failure(s)):" -f $script:failures.Count) -ForegroundColor Red
$script:failures | ForEach-Object { Write-Host " - $_" -ForegroundColor Red }
exit 1
