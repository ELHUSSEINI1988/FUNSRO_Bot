param([string]$KitDirectory)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if(-not $KitDirectory){$KitDirectory=Join-Path $root 'FunSRO_Bot_Brand_Kit'}
$kit=(Resolve-Path -LiteralPath $KitDirectory).Path
$manifest=Get-Content -LiteralPath (Join-Path $kit '05_Documentation\SHA256_MANIFEST.json') -Raw | ConvertFrom-Json
foreach($entry in $manifest){
    $path=[IO.Path]::GetFullPath((Join-Path $kit $entry.path))
    if(-not $path.StartsWith($kit+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Invalid brand-kit path'}
    if((Get-FileHash -LiteralPath $path).Hash -ne $entry.sha256 -or (Get-Item -LiteralPath $path).Length -ne $entry.size){throw ('Brand kit fingerprint mismatch: '+$entry.path)}
}
$legacy=Join-Path $root 'branding\previous-concept'
New-Item -ItemType Directory -Path $legacy -Force | Out-Null
foreach($pair in @(@('Application\FunSro\app.ico','app.ico'),@('Application\FunSro\Resources\app.png','app.png'))){
    $destination=Join-Path $legacy $pair[1]
    if(-not(Test-Path -LiteralPath $destination)){Copy-Item -LiteralPath (Join-Path $root $pair[0]) -Destination $destination}
}
$approved=Join-Path $root 'branding\approved'
New-Item -ItemType Directory -Path $approved -Force | Out-Null
Get-ChildItem -LiteralPath $kit | ForEach-Object {Copy-Item -LiteralPath $_.FullName -Destination $approved -Recurse -Force}
Copy-Item -LiteralPath (Join-Path $kit '02_App_Icons\FunSRO_Bot.ico') -Destination (Join-Path $root 'Application\FunSro\app.ico')
Copy-Item -LiteralPath (Join-Path $kit '02_App_Icons\FunSRO_Icon_256.png') -Destination (Join-Path $root 'Application\FunSro\Resources\app.png')
$runtime=Join-Path $root 'Dependencies\Branding'
New-Item -ItemType Directory -Path $runtime -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $kit '03_Logos\FunSRO_Logo_Horizontal_740.png') -Destination (Join-Path $runtime 'logo.png')
Copy-Item -LiteralPath (Join-Path $kit '04_Splash_and_UI\FunSRO_Splash_1200x675.png') -Destination (Join-Path $runtime 'splash.png')
Copy-Item -LiteralPath (Join-Path $kit '02_App_Icons\FunSRO_Bot.ico') -Destination (Join-Path $runtime 'FunSRO_Bot.ico')
Write-Output ('BRAND_KIT_VERIFIED files='+$manifest.Count+'; previous assets retained; approved assets applied')
