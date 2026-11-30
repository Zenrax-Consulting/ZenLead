<#
.SYNOPSIS
  Drops and recreates a LocalDB database, then applies all EF Core migrations (T01).
.DESCRIPTION
  Without -Name it resets the database named in the ZenLead.Api user-secret ConnectionStrings:Default, and refuses if that
  connection string is not LocalDB. With -Name it resets that database on (localdb)\mssqllocaldb. The name must be a plain
  identifier (letters, digits, underscores), so a remote server or connection string can never be targeted.
  All data in the database is lost.
.EXAMPLE
  tools\local-env\reset-db.ps1                      # the dev database from user-secrets
.EXAMPLE
  tools\local-env\reset-db.ps1 -Name ZenLeadLocalSeed
#>
[CmdletBinding()]
param(
    [string]$Name,
    [switch]$NoMigrate
)
. "$PSScriptRoot\LocalEnv.Common.ps1"

$instance = $script:LocalDbInstance
if (-not $Name) {
    $cs = (Get-UserSecrets)['ConnectionStrings:Default']
    if (-not $cs) { throw "No -Name given and ConnectionStrings:Default is not in user-secrets. Pass -Name <Database> or run doctor.ps1." }
    $server = Get-ConnectionStringPart $cs @('Server', 'Data Source')
    $Name = Get-ConnectionStringPart $cs @('Database', 'Initial Catalog')
    if (-not $server -or $server -notmatch '^\(localdb\)\\([A-Za-z0-9_]+)$') { throw "Refusing: ConnectionStrings:Default does not point at LocalDB (server '$server'). reset-db only drops LocalDB databases." }
    $instance = $Matches[1]
    if (-not $Name) { throw "ConnectionStrings:Default has no Database= part." }
    Write-Step "No -Name given: using LocalDB database '$Name' from user-secrets ConnectionStrings:Default"
}
if (-not (Test-LocalDbName $Name)) { throw "Refusing database name '$Name': use letters, digits and underscores only (a LocalDB database name, not a connection string)." }
if (@('master', 'model', 'msdb', 'tempdb') -contains $Name.ToLowerInvariant()) { throw "Refusing to drop the system database '$Name'." }

Start-LocalDb $instance

if (Test-LocalDbDatabase $Name $instance) {
    Write-Step "Dropping (localdb)\$instance database '$Name' (closing open connections)"
    Invoke-LocalDbNonQuery "ALTER DATABASE [$Name] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$Name];" $instance | Out-Null
    Write-Ok "Dropped '$Name'"
} else {
    Write-Ok "Database '$Name' did not exist; nothing to drop"
}

$cs = Get-LocalDbConnectionString $Name $instance
if ($NoMigrate) {
    Invoke-LocalDbNonQuery "CREATE DATABASE [$Name];" $instance | Out-Null
    Write-Ok "Created empty database '$Name' (-NoMigrate)"
} else {
    Invoke-EfDatabaseUpdate $cs
    Write-Ok "Database '$Name' recreated and migrated"
}
