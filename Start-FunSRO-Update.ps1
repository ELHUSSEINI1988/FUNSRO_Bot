param(
 [Parameter(Mandatory=$true)][ValidateSet('status','apply','rollback','launch-offline')][string]$Mode,
 [Parameter(Mandatory=$true)][string]$Store,
 [Parameter(Mandatory=$true)][string]$TrustedKey,
 [ValidateSet('Stable','Beta')][string]$Channel='Beta',
 [string]$Manifest,[string]$Signature,[string]$Package,[string]$UserData,[string]$CurrentVersion
)
$ErrorActionPreference='Stop'
$exe=Join-Path $PSScriptRoot 'FunSRO Bot.exe'
if(-not(Test-Path -LiteralPath $exe)){throw 'Run this script from the delivered FunSRO product folder.'}
$resultFile=Join-Path ([IO.Path]::GetTempPath()) ('funsro-maintenance-'+[guid]::NewGuid().ToString('N')+'.json')
$parts=@('--local-maintenance','--mode',$Mode,'--store',[IO.Path]::GetFullPath($Store),'--trusted-key',[IO.Path]::GetFullPath($TrustedKey),'--channel',$Channel,'--result',$resultFile)
if($Mode -eq 'apply'){
 foreach($entry in @(@('--manifest',$Manifest),@('--signature',$Signature),@('--package',$Package),@('--user-data',$UserData),@('--current-version',$CurrentVersion))){if(-not $entry[1]){throw ('Required '+$entry[0])};$parts+=$entry}
}
# Windows native command line, paths quoted; never invokes another shell or performs elevation.
$quoted=$parts | ForEach-Object {if($_ -match '["

]'){throw 'Invalid quote/newline in argument'}; '"'+$_.TrimEnd('\')+'"'}
$p=Start-Process -FilePath $exe -ArgumentList $quoted -WorkingDirectory $PSScriptRoot -PassThru
$p.WaitForExit() # Wait only for maintenance host, not an intentionally launched offline preview.
if(-not(Test-Path -LiteralPath $resultFile)){throw 'Maintenance returned no result.'}
$result=Get-Content -LiteralPath $resultFile -Raw | ConvertFrom-Json
if($p.ExitCode -ne 0 -or $result.status -ne 'PASS'){throw ('Maintenance failed: '+$result.type)}
$result
