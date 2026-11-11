param([string]$InstalledDirectory = $env:FUNSRO_INSPECT_DIR)
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($InstalledDirectory)) {
    throw 'Pass -InstalledDirectory <installed app folder> or set FUNSRO_INSPECT_DIR.'
}

# Read only global configuration, extracting this explicit non-secret whitelist.
# Never open autologin.data, account stores, or per-character configuration directories.
# Keys are matched by suffix so both the current prefix and the legacy one are read.
$safeKeySuffixes = @('Game.ClientType', 'SilkroadDirectory', 'SilkroadExecutable',
    'DivisionIndex', 'GatewayIndex')

$settings = @(
    Get-ChildItem -LiteralPath (Join-Path $InstalledDirectory 'User') -Force -Filter '*.rs' -File |
        Where-Object { $_.Name -ne 'Profiles.rs' } |
        ForEach-Object {
            foreach ($line in [IO.File]::ReadLines($_.FullName)) {
                $separator = $line.IndexOf('{')
                if ($separator -le 0) { continue }

                $key = $line.Substring(0, $separator)
                $parts = $key -split '\.', 2
                if ($parts.Count -eq 2 -and $safeKeySuffixes -contains $parts[1]) {
                    [pscustomobject]@{
                        Key = $key
                        Value = $line.Substring($separator + 1).TrimEnd('}')
                    }
                }
            }
        }
)
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
ConvertTo-Json -InputObject $settings | Set-Content (Join-Path $root 'docs\funsro\installed-safe-settings.json') -Encoding UTF8
$settings
