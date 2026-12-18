<# 
.SYNOPSIS
    Plugin loading test harness for FunSRO Bot ReleaseValidation.
    Runs in a separate 32-bit PowerShell process to avoid BadImageFormatException
    when loading x86 assemblies from a 64-bit host.

.DESCRIPTION
    This script:
    1. Loads each plugin/bot assembly using Assembly.LoadFrom (simulating actual runtime)
    2. Finds all public non-abstract types implementing IPlugin or IBotbase
    3. Attempts Activator.CreateInstance to verify initialization
    4. Returns JSON with discovered plugins/bots and any errors

.NOTES
    Must be run from a 32-bit PowerShell host (SysWOW64) when validating x86 assemblies.
    Requires .NET 8 runtime installed.
#>

param(
    [Parameter(Mandatory=$true)]
    [string]$PluginsDir,

    [Parameter(Mandatory=$true)]
    [string]$BotsDir
)

Add-Type -AssemblyName 'System.Reflection'
Add-Type -AssemblyName 'System.Runtime'

$loadedPlugins = @()
$loadedBots = @()
$errors = @()

function TryLoadAssembly {
    param([string]$AssemblyPath)
    try {
        return [System.Reflection.Assembly]::LoadFrom($AssemblyPath)
    } catch {
        $msg = $_.Exception.Message
        # Filter out expected "incorrect format" errors for 64-bit dependencies
        if ($msg -notmatch "incorrect format|BadImageFormat") {
            $errors += "LOAD_FAILED: $([System.IO.Path]::GetFileName($AssemblyPath)) - $msg"
        }
        return $null
    }
}

function GetPluginTypes {
    param([System.Reflection.Assembly]$Assembly)
    try {
        return $Assembly.GetTypes() | Where-Object { 
            $_.IsPublic -and -not $_.IsAbstract -and $_.GetInterface('FunSro.Core.Plugins.IPlugin') 
        }
    } catch {
        $errors += "GETTYPES_FAILED: $($Assembly.GetName().Name) - $($_.Exception.Message)"
        return @()
    }
}

function GetBotTypes {
    param([System.Reflection.Assembly]$Assembly)
    try {
        return $Assembly.GetTypes() | Where-Object { 
            $_.IsPublic -and -not $_.IsAbstract -and $_.GetInterface('FunSro.Core.Plugins.IBotbase') 
        }
    } catch {
        $errors += "GETTYPES_FAILED: $($Assembly.GetName().Name) - $($_.Exception.Message)"
        return @()
    }
}

function TryCreateInstance {
    param([Type]$Type)
    try {
        return [Activator]::CreateInstance($Type)
    } catch {
        $errors += "CREATEINSTANCE_FAILED: $($Type.FullName) - $($_.Exception.Message)"
        return $null
    }
}

# Process Plugins
foreach ($file in Get-ChildItem -LiteralPath $PluginsDir -Filter '*.dll') {
    $asm = TryLoadAssembly $file.FullName
    if (-not $asm) { continue }

    $types = GetPluginTypes $asm
    foreach ($t in $types) {
        $instance = TryCreateInstance $t
        if ($instance) {
            $loadedPlugins += [pscustomobject]@{
                Assembly = $file.Name
                Type = $t.FullName
                Name = if ($instance.PSObject.Properties['Name']) { $instance.Name } else { $t.Name }
            }
        } else {
            $errors += "CREATEINSTANCE_FAILED: $($file.Name) :: $($t.FullName)"
        }
    }
}

# Process Bots
foreach ($file in Get-ChildItem -LiteralPath $BotsDir -Filter '*.dll') {
    $asm = TryLoadAssembly $file.FullName
    if (-not $asm) { continue }

    $types = GetBotTypes $asm
    foreach ($t in $types) {
        $instance = TryCreateInstance $t
        if ($instance) {
            $loadedBots += [pscustomobject]@{
                Assembly = $file.Name
                Type = $t.FullName
                Name = if ($instance.PSObject.Properties['Name']) { $instance.Name } else { $t.Name }
            }
        } else {
            $errors += "CREATEINSTANCE_FAILED: $($file.Name) :: $($t.FullName)"
        }
    }
}

$result = [pscustomobject]@{
    Plugins = $loadedPlugins
    Bots = $loadedBots
    Errors = $errors
}
$result | ConvertTo-Json -Depth 4