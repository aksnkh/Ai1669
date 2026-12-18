[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()][string]$Instance = '.',
    [ValidatePattern('^[A-Za-z][A-Za-z0-9_]{0,62}$')][string]$Database = 'Ai1669',
    [switch]$TrustServerCertificate
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\src\CallCenter'
$settings = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
$settings['Data Source'] = $Instance
$settings['Integrated Security'] = $true
$settings['Encrypt'] = $true
$settings['TrustServerCertificate'] = $TrustServerCertificate.IsPresent
$settings['Connect Timeout'] = 8

function Invoke-Ai1669Sql([string]$Catalog, [string]$Sql) {
    $settings['Initial Catalog'] = $Catalog
    $connection = New-Object System.Data.SqlClient.SqlConnection $settings.ConnectionString
    try {
        $connection.Open()
        $command = $connection.CreateCommand()
        $command.CommandText = $Sql
        $command.CommandTimeout = 60
        [void]$command.ExecuteNonQuery()
    } finally { $connection.Dispose() }
}

if ($Database -in @('master','model','msdb','tempdb')) { throw 'Choose an application database.' }
Invoke-Ai1669Sql $Database @'
SELECT TOP (0) Id, Name, Active FROM dbo.ServiceDevices;
SELECT TOP (0) Id, Heard, CityId, InSentences, UpdatedUtc FROM dbo.CityCorrections;
IF EXISTS (
    SELECT 1 FROM (VALUES ('dbo.ServiceDevices'), ('dbo.CityCorrections')) AS t(obj)
    CROSS JOIN (VALUES ('SELECT'), ('INSERT'), ('UPDATE'), ('DELETE')) AS p(perm)
    WHERE ISNULL(HAS_PERMS_BY_NAME(t.obj, 'OBJECT', p.perm), 0) <> 1
) THROW 50001, 'Missing CRUD permissions for the pilot tables.', 1;
'@
dotnet user-secrets set 'ConnectionStrings:Coverage' $settings.ConnectionString --project $project
if ($LASTEXITCODE -ne 0) { throw 'Could not save the connection in User Secrets.' }
Write-Host "Database ready: $Instance / $Database. Restart Stream620 under this Windows account."
