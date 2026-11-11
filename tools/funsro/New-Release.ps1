param([string]$Name)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Set-Location -LiteralPath $root
$releaseInfo = Get-Content -LiteralPath (Join-Path $root 'version.json') -Raw | ConvertFrom-Json
$version = $releaseInfo.version
if (-not $Name) { $Name = 'FunSRO-' + $version + '-Release-' + (Get-Date -Format yyyyMMdd-HHmmss) }
if($Name -notmatch '^[A-Za-z0-9._-]+$'){throw 'Release name must be a single folder name.'}
$stage=Join-Path $root ('artifacts\ReleaseBuild-'+$Name)
$release=Join-Path $root ('dist\'+$Name)
if((Test-Path $stage) -or (Test-Path $release)){throw 'Use a new release name; existing output is preserved.'}
New-Item -ItemType Directory -Path $stage,$release | Out-Null
# Copy versioned development inputs and reviewed new source, never runtime accounts or logs.
$inputs=& git ls-files --cached --others --exclude-standard
$inputs=$inputs | Where-Object {
    $_ -match '^(Application|Botbases|Library|Plugins|SDUI|Dependencies|branding|tools)/' -or
    $_ -match '^Build/Data/(Languages|Scripts)/' -or
    $_ -match '^(FunSro.sln|Directory.Build.props|Directory.Build.targets|build.ps1|version.json|LICENSE|THIRD_PARTY_NOTICES.*|Start-FunSRO.ps1|Start-FunSRO-Update.ps1)$' -or
    $_ -in @('docs/funsro/UPDATE_ARCHITECTURE.md','docs/funsro/PRODUCT_BASELINE.md')
} | Where-Object { $_ -notmatch '/(bin|obj|Logs|Instances|User)/|(^|/)autologin\.data$|\.user$' }
foreach($relative in $inputs){
    $source=Join-Path $root $relative
    if(-not(Test-Path -LiteralPath $source -PathType Leaf)){continue}
    $destination=Join-Path $stage $relative
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath $source -Destination $destination
}
# Corresponding source snapshot is created before compiling; no binaries, logs or account stores.
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath (Join-Path $release 'CorrespondingSource.zip') -CompressionLevel Optimal
Push-Location $stage
try { & .\build.ps1 -Configuration Release -DoNotStart *> (Join-Path $root 'artifacts\product-build.log'); if($LASTEXITCODE -ne 0){throw 'Isolated build failed; see artifacts/product-build.log.'} }
finally { Pop-Location }
$output=Join-Path $stage 'Build'
Get-ChildItem -LiteralPath $output -File | Where-Object { $_.Extension -in '.exe','.dll','.json','.config' } | ForEach-Object {Copy-Item -LiteralPath $_.FullName -Destination $release}
Copy-Item -LiteralPath (Join-Path $output 'FunSro.exe') -Destination (Join-Path $release 'FunSRO Bot.exe')
Copy-Item -LiteralPath (Join-Path $output 'Data') -Destination (Join-Path $release 'Data') -Recurse
if($Name -match '-Daily-'){
    Set-Content -LiteralPath (Join-Path $release 'Data\DailyLocalRoutesOnly.flag') -Value 'Daily release: bounded local NavMesh only; global and graph fallbacks disabled. Existing Reverse/manual script settings unchanged.' -Encoding utf8
}
New-Item -ItemType Directory -Path (Join-Path $release 'User') | Out-Null
foreach($license in @('LICENSE','THIRD_PARTY_NOTICES.md')){if(Test-Path (Join-Path $root $license)){Copy-Item -LiteralPath (Join-Path $root $license) -Destination $release}}
Copy-Item -LiteralPath (Join-Path $root 'Dependencies\Branding\FunSRO_Bot.ico') -Destination $release
New-Item -ItemType Directory -Path (Join-Path $release 'docs') | Out-Null
Copy-Item -LiteralPath (Join-Path $root 'docs\funsro\UPDATE_ARCHITECTURE.md') -Destination (Join-Path $release 'docs\UPDATE_ARCHITECTURE.md')
Copy-Item -LiteralPath (Join-Path $root 'docs/funsro/PRODUCT_BASELINE.md') -Destination (Join-Path $release 'docs/PRODUCT_BASELINE.md')
Copy-Item -LiteralPath (Join-Path $root 'Start-FunSRO-Update.ps1') -Destination $release
@{product='FunSRO Bot'; version=$releaseInfo.productVersion; engineCompatibilityVersion=$version; buildVersion=$releaseInfo.buildVersion; coreApi='2.11'; configSchema=1; networkUpdatesEnabled=$false; defaultChannel='Beta'} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $release 'release.json') -Encoding utf8
@'
FunSRO Bot - local FunSro / RSBot fork (AGPL-3.0).
Run "FunSRO Bot.exe". FunSro.exe remains a compatibility alias.
Settings and profiles written by older builds are migrated automatically on first start; a copy of each migrated file is kept as "*.rs.legacy-backup".
For safe UI validation: "FunSRO Bot.exe" --offline --instance OfflineReview
No account credentials, game-client files or GameData PK2 archives are shipped.
Requires the Microsoft .NET 8 Desktop Runtime (x86); independent of the reference FunSro installation, not self-contained.
Select your legally owned iSRO-R v234 client directory to load reference data.
Data/Plugins and Data/Bots retain native loader paths. User/ is created empty.
CorrespondingSource.zip contains the editable source used to build this package.
Native engines support all compatible characters. Diagnostic character fixtures are opt-in, hidden by default; no account/test settings are shipped.
Fresh flat installs use LocalAppData/FunSRO Bot; explicit user-dir, populated legacy paths and portable layouts are preserved.
Online updates are disabled. See docs/UPDATE_ARCHITECTURE.md for verified local staging/migration/rollback and remaining publisher/launcher setup.
'@ | Set-Content -LiteralPath (Join-Path $release 'README-FunSRO.txt') -Encoding utf8
Get-ChildItem -LiteralPath $release -Recurse -File | ForEach-Object {
    [pscustomobject]@{path=$_.FullName.Substring($release.Length+1);bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}
} | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $release 'manifest.json') -Encoding utf8
Set-Content -LiteralPath (Join-Path $root 'artifacts\latest-product-release.txt') -Value $release
Write-Output $release
