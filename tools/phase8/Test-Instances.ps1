<#
.SYNOPSIS
    Verifies the per-instance configuration support (InstanceManager): path resolution, seeding,
    directory lock, tolerant config parsing and FUNSRO_HOME derivation.

.DESCRIPTION
    The test drives tools\phase8\InstanceProbe, a console harness that calls the same
    FunSro.Core.Components.InstanceManager code as the application. No window is created and no game
    client is started, so the whole run takes a few seconds.

    The probe is built first (MSBuild). Every scenario runs in %TEMP%, the real Build\User and
    Build\Instances are never touched.

    This script is pure ASCII on purpose: Windows PowerShell 5.1 reads BOM-less scripts as ANSI, and
    multi-byte Vietnamese characters would be tokenized as smart quotes.

.PARAMETER Configuration
    Build configuration for the probe (default: Release).

.PARAMETER KeepTemp
    Keeps the temporary directories for inspection.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\phase8\Test-Instances.ps1
#>

param(
    [string]$Configuration = "Release",
    [switch]$KeepTemp
)

$ErrorActionPreference = "Stop"

$buildInstancesExisted = Test-Path -LiteralPath (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'Build\Instances')
$script:checks = 0
$script:failures = New-Object System.Collections.Generic.List[string]

function Step([string]$title) {
    Write-Host ""
    Write-Host "==> $title" -ForegroundColor Cyan
}

function Assert([bool]$condition, [string]$description) {
    $script:checks++

    if ($condition) {
        Write-Host ("  [ok]   {0}" -f $description) -ForegroundColor Green
    }
    else {
        Write-Host ("  [FAIL] {0}" -f $description) -ForegroundColor Red
        $script:failures.Add($description)
    }
}

function Get-ProbeValues([string]$text) {
    $values = @{}

    foreach ($line in ($text -split "`r?`n")) {
        if ($line -match '^([A-Z_]+)=(.*)$') {
            $values[$Matches[1]] = $Matches[2].Trim()
        }
    }

    return $values
}

function Format-ArgumentList([string[]]$Arguments) {
    return ($Arguments | ForEach-Object {
            if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
        }) -join ' '
}

function Invoke-Probe {
    param(
        [string[]]$Arguments,
        [int]$TimeoutSeconds = 60,
        [hashtable]$Environment = $null,
        [string]$WorkingDirectory = $null,
        [string]$Executable = $null
    )

    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = if ($Executable) { $Executable } else { $script:probe }
    $startInfo.Arguments = Format-ArgumentList $Arguments
    $startInfo.WorkingDirectory = if ($WorkingDirectory) { $WorkingDirectory } else { $script:scratch }
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true

    if ($null -ne $Environment) {
        foreach ($key in $Environment.Keys) {
            if ([string]::IsNullOrEmpty($Environment[$key])) {
                $startInfo.EnvironmentVariables.Remove($key) | Out-Null
            }
            else {
                $startInfo.EnvironmentVariables[$key] = $Environment[$key]
            }
        }
    }

    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $startInfo

    if (-not $process.Start()) {
        throw "Could not start $($startInfo.FileName)"
    }

    # The output of the probe is a few lines, so reading both pipes sequentially cannot deadlock.
    $stdout = $process.StandardOutput.ReadToEnd()
    $stderr = $process.StandardError.ReadToEnd()

    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
        $process.Kill()
        throw "InstanceProbe timed out after $TimeoutSeconds s: $($Arguments -join ' ')"
    }

    return [pscustomobject]@{
        ExitCode = $process.ExitCode
        Output = $stdout
        Error = $stderr
    }
}

function Start-Hold {
    param([string[]]$Arguments)

    $stdout = Join-Path $script:scratch ("hold-" + [guid]::NewGuid().ToString('N') + ".out")
    $stderr = $stdout + ".err"

    $process = Start-Process -FilePath $script:probe -ArgumentList (Format-ArgumentList $Arguments) `
        -NoNewWindow -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr `
        -WorkingDirectory $script:scratch

    # Wait until the probe holds the lock and announced readiness.
    $deadline = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $deadline) {
        if ($process.HasExited) { break }

        if ((Test-Path -LiteralPath $stdout) -and
            ((Get-Content -LiteralPath $stdout -Raw -ErrorAction SilentlyContinue) -match 'READY')) {
            return [pscustomobject]@{ Process = $process; Output = $stdout; Error = $stderr }
        }

        Start-Sleep -Milliseconds 100
    }

    if (-not $process.HasExited) { $process.Kill() }

    throw "InstanceProbe hold did not become ready."
}

# ---------------------------------------------------------------------------------------------
# Locate MSBuild and build the probe
# ---------------------------------------------------------------------------------------------
$scriptDirectory = $PSScriptRoot
$root = Split-Path (Split-Path $scriptDirectory -Parent) -Parent
$probeDirectory = Join-Path $scriptDirectory "bin"
$script:probe = Join-Path $probeDirectory "InstanceProbe.exe"

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) {
    throw "vswhere.exe not found (Visual Studio 2022/2026 is required to build the probe)."
}

$vsPath = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
$msbuild = Join-Path $vsPath "MSBuild\Current\Bin\MSBuild.exe"

Step "Build InstanceProbe"
& $msbuild (Join-Path $scriptDirectory "InstanceProbe\InstanceProbe.csproj") /restore /nologo /v:m `
    /p:Configuration=$Configuration /p:Platform=x86 "/p:OutputPath=$probeDirectory" | Out-Null

if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $script:probe)) {
    throw "Building InstanceProbe failed."
}

Write-Host ("  probe: {0}" -f $script:probe)

$script:scratch = [IO.Path]::GetFullPath((Join-Path $env:TEMP ("funsro-instances-" + [guid]::NewGuid().ToString('N'))))
New-Item -ItemType Directory -Path $script:scratch -Force | Out-Null

# .NET resolves 8.3 short names (C:\Users\RUNNER~1\...) to their long form. Normalize the expected
# paths the same way, otherwise the assertions fail on a GitHub runner.
$home1 = [IO.Path]::GetFullPath((Join-Path $script:scratch "home"))
$savedHomeVariable = $env:FUNSRO_HOME

try {
    # -----------------------------------------------------------------------------------------
    Step "1. Resolve --instance / --user-dir / --home"
    # -----------------------------------------------------------------------------------------
    $result = Invoke-Probe @('paths', '--home', $home1, '--instance', 'Alpha')
    $values = Get-ProbeValues $result.Output

    Assert ($result.ExitCode -eq 0) 'probe runs'
    Assert ($values.HOME -eq $home1) 'HOME equals --home'
    Assert ($values.USER -eq (Join-Path $home1 'Instances\Alpha')) 'USER is <home>\Instances\<name>'
    Assert ($values.INSTANCE -eq 'Alpha') 'INSTANCE is Alpha'

    $customUser = [IO.Path]::GetFullPath((Join-Path $script:scratch "custom-user"))
    $result = Invoke-Probe @('paths', '--home', $home1, '--instance', 'Alpha', '--user-dir', $customUser)
    $values = Get-ProbeValues $result.Output
    Assert ($values.USER -eq $customUser) '--user-dir takes precedence over --instance'

    $result = Invoke-Probe @('paths', '--home', $home1, '--instance', 'Bad/Name')
    Assert ($result.ExitCode -ne 0) 'instance name with "/" is rejected'
    $result = Invoke-Probe @('paths', '--home', $home1, '--instance', 'Alpha', '--copy-from', '../other')
    Assert ($result.ExitCode -ne 0) 'copy source cannot escape instance scope'


    # -----------------------------------------------------------------------------------------
    Step "2. Seed from a legacy profile (User\Default.rs)"
    # -----------------------------------------------------------------------------------------
    $legacyUser = Join-Path $home1 'User'
    $legacyProfileDirectory = Join-Path $legacyUser 'Default'
    New-Item -ItemType Directory -Path $legacyProfileDirectory -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $legacyUser 'Default.rs') -Value 'FunSro.Language{en_US}' -Encoding ascii
    Set-Content -LiteralPath (Join-Path $legacyProfileDirectory 'autologin.data') -Value 'legacy-login' -Encoding ascii
    Set-Content -LiteralPath (Join-Path $legacyProfileDirectory 'TN_CharLegacy.rs') -Value 'FunSro.Probe{legacy-player}' -Encoding ascii

    $result = Invoke-Probe @('prepare', '--home', $home1, '--instance', 'Alpha', '--copy-from', 'Default')
    $alphaDirectory = Join-Path $home1 'Instances\Alpha'

    Assert ($result.ExitCode -eq 0) 'prepare Alpha succeeds'
    Assert (Test-Path -LiteralPath (Join-Path $alphaDirectory 'Profiles.rs')) 'Profiles.rs is created'
    Assert ((Get-Content -LiteralPath (Join-Path $alphaDirectory 'Profiles.rs') -Raw) -match 'FunSro\.SelectedProfile\{Alpha\}') 'Profiles.rs selects Alpha'
    Assert (Test-Path -LiteralPath (Join-Path $alphaDirectory '.instance.lock')) '.instance.lock is created'
    Assert ((Get-Content -LiteralPath (Join-Path $alphaDirectory 'Alpha.rs') -Raw) -match 'FunSro.Language\{en_US\}') 'Alpha.rs is copied from User\Default.rs'
    Assert (-not (Test-Path -LiteralPath (Join-Path $alphaDirectory 'Alpha\autologin.data'))) 'account credentials are not cloned'
    Assert (Test-Path -LiteralPath (Join-Path $alphaDirectory 'Alpha\TN_CharLegacy.rs')) 'per-character config is copied'

    # -----------------------------------------------------------------------------------------
    $result = Invoke-Probe @('prepare', '--home', $home1, '--instance', 'FreshAccount')
    Assert (-not (Test-Path -LiteralPath (Join-Path $home1 'Instances\FreshAccount\FreshAccount\autologin.data'))) 'fresh account does not inherit credentials'
    Assert (-not (Test-Path -LiteralPath (Join-Path $home1 'Instances\FreshAccount\FreshAccount\TN_CharLegacy.rs'))) 'fresh account does not implicitly inherit character skills/area'
    Step "3. Directory lock: a second instance must be rejected"
    # -----------------------------------------------------------------------------------------
    $hold = Start-Hold @('hold', '--home', $home1, '--instance', 'Alpha', '--hold', '8')

    try {
        $result = Invoke-Probe @('prepare', '--home', $home1, '--instance', 'Alpha', '--copy-from', 'Default')
        Assert ($result.ExitCode -ne 0) 'second prepare is rejected while Alpha runs'
        Assert ($result.Error -match 'instance') 'error message mentions the other instance'
    }
    finally {
        if (-not $hold.Process.HasExited) {
            $hold.Process.WaitForExit(15000) | Out-Null
        }
        if (-not $hold.Process.HasExited) { $hold.Process.Kill() }
        Remove-Item -LiteralPath $hold.Output, $hold.Error -Force -ErrorAction SilentlyContinue
    }

    $result = Invoke-Probe @('prepare', '--home', $home1, '--instance', 'Alpha', '--copy-from', 'Default')
    Assert ($result.ExitCode -eq 0) 'prepare works again after the other instance exited'

    # -----------------------------------------------------------------------------------------
    Step "4. Clone an instance with --copy-from"
    # -----------------------------------------------------------------------------------------
    $result = Invoke-Probe @('prepare', '--home', $home1, '--instance', 'Beta', '--copy-from', 'Alpha')
    $betaDirectory = Join-Path $home1 'Instances\Beta'

    Assert ($result.ExitCode -eq 0) 'prepare Beta --copy-from Alpha succeeds'
    Assert (Test-Path -LiteralPath (Join-Path $betaDirectory 'Beta.rs')) 'Beta.rs is created'
    Assert ((Get-Content -LiteralPath (Join-Path $betaDirectory 'Beta.rs') -Raw) -match 'FunSro.Language\{en_US\}') 'Beta.rs has the content of Alpha'
    Assert (Test-Path -LiteralPath (Join-Path $betaDirectory 'Beta\TN_CharLegacy.rs')) 'per-character config of Alpha is copied to Beta'
    Assert ((Get-Content -LiteralPath (Join-Path $betaDirectory 'Profiles.rs') -Raw) -match 'FunSro\.Profiles\{Beta\}') 'Beta has its own Profiles.rs'

    # -----------------------------------------------------------------------------------------
    Step "5. Config survives a malformed file"
    # -----------------------------------------------------------------------------------------
    $broken = Join-Path $script:scratch "broken.rs"
    [IO.File]::WriteAllText($broken, "FunSro.Probe{still-readable}`r`nBrokenLineWithoutBraces`r`n{FunSro.Other}", [Text.Encoding]::ASCII)

    $result = Invoke-Probe @('config', $broken)
    Assert ($result.ExitCode -eq 0) 'Config does not throw on a malformed file'
    Assert ($result.Output -match 'PROBE=still-readable') 'valid lines are still read'

    # -----------------------------------------------------------------------------------------
    Step "6. FUNSRO_HOME and the App\<id>\ location"
    # -----------------------------------------------------------------------------------------
    $result = Invoke-Probe @('paths', '--instance', 'Gamma') -Environment @{ FUNSRO_HOME = $home1 }
    $values = Get-ProbeValues $result.Output
    Assert ($values.HOME -eq $home1) 'FUNSRO_HOME is used as home'
    Assert ($values.USER -eq (Join-Path $home1 'Instances\Gamma')) 'instance lives below FUNSRO_HOME'

    $fakeHome = [IO.Path]::GetFullPath((Join-Path $script:scratch "fake-home"))
    $fakeApp = Join-Path $fakeHome 'App\abcd1234'
    New-Item -ItemType Directory -Path $fakeApp -Force | Out-Null
    Copy-Item -Path (Join-Path $probeDirectory '*') -Destination $fakeApp -Recurse -Force

    # Run the probe from ...\App\<id>\ so it has to derive the home directory from its location.
    $result = Invoke-Probe @('paths') -Environment @{ FUNSRO_HOME = '' } `
        -Executable (Join-Path $fakeApp 'InstanceProbe.exe') -WorkingDirectory $fakeApp
    $values = Get-ProbeValues $result.Output

    Assert ($result.ExitCode -eq 0) 'probe runs from App\<id>'
    Assert ($values.HOME -eq $fakeHome) 'home is the parent of App when running from App\<id>'
    Assert ($values.USER -eq (Join-Path $fakeHome 'User')) 'default User directory sits next to App'

    # -----------------------------------------------------------------------------------------
    Step "7. Real data is untouched"
    # -----------------------------------------------------------------------------------------
    $buildDirectory = Join-Path $root "Build"
    Assert ((Test-Path -LiteralPath (Join-Path $buildDirectory 'Instances')) -eq $buildInstancesExisted) 'Existing Build\Instances directory state preserved'
}
finally {
    $env:FUNSRO_HOME = $savedHomeVariable
    Get-Process InstanceProbe -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

    if ($KeepTemp) {
        Write-Host ""
        Write-Host ("Temporary directory kept: {0}" -f $script:scratch) -ForegroundColor Yellow
    }
    else {
        Remove-Item -LiteralPath $script:scratch -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host ""
if ($script:failures.Count -eq 0) {
    Write-Host ("INSTANCE TEST PASSED ({0} checks)" -f $script:checks) -ForegroundColor Green
    exit 0
}

Write-Host ("INSTANCE TEST FAILED ({0}/{1})" -f $script:failures.Count, $script:checks) -ForegroundColor Red
foreach ($failure in $script:failures) {
    Write-Host ("  - " + $failure) -ForegroundColor Red
}

exit 1
