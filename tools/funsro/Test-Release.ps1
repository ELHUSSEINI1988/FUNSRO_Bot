param([Parameter(Mandatory=$true)][string]$ReleaseDirectory)
$ErrorActionPreference='Stop'
$release=(Resolve-Path -LiteralPath $ReleaseDirectory).Path
$failures=0
function Check($condition,$name){if($condition){Write-Output "PASS $name"}else{Write-Output "FAIL $name";$script:failures++}}
Check ((Get-Item -LiteralPath (Join-Path $release 'FunSRO Bot.exe')).VersionInfo.FileDescription -eq 'FunSRO Bot') 'Public executable FileDescription is FunSRO Bot'
foreach($name in @('FunSro.exe','FunSro.dll','FunSro.Core.dll','Client.Library.dll','FunSro.runtimeconfig.json','FunSro.deps.json','LICENSE','CorrespondingSource.zip','manifest.json')){
    Check (Test-Path -LiteralPath (Join-Path $release $name)) "Runtime dependency / license: $name"
}
$unsafe=@(Get-ChildItem -LiteralPath $release -Recurse -File | Where-Object {$_.Name -eq 'autologin.data' -or $_.FullName -match '\\(Instances|Logs|Exceptions|Backups)\\'})
Check ($unsafe.Count -eq 0) 'No account stores instances logs or backups in release'
Check (@(Get-ChildItem -LiteralPath (Join-Path $release 'User') -Force).Count -eq 0) 'Public User folder is empty'
Check (@(Get-ChildItem (Join-Path $release 'Data\Plugins') -Filter '*.dll').Count -eq 17) '17 plugin-folder DLLs preserved (includes dependencies)'
Check (@(Get-ChildItem (Join-Path $release 'Data\Bots') -Filter '*.dll').Count -eq 7) '7 bot-folder DLLs preserved (includes dependencies)'
foreach($name in @('SECURITY.md','CHANGELOG.md','docs\USER_GUIDE_AR.md','README-FunSRO.txt')){
    Check (Test-Path -LiteralPath (Join-Path $release $name)) "Documentation shipped: $name"
}
$metadata=Get-Content -LiteralPath (Join-Path $release 'release.json') -Raw | ConvertFrom-Json
Check ($metadata.sourceCommit -match '^[0-9a-f]{40}$') 'release.json records the full source commit'
Check (-not [string]::IsNullOrWhiteSpace($metadata.sourceBranch)) 'release.json records the source branch'
Check ($metadata.packagedAtUtc -match '^\d{4}-\d{2}-\d{2}T') 'release.json records the packaging time'
Check ($metadata.sourceDirty -is [bool]) 'release.json records whether the source tree was modified'
Check ((Get-Content -LiteralPath (Join-Path $release 'README-FunSRO.txt') -Raw) -match [regex]::Escape($metadata.sourceCommit)) 'README names the source commit'
Add-Type -AssemblyName System.Drawing
$icon=[Drawing.Icon]::ExtractAssociatedIcon((Join-Path $release 'FunSro.exe'))
try{
    $bitmap=$icon.ToBitmap()
    try{
        $gold=0
        for($x=0;$x -lt $bitmap.Width;$x++){for($y=0;$y -lt $bitmap.Height;$y++){$pixel=$bitmap.GetPixel($x,$y);if($pixel.R -gt 160 -and $pixel.G -gt 110 -and $pixel.B -lt 150){$gold++}}}
        Check ($gold -gt 10) 'Executable embeds the gold F branding icon'
        $bitmap.Save((Join-Path (Split-Path -Parent $PSScriptRoot) '..\artifacts\product-exe-icon.png'))
    }finally{$bitmap.Dispose()}
}finally{$icon.Dispose()}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive=[IO.Compression.ZipFile]::OpenRead((Join-Path $release 'CorrespondingSource.zip'))
try{
    Check (@($archive.Entries | Where-Object {$_.FullName -match '(^|/|\\)autologin\.data$|(^|/|\\)(Instances|Logs|User)(/|\\)'}).Count -eq 0) 'Corresponding source excludes private runtime data'
    Check (@($archive.Entries | Where-Object {$_.FullName -match 'CombatEvidence\.cs$'}).Count -eq 1) 'Corresponding source includes the combat counter fix'
}finally{$archive.Dispose()}
if($failures){throw "$failures release audit failures"}
Write-Output 'FUNSRO_RELEASE_AUDIT_PASS'
