<#
.SYNOPSIS
    Verifies the release updater end to end against a local HTTP feed.

.DESCRIPTION
    Builds tools\phase8\InstanceProbe and drives FunSro.Core.Update.UpdateService:

      * reads latest-<edition>.json from a local HTTP feed,
      * compares the version and rejects a manifest of the other edition,
      * downloads the asset, verifies size + SHA-256,
      * replaces the launcher (single file distribution),
      * extracts App\<id> (folder distribution),
      * rejects a package whose checksum does not match.

    Nothing touches the real installation: every scenario runs in %TEMP%.

    This script is pure ASCII: Windows PowerShell 5.1 reads BOM-less scripts as ANSI, so multi-byte
    Vietnamese text would be tokenized as smart quotes.

.PARAMETER KeepTemp
    Keep the temporary directories for inspection.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\phase8\Test-UpdateFlow.ps1
#>

param(
    [switch]$KeepTemp
)

$ErrorActionPreference = "Stop"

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

function Format-ArgumentList([string[]]$Arguments) {
    return ($Arguments | ForEach-Object {
            if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
        }) -join ' '
}

function Invoke-Probe {
    param(
        [string[]]$Arguments,
        [int]$TimeoutSeconds = 120
    )

    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $script:probe
    $startInfo.Arguments = Format-ArgumentList $Arguments
    $startInfo.WorkingDirectory = $script:scratch
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true

    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $startInfo

    if (-not $process.Start()) {
        throw "Could not start $($startInfo.FileName)"
    }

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

function Get-Values([string]$text) {
    $values = @{}

    foreach ($line in ($text -split "`r?`n")) {
        if ($line -match '^([A-Z0-9_]+)=(.*)$') {
            $values[$Matches[1]] = $Matches[2].Trim()
        }
    }

    return $values
}

function Get-FreePort {
    $listener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = ([System.Net.IPEndPoint]$listener.LocalEndpoint).Port
    $listener.Stop()

    return $port
}

# ---------------------------------------------------------------------------------------------
# Build the probe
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
    /p:Configuration=Release /p:Platform=x86 "/p:OutputPath=$probeDirectory" | Out-Null

if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $script:probe)) {
    throw "Building InstanceProbe failed."
}

Write-Host ("  probe: {0}" -f $script:probe)

# ---------------------------------------------------------------------------------------------
# Fixtures: fake release assets, a manifest and a small HTTP server
# ---------------------------------------------------------------------------------------------
$script:scratch = Join-Path $env:TEMP ("funsro-update-" + [guid]::NewGuid().ToString('N'))
$feed = Join-Path $script:scratch "feed"
$homeSingle = Join-Path $script:scratch "home-single"
$homePortable = Join-Path $script:scratch "home-portable"
$appStaging = Join-Path $script:scratch "app-staging"

New-Item -ItemType Directory -Path $feed, $homeSingle, $homePortable, $appStaging -Force | Out-Null

$newLauncher = Join-Path $feed "FunSro-full-9.9.9.exe"
[IO.File]::WriteAllText($newLauncher, "NEW-LAUNCHER", [Text.Encoding]::ASCII)

[IO.File]::WriteAllText((Join-Path $appStaging "FunSro.exe"), "NEW-APP", [Text.Encoding]::ASCII)
$newAppZip = Join-Path $feed "FunSro-full-9.9.9-app.zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($appStaging, $newAppZip, [IO.Compression.CompressionLevel]::Optimal, $false)

$singleHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $newLauncher).Hash.ToLowerInvariant()
$singleSize = (Get-Item -LiteralPath $newLauncher).Length
$appHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $newAppZip).Hash.ToLowerInvariant()
$appSize = (Get-Item -LiteralPath $newAppZip).Length
$appId = $appHash.Substring(0, 8)

function Write-Manifest([string]$path, [string]$edition, [string]$singleSha, [string]$appSha) {
    $manifest = [ordered]@{
        schema = 1
        version = "9.9.9"
        edition = $edition
        publishedAt = (Get-Date).ToUniversalTime().ToString('s') + 'Z'
        notes = @('Test release', 'Second note')
        single = [ordered]@{ url = (Split-Path $newLauncher -Leaf); sha256 = $singleSha; size = $singleSize }
        portable = [ordered]@{ url = (Split-Path $newAppZip -Leaf); sha256 = $appSha; size = $appSize }
    }

    [IO.File]::WriteAllText($path, ($manifest | ConvertTo-Json -Depth 6), (New-Object System.Text.UTF8Encoding($false)))
}

Write-Manifest (Join-Path $feed "latest-full.json") "full" $singleHash $appHash
Write-Manifest (Join-Path $feed "latest-lite.json") "lite" $singleHash $appHash
Write-Manifest (Join-Path $feed "latest-bad.json") "full" ('0' * 64) $appHash

$port = Get-FreePort
$prefix = "http://127.0.0.1:$port/"

Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Net;
using System.Threading;

public static class FunSroMiniFeed
{
    private static HttpListener _listener;
    private static string _root;

    public static void Start(string prefix, string root)
    {
        _root = root;
        _listener = new HttpListener();
        _listener.Prefixes.Add(prefix);
        _listener.Start();

        var thread = new Thread(Loop) { IsBackground = true };
        thread.Start();
    }

    private static void Loop()
    {
        while (true)
        {
            HttpListenerContext context;

            try
            {
                context = _listener.GetContext();
            }
            catch
            {
                return;
            }

            var path = context.Request.Url.AbsolutePath.TrimStart('/');
            var file = Path.Combine(_root, path.Replace('/', '\\'));

            if (File.Exists(file))
            {
                var bytes = File.ReadAllBytes(file);
                context.Response.ContentType = file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    ? "application/json"
                    : "application/octet-stream";
                context.Response.ContentLength64 = bytes.Length;
                context.Response.OutputStream.Write(bytes, 0, bytes.Length);
            }
            else
            {
                context.Response.StatusCode = 404;
            }

            context.Response.Close();
        }
    }

    public static void Stop()
    {
        try { _listener.Stop(); } catch { }
    }
}
'@

[FunSroMiniFeed]::Start($prefix, $feed)
Write-Host ("  feed: {0}latest-full.json" -f $prefix)

try {
    # -----------------------------------------------------------------------------------------
    Step "1. Single file: check, download, verify and replace the launcher"
    # -----------------------------------------------------------------------------------------
    [IO.File]::WriteAllText((Join-Path $homeSingle "FunSro.exe"), "OLD-LAUNCHER", [Text.Encoding]::ASCII)
    New-Item -ItemType Directory -Path (Join-Path $homeSingle "Instances\TN3") -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $homeSingle "Instances\TN3\Profiles.rs"), "FunSro.Profiles{TN3}", [Text.Encoding]::ASCII)

    $result = Invoke-Probe @(
        'update', '--home', $homeSingle,
        '--feed', ($prefix + 'latest-full.json'),
        '--edition', 'full', '--mode', 'single',
        '--current', '2.11.0', '--apply'
    )
    $values = Get-Values $result.Output

    Assert ($result.ExitCode -eq 0) 'update check and apply succeed'
    Assert ($values.UPDATE -eq 'available') 'a new version is reported'
    Assert ($values.VERSION -eq '9.9.9') 'manifest version is 9.9.9'
    Assert ($values.APPLIED -eq '9.9.9') 'the package was applied'

    $launcherText = [IO.File]::ReadAllText((Join-Path $homeSingle "FunSro.exe"))
    Assert ($launcherText -eq 'NEW-LAUNCHER') 'the launcher was replaced'

    $backup = Join-Path $homeSingle ("update\backup\FunSro-2.11.0.exe")
    Assert (Test-Path -LiteralPath $backup) 'the previous launcher is backed up'
    Assert (([IO.File]::ReadAllText($backup)) -eq 'OLD-LAUNCHER') 'the backup holds the old launcher'
    Assert (Test-Path -LiteralPath (Join-Path $homeSingle "Instances\TN3\Profiles.rs")) 'Instances are not touched'
    Assert (-not (Test-Path -LiteralPath (Join-Path $homeSingle "update\FunSro-full-9.9.9.exe"))) 'the downloaded package is removed after apply'

    # -----------------------------------------------------------------------------------------
    Step "2. Folder distribution: extract App\<id>"
    # -----------------------------------------------------------------------------------------
    [IO.File]::WriteAllText((Join-Path $homePortable "FunSro.exe"), "TINY", [Text.Encoding]::ASCII)
    New-Item -ItemType Directory -Path (Join-Path $homePortable "App\old") -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $homePortable "App\old\FunSro.exe"), "OLD-APP", [Text.Encoding]::ASCII)
    [IO.File]::WriteAllText((Join-Path $homePortable "App\old\.payload"), "old", [Text.Encoding]::ASCII)

    $result = Invoke-Probe @(
        'update', '--home', $homePortable,
        '--feed', ($prefix + 'latest-full.json'),
        '--edition', 'full', '--mode', 'portable',
        '--current', '2.11.0', '--apply'
    )

    $newApp = Join-Path $homePortable ("App\" + $appId)

    Assert ($result.ExitCode -eq 0) 'portable update succeeds'
    Assert (Test-Path -LiteralPath (Join-Path $newApp "FunSro.exe")) 'the new App\<id> contains the executable'
    Assert (([IO.File]::ReadAllText((Join-Path $newApp "FunSro.exe"))) -eq 'NEW-APP') 'the extracted executable is the new one'
    Assert (([IO.File]::ReadAllText((Join-Path $newApp ".payload"))) -eq $appId) 'the payload marker matches the folder id'
    Assert (([IO.File]::ReadAllText((Join-Path $homePortable "FunSro.exe"))) -eq 'TINY') 'the portable launcher is not replaced'

    # -----------------------------------------------------------------------------------------
    Step "3. Up to date and edition mismatch"
    # -----------------------------------------------------------------------------------------
    $result = Invoke-Probe @(
        'update', '--home', $homeSingle,
        '--feed', ($prefix + 'latest-full.json'),
        '--edition', 'full', '--mode', 'single',
        '--current', '9.9.9'
    )
    Assert ($result.ExitCode -eq 0) 'an up to date build does not fail'
    Assert ($result.Output -match 'UPDATE=none') 'an up to date build reports no update'

    $result = Invoke-Probe @(
        'update', '--home', $homeSingle,
        '--feed', ($prefix + 'latest-full.json'),
        '--edition', 'lite', '--mode', 'single',
        '--current', '2.11.0'
    )
    Assert ($result.ExitCode -ne 0) 'a manifest of the other edition is rejected'
    Assert ($result.Error -match 'edition') 'the rejection mentions the edition'

    # -----------------------------------------------------------------------------------------
    Step "4. A wrong checksum must not touch the launcher"
    # -----------------------------------------------------------------------------------------
    $before = [IO.File]::ReadAllText((Join-Path $homeSingle "FunSro.exe"))

    $result = Invoke-Probe @(
        'update', '--home', $homeSingle,
        '--feed', ($prefix + 'latest-bad.json'),
        '--edition', 'full', '--mode', 'single',
        '--current', '2.11.0', '--apply'
    )

    $after = [IO.File]::ReadAllText((Join-Path $homeSingle "FunSro.exe"))

    Assert ($result.ExitCode -ne 0) 'a wrong SHA-256 fails the update'
    Assert ($result.Error -match 'SHA-256') 'the failure mentions the checksum'
    Assert ($after -eq $before) 'the launcher is unchanged after a failed verification'

    # -----------------------------------------------------------------------------------------
    Step "5. Missing feed"
    # -----------------------------------------------------------------------------------------
    $result = Invoke-Probe @(
        'update', '--home', $homeSingle,
        '--feed', ($prefix + 'missing.json'),
        '--edition', 'full', '--mode', 'single',
        '--current', '2.11.0'
    )
    Assert ($result.ExitCode -ne 0) 'a missing manifest fails with an error'
}
finally {
    [FunSroMiniFeed]::Stop()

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
    Write-Host ("UPDATE TEST PASSED ({0} checks)" -f $script:checks) -ForegroundColor Green
    exit 0
}

Write-Host ("UPDATE TEST FAILED ({0}/{1})" -f $script:failures.Count, $script:checks) -ForegroundColor Red
foreach ($failure in $script:failures) {
    Write-Host ("  - " + $failure) -ForegroundColor Red
}

exit 1
