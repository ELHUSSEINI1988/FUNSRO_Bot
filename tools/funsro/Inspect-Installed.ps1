param([string]$InstalledDirectory = 'E:\SRO\TNBot-full-2.11.0-app')
$ErrorActionPreference = 'Stop'
# Read only global configuration, extracting this explicit non-secret whitelist.
# Never open autologin.data, account stores, or per-character configuration directories.
$safeKeys = @('TNBot.Game.ClientType', 'TNBot.SilkroadDirectory',
    'TNBot.SilkroadExecutable', 'TNBot.DivisionIndex', 'TNBot.GatewayIndex')
$settings = @(
    Get-ChildItem -LiteralPath (Join-Path $InstalledDirectory 'User') -Force -Filter '*.rs' -File |
        Where-Object { $_.Name -ne 'Profiles.rs' } |
        ForEach-Object {
            foreach ($line in [IO.File]::ReadLines($_.FullName)) {
                $separator = $line.IndexOf('{')
                if ($separator -gt 0 -and $safeKeys -contains $line.Substring(0, $separator)) {
                    [pscustomobject]@{
                        Key = $line.Substring(0, $separator)
                        Value = $line.Substring($separator + 1).TrimEnd('}')
                    }
                }
            }
        }
)
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
ConvertTo-Json -InputObject $settings | Set-Content (Join-Path $root 'docs\funsro\installed-safe-settings.json') -Encoding UTF8
$settings
