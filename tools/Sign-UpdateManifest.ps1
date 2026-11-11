<#
.SYNOPSIS
    Signs a FunSro update manifest (`latest.json`) with an ECDSA P-256 key.

.DESCRIPTION
    The updater verifies `signature` over a canonical payload built from the manifest fields:

        schemaVersion
        Base64(targetBuildId)
        Base64(displayVersion)
        Base64(packageUrl)
        SHA-256 of the package (upper case)
        packageSize
        Base64(eligibleBuildIds joined with LF)
        Base64(notes joined with LF)

    All eight lines are joined with LF (`\\n`, not CRLF).

    The private key is stored as a small JSON document with the Base64 encoded EC parameters
    (`curve`, `x`, `y`, `d`) so the script works with Windows PowerShell 5.1 as well as
    PowerShell 7. The public key that goes into `User/BotUpdate.json` is derived from it as a
    Base64 SubjectPublicKeyInfo (SPKI) value.

.PARAMETER ManifestPath
    The unsigned manifest. It must contain schemaVersion, targetBuildId, displayVersion,
    packageUrl, packageSha256, packageSize, eligibleBuildIds and notes.

.PARAMETER KeyPath
    The private key file. With -NewKey it is created instead of loaded.

.PARAMETER PublicKeyPath
    Optional file that receives the Base64 SubjectPublicKeyInfo. This is the value for
    `publicKey` in User/BotUpdate.json.

.PARAMETER OutputPath
    The signed manifest. Defaults to `<ManifestPath without extension>.signed.json`.

.PARAMETER NewKey
    Creates a new private key at KeyPath instead of loading it.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\Sign-UpdateManifest.ps1 -ManifestPath latest.json `
        -KeyPath update-key.json -PublicKeyPath update-key.pub -OutputPath latest.signed.json -NewKey

.NOTES
    Keep the private key file out of the repository and never upload it; only the public key
    value is embedded in User/BotUpdate.json.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$ManifestPath,
    [Parameter(Mandatory = $true)][string]$KeyPath,
    [string]$PublicKeyPath,
    [string]$OutputPath,
    [switch]$NewKey
)

$ErrorActionPreference = 'Stop'

# SPKI prefix for an ECDSA P-256 public key:
#   SEQUENCE { SEQUENCE { ecPublicKey, prime256v1 }, BIT STRING { 0x04 || X || Y } }
$spkiPrefix = '3059301306072A8648CE3D020106082A8648CE3D03010703420004'

function Write-TextFile([string]$path, [string]$text) {
    $directory = Split-Path -Parent $path

    if ($directory -and -not (Test-Path -LiteralPath $directory)) {
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
    }

    [IO.File]::WriteAllText($path, $text, (New-Object Text.UTF8Encoding($false)))
}

function ConvertTo-Base64Text([string]$value) {
    if ($null -eq $value) {
        $value = ''
    }

    return [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($value))
}

function Get-SigningPayload($manifest) {
    $lines = @(
        [string]$manifest.schemaVersion
        ConvertTo-Base64Text ([string]$manifest.targetBuildId)
        ConvertTo-Base64Text ([string]$manifest.displayVersion)
        ConvertTo-Base64Text ([string]$manifest.packageUrl)
        ([string]$manifest.packageSha256).ToUpperInvariant()
        [string]$manifest.packageSize
        ConvertTo-Base64Text (@($manifest.eligibleBuildIds) -join "`n")
        ConvertTo-Base64Text (@($manifest.notes) -join "`n")
    )

    return $lines -join "`n"
}

function ConvertTo-Hex([byte[]]$bytes) {
    return ($bytes | ForEach-Object { $_.ToString('X2') }) -join ''
}

function ConvertFrom-Hex([string]$hex) {
    $bytes = New-Object byte[] ($hex.Length / 2)

    for ($index = 0; $index -lt $bytes.Length; $index++) {
        $bytes[$index] = [Convert]::ToByte($hex.Substring($index * 2, 2), 16)
    }

    return $bytes
}

if (-not (Test-Path -LiteralPath $ManifestPath)) {
    throw "Manifest not found: $ManifestPath"
}

$key = [System.Security.Cryptography.ECDsa]::Create(
    [System.Security.Cryptography.ECCurve+NamedCurves]::nistP256
)

try {
    if ($NewKey) {
        $parameters = $key.ExportParameters($true)
        $keyFile = [ordered]@{
            curve = 'nistP256'
            x     = [Convert]::ToBase64String($parameters.Q.X)
            y     = [Convert]::ToBase64String($parameters.Q.Y)
            d     = [Convert]::ToBase64String($parameters.D)
        } | ConvertTo-Json

        Write-TextFile $KeyPath $keyFile
        Write-Host "Created a new ECDSA P-256 private key: $KeyPath"
    }
    elseif (Test-Path -LiteralPath $KeyPath) {
        $saved = Get-Content -LiteralPath $KeyPath -Raw | ConvertFrom-Json

        $parameters = New-Object System.Security.Cryptography.ECParameters
        $parameters.Curve = [System.Security.Cryptography.ECCurve+NamedCurves]::nistP256

        $point = New-Object System.Security.Cryptography.ECPoint
        $point.X = [Convert]::FromBase64String($saved.x)
        $point.Y = [Convert]::FromBase64String($saved.y)

        $parameters.Q = $point
        $parameters.D = [Convert]::FromBase64String($saved.d)

        $key.ImportParameters($parameters)
    }
    else {
        throw "Private key not found: $KeyPath (use -NewKey to create one)"
    }

    $publicParameters = $key.ExportParameters($false)
    $spki = ConvertFrom-Hex ($spkiPrefix + (ConvertTo-Hex $publicParameters.Q.X) + (ConvertTo-Hex $publicParameters.Q.Y))
    $publicKey = [Convert]::ToBase64String($spki)

    if ($PublicKeyPath) {
        Write-TextFile $PublicKeyPath $publicKey
        Write-Host "Wrote the public key to $PublicKeyPath"
    }

    $manifest = Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json
    $payload = Get-SigningPayload $manifest

    $signature = [Convert]::ToBase64String(
        $key.SignData([Text.Encoding]::UTF8.GetBytes($payload), [System.Security.Cryptography.HashAlgorithmName]::SHA256)
    )

    $manifest | Add-Member -NotePropertyName signature -NotePropertyValue $signature -Force

    if (-not $OutputPath) {
        $OutputPath = [IO.Path]::ChangeExtension($ManifestPath, '.signed.json')
    }

    Write-TextFile $OutputPath ($manifest | ConvertTo-Json -Depth 10)

    Write-Host ''
    Write-Host 'Canonical payload:'
    Write-Host $payload
    Write-Host ''
    Write-Host 'Signature:'
    Write-Host $signature
    Write-Host ''
    Write-Host "Signed manifest written to $OutputPath"
    Write-Host 'Add this value to User/BotUpdate.json:'
    Write-Host "  `"publicKey`": `"$publicKey`""
}
finally {
    $key.Dispose()
}
