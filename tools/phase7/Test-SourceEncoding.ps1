<#
.SYNOPSIS
    Checks that every tracked text file is valid UTF-8 and free of double-encoded (mojibake) text.

.DESCRIPTION
    Phase 7 cleanup helper. The source tree mixes files written by the original authors (ASCII /
    UTF-8) with files ported from Update-clean. A file saved as Windows-1252 while containing
    Vietnamese text, or a UTF-8 file read as Windows-1252 and saved again, produces "mojibake"
    (e.g. a sequence that should be "Do" becomes two Latin-1 characters).

    Three checks are performed:
      1. Strict UTF-8 decode. Invalid byte sequences mean the file is not UTF-8 (ANSI or a
         half-broken conversion) and will be decoded with the ANSI code page by the C# compiler.
      2. Mojibake sequences that never occur in correct Vietnamese text: a Latin-1 letter
         (U+00C0..U+00FE) immediately followed by a C1/C2 punctuation or control character, or the
         three byte signatures of a double-encoded "a" with diacritics.
      3. A BOM-less PowerShell script containing non-ASCII bytes. Windows PowerShell 5.1 decodes
         such a file with the ANSI code page, so a UTF-8 dash or quote becomes mojibake in the
         strings the script prints or writes. Keep the script pure ASCII or save it with a BOM.

    The patterns are built from code points so this script itself stays pure ASCII and can be
    parsed correctly by Windows PowerShell 5.1 (which reads BOM-less scripts as ANSI).

.PARAMETER Root
    Directory to scan. Defaults to the FunSro root (the parent of the tools folder).

.PARAMETER Include
    Additional file extensions to scan. Defaults to .cs, .ps1, .md and .json.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\phase7\Test-SourceEncoding.ps1
#>
[CmdletBinding()]
param(
    [string]$Root,
    [string[]]$Include = @('*.cs', '*.ps1', '*.md', '*.json')
)

$ErrorActionPreference = 'Stop'

if (-not $Root)
{
    $Root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
}

$Root = (Resolve-Path -LiteralPath $Root).Path

# A mojibake pair is a Latin-1 letter immediately followed by a C1/C2 character. Correct
# Vietnamese text never produces that combination, while UTF-8 bytes read as Windows-1252 do.
$latinRange = '[' + [char]0x00C0 + '-' + [char]0x00FE + ']'
$c1c2Range = '[' + [char]0x0080 + '-' + [char]0x00BF + [char]0x2018 + '-' + [char]0x201D +
    [char]0x20AC + [char]0x2122 + ']'
$mojibakePattern = New-Object System.Text.RegularExpressions.Regex(
    ($latinRange + $c1c2Range),
    [System.Text.RegularExpressions.RegexOptions]::Compiled
)

# A double encoded ellipsis / quote / bullet leaves the same signature: a Latin-1 letter followed
# by one of the punctuation characters below (already covered by the range above).

$strictUtf8 = New-Object System.Text.UTF8Encoding($false, $true)

$files = foreach ($pattern in $Include)
{
    Get-ChildItem -LiteralPath $Root -Recurse -File -Filter $pattern |
        # Generated output only: build intermediates, release folders, probe artifacts and rendered
        # documents. A checkout that has run a release contains tens of thousands of copies there and
        # they are not source.
        Where-Object { $_.FullName -notmatch '\\(obj|bin|build-logs|dist|artifacts|output)\\' }
}

$files = $files | Sort-Object FullName -Unique

$invalid = New-Object 'System.Collections.Generic.List[string]'
$garbled = New-Object 'System.Collections.Generic.List[string]'
$ansiScripts = New-Object 'System.Collections.Generic.List[string]'
$scanned = 0

foreach ($file in $files)
{
    $scanned++
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    $path = $file.FullName.Replace($Root + '\', '')

    # Windows PowerShell 5.1 reads a BOM-less script with the ANSI code page. Any non-ASCII byte in
    # such a file is therefore decoded wrongly before the script even runs.
    if ($file.Extension -eq '.ps1' -or $file.Extension -eq '.psm1')
    {
        $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF

        if (-not $hasBom)
        {
            foreach ($byte in $bytes)
            {
                if ($byte -gt 0x7F)
                {
                    $ansiScripts.Add($path)
                    break
                }
            }
        }
    }

    try
    {
        $text = $strictUtf8.GetString($bytes)
    }
    catch
    {
        $invalid.Add($path)

        continue
    }

    if ($text.Length -gt 0 -and $text[0] -eq [char]0xFEFF)
    {
        $text = $text.Substring(1)
    }

    $lineNumber = 0

    foreach ($line in ($text -split "`n"))
    {
        $lineNumber++

        if ($mojibakePattern.IsMatch($line))
        {
            $garbled.Add(('{0}({1}): {2}' -f $path, $lineNumber, $line.Trim()))
        }
    }
}

Write-Host ("Scanned {0} file(s) under {1}" -f $scanned, $Root)

if ($invalid.Count -eq 0 -and $garbled.Count -eq 0 -and $ansiScripts.Count -eq 0)
{
    Write-Host 'SOURCE ENCODING OK' -ForegroundColor Green
    exit 0
}

if ($invalid.Count -gt 0)
{
    Write-Host ''
    Write-Host ("Not valid UTF-8 ({0}):" -f $invalid.Count) -ForegroundColor Red

    foreach ($path in $invalid)
    {
        Write-Host ("  {0}" -f $path)
    }
}

if ($garbled.Count -gt 0)
{
    Write-Host ''
    Write-Host ("Possible mojibake ({0}):" -f $garbled.Count) -ForegroundColor Red

    foreach ($entry in $garbled)
    {
        Write-Host ("  {0}" -f $entry)
    }
}

if ($ansiScripts.Count -gt 0)
{
    Write-Host ''
    Write-Host ("BOM-less PowerShell script with non-ASCII bytes ({0}):" -f $ansiScripts.Count) -ForegroundColor Red
    Write-Host '  Windows PowerShell 5.1 decodes these as ANSI; keep them ASCII or save them with a BOM.'

    foreach ($path in $ansiScripts)
    {
        Write-Host ("  {0}" -f $path)
    }
}

exit 1
