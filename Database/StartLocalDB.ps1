# Start only the requested LocalDB instance.
param([string]$Instance = 'MSSQLLocalDB')

sqllocaldb start $Instance
if ($LASTEXITCODE -ne 0) {
    throw "LocalDB '$Instance' did not start. Run sqllocaldb info to check the instance."
}
