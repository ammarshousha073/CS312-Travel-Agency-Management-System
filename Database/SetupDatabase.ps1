# Create and seed a fresh database. Existing agency tables are protected by CreateTables.sql.
param(
    [string]$Server = '.\SQLEXPRESS',
    [switch]$SkipSampleData
)

$ErrorActionPreference = 'Stop'
if ($Server -match '^\(localdb\)\\(.+)$') {
    & (Join-Path $PSScriptRoot 'StartLocalDB.ps1') -Instance $Matches[1]
}

$scripts = @('CreateDatabase.sql', 'CreateTables.sql')
if (-not $SkipSampleData) {
    $scripts += 'InsertSampleData.sql'
}

Push-Location -LiteralPath $PSScriptRoot
try {
    foreach ($script in $scripts) {
        sqlcmd -S $Server -E -C -b -I -i $script
        if ($LASTEXITCODE -ne 0) {
            throw "$script failed (exit code $LASTEXITCODE)."
        }
    }
}
finally {
    Pop-Location
}
