<#
.SYNOPSIS
    Minimal HTTP/1.1 file server used by the Phase 6 updater end-to-end test.

.DESCRIPTION
    Serves the files of -Root over http://localhost:<port>/ (TcpListener, no URL ACL or admin
    rights required). Writes the actual port to -ReadyFile as soon as it is listening.

    The updater accepts http only for loopback addresses, so this server is enough to exercise
    the real download path (manifest fetch, SHA-256 verification, staging, apply script).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Root,
    [Parameter(Mandatory = $true)][string]$ReadyFile,
    [string]$LogPath,
    [int]$Port = 0
)

$ErrorActionPreference = 'Stop'

$Root = (Resolve-Path -LiteralPath $Root).Path
$listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $Port)
$listener.Start()

$actualPort = ([System.Net.IPEndPoint]$listener.LocalEndpoint).Port
Set-Content -LiteralPath $ReadyFile -Value $actualPort -Encoding ASCII

try
{
    while ($true)
    {
        $client = $listener.AcceptTcpClient()

        try
        {
            $stream = $client.GetStream()
            $reader = [System.IO.StreamReader]::new($stream, [System.Text.Encoding]::ASCII, $false, 1024, $true)

            $requestLine = $reader.ReadLine()
            while ($true)
            {
                $line = $reader.ReadLine()
                if ($null -eq $line -or $line -eq '')
                {
                    break
                }
            }

            if ([string]::IsNullOrWhiteSpace($requestLine))
            {
                continue
            }

            $parts = $requestLine.Split(' ')
            $requestPath = $parts[1].Split('?')[0].TrimStart('/')
            if ([string]::IsNullOrEmpty($requestPath))
            {
                $requestPath = 'latest.json'
            }

            if ($LogPath)
            {
                Add-Content -LiteralPath $LogPath -Value $requestPath -Encoding ASCII
            }

            $filePath = Join-Path $Root $requestPath

            if (Test-Path -LiteralPath $filePath -PathType Leaf)
            {
                $body = [System.IO.File]::ReadAllBytes($filePath)
                $header = "HTTP/1.1 200 OK`r`nContent-Type: application/octet-stream`r`nContent-Length: $($body.Length)`r`nConnection: close`r`n`r`n"
            }
            else
            {
                $body = [System.Text.Encoding]::ASCII.GetBytes('not found')
                $header = "HTTP/1.1 404 Not Found`r`nContent-Type: text/plain`r`nContent-Length: $($body.Length)`r`nConnection: close`r`n`r`n"
            }

            $headerBytes = [System.Text.Encoding]::ASCII.GetBytes($header)
            $stream.Write($headerBytes, 0, $headerBytes.Length)
            $stream.Write($body, 0, $body.Length)
            $stream.Flush()
        }
        catch
        {
            # A broken client must not stop the server.
        }
        finally
        {
            $client.Close()
        }
    }
}
finally
{
    $listener.Stop()
}
