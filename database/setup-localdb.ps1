$ErrorActionPreference = 'Stop'
$server = 'Server=(localdb)\MSSQLLocalDB;Integrated Security=True;TrustServerCertificate=True'
function Invoke-CoverageScript([string]$database, [string]$sql) {
    $db = New-Object System.Data.SqlClient.SqlConnection "$server;Database=$database"
    try {
        $db.Open()
        $command = $db.CreateCommand()
        $command.CommandText = $sql
        [void]$command.ExecuteNonQuery()
    } finally { $db.Dispose() }
}
Invoke-CoverageScript 'master' "IF DB_ID(N'Ai1669') IS NULL EXEC(N'CREATE DATABASE [Ai1669]')"
Invoke-CoverageScript 'Ai1669' (Get-Content "$PSScriptRoot\coverage.sql" -Raw -Encoding UTF8)
dotnet user-secrets set 'ConnectionStrings:Coverage' "$server;Database=Ai1669" --project "$PSScriptRoot\..\src\CallCenter"
if ($LASTEXITCODE -ne 0) { throw 'Could not configure user secrets.' }
