param([Parameter(Mandatory=$true)][string]$OutputDirectory, [string]$ClientCatalog)
$ErrorActionPreference = 'Stop'
# Development-only reference export. Windows authentication, SELECT only; never shipped as a runtime DB connection.
$out = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($out) | Out-Null
$connection = New-Object System.Data.SqlClient.SqlConnection 'Server=localhost;Database=SILKROAD_R_SHARD;Integrated Security=True;Application Name=FunSRO ReadOnly Navigation Export;Connect Timeout=5'
function Read-Reference([string]$sql) {
    if ($sql -notmatch '^SELECT ') { throw 'Only fixed SELECT queries are allowed' }
    $command = $connection.CreateCommand(); $command.CommandText = $sql; $command.CommandTimeout = 15
    $reader = $command.ExecuteReader()
    try {
        while ($reader.Read()) {
            $row = [ordered]@{}
            for ($i=0; $i -lt $reader.FieldCount; $i++) { $row[$reader.GetName($i)] = $(if ($reader.IsDBNull($i)) { $null } else { $reader.GetValue($i) }) }
            [pscustomobject]$row
        }
    } finally { $reader.Dispose(); $command.Dispose() }
}
function DiscoverNavigationLinks {
    $tables = @('_RefTeleport','_RefTeleLink','_RefOptionalTeleport','_RefObjCommon','Tab_RefNest','Tab_RefTactics','Tab_RefHive')
    $schema = @(Read-Reference "SELECT TABLE_NAME,COLUMN_NAME,DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA='dbo' AND TABLE_NAME IN ('_RefTeleport','_RefTeleLink','_RefOptionalTeleport','_RefObjCommon','Tab_RefNest','Tab_RefTactics','Tab_RefHive') ORDER BY TABLE_NAME,ORDINAL_POSITION")
    foreach ($table in $tables) { if ($table -notin $schema.TABLE_NAME) { throw "Required reference schema missing: $table" } }
    # SQL PosY is height; expose explicit axis names. A reference-enabled object is not proof of a live spawn.
    $gates = @(Read-Reference 'SELECT t.*,o.TypeID1,o.TypeID2,o.TypeID3,o.TypeID4,o.Service AS ObjectService FROM dbo._RefTeleport t LEFT JOIN dbo._RefObjCommon o ON o.ID=t.AssocRefObjID ORDER BY t.ID')
    foreach ($gate in $gates) { $gate | Add-Member NoteProperty RuntimeAvailability 'UNVERIFIED'; $gate | Add-Member NoteProperty RuntimeUID $null }
    $links = @(Read-Reference 'SELECT * FROM dbo._RefTeleLink ORDER BY OwnerTeleport,TargetTeleport')
    $optional = @(Read-Reference 'SELECT * FROM dbo._RefOptionalTeleport ORDER BY ID')
    $spawns = @(Read-Reference 'SELECT t.ID AS GateID,t.AssocRefObjID,n.dwNestID,n.dwTacticsID,n.nRegionDBID,n.fLocalPosX,n.fLocalPosY AS Height,n.fLocalPosZ,n.dwMaxTotalCount,n.btFlag,n.btRespawn,h.GameWorldID FROM dbo._RefTeleport t LEFT JOIN dbo.Tab_RefTactics a ON a.dwObjID=t.AssocRefObjID LEFT JOIN dbo.Tab_RefNest n ON n.dwTacticsID=a.dwTacticsID LEFT JOIN dbo.Tab_RefHive h ON h.dwHiveID=n.dwHiveID ORDER BY t.ID,n.dwNestID')
    [ordered]@{ SchemaVersion=1; GeneratedUtc=[DateTime]::UtcNow.ToString('o'); Source='SILKROAD_R_SHARD read-only references'; SqlAxes='GenPos_X=local X; GenPos_Y=height; GenPos_Z=local horizontal Y'; Schema=$schema; Gates=$gates; Links=$links; OptionalTeleports=$optional; ReferenceSpawns=$spawns; LiveEvidence=$false }
}
try {
    $connection.Open()
    $catalog = DiscoverNavigationLinks
    $path = Join-Path $out 'server-gate-catalog.json'
    $catalog | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $path -Encoding UTF8
    if ($ClientCatalog) {
        $client = Get-Content -LiteralPath $ClientCatalog -Raw | ConvertFrom-Json
        $differences = @()
        foreach ($gate in @($catalog.Gates | Where-Object Service -eq 1)) {
            $matches = @($client.gates | Where-Object ID -eq $gate.ID)
            if ($matches.Count -ne 1) { $differences += "Gate $($gate.ID): missing/duplicate client reference"; continue }
            $g = $matches[0]
            $regionBits = ([int]$gate.GenRegionID -band 65535)
            if ($g.AssocRefObjId -ne $gate.AssocRefObjID -or $g.region -ne $regionBits -or $g.localX -ne $gate.GenPos_X -or $g.localY -ne $gate.GenPos_Z -or $g.height -ne $gate.GenPos_Y) { $differences += "Gate $($gate.ID): object/region/coordinates differ" }
        }
        $serverOnlyLinks = @($catalog.Links | Where-Object { $link=$_; -not @($client.links | Where-Object { $_.OwnerTeleport -eq $link.OwnerTeleport -and $_.TargetTeleport -eq $link.TargetTeleport }).Count })
        $duplicates = @($catalog.Links | Group-Object OwnerTeleport,TargetTeleport | Where-Object Count -gt 1 | Select-Object Name,Count)
        [ordered]@{ GateDifferences=$differences; ServerOnlyLinks=$serverOnlyLinks; DuplicateServerPairs=$duplicates; ClientResources=$client.resources; RuntimeAvailability='UNVERIFIED'; SqlPresenceIsNotSpawnEvidence=$true } | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $out 'client-server-comparison.json') -Encoding UTF8
        Write-Output "Comparison: gate differences=$($differences.Count); server-only pairs=$($serverOnlyLinks.Count); duplicate server pairs=$($duplicates.Count)"
    }
    Get-FileHash -LiteralPath $path -Algorithm SHA256 | Select-Object Hash | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $out 'server-catalog-sha256.json') -Encoding UTF8
    Write-Output "Reference gates=$($catalog.Gates.Count); enabled=$(@($catalog.Gates | Where-Object Service -eq 1).Count); links=$($catalog.Links.Count); enabledLinks=$(@($catalog.Links | Where-Object Service -eq 1).Count); live=UNVERIFIED"
} finally { $connection.Dispose() }
