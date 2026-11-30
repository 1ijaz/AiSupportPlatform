<#
.SYNOPSIS
  One-time (re-runnable) local database setup for the AI Support Platform.

.DESCRIPTION
  1. Generates a random password for the app role.
  2. Runs create-database.sql as the "postgres" superuser (psql PROMPTS you for that password).
  3. Stores the app's connection string in .NET user-secrets (outside the repo).
  4. Verifies the app role can log in.

  The generated password is never printed or written to the repository.

.EXAMPLE
  .\infra\postgres\setup-database.ps1
#>
param(
    [int]$Port = 5435,
    [string]$PsqlPath = "C:\Program Files\PostgreSQL\18\bin\psql.exe"
)

$ErrorActionPreference = 'Stop'
$apiProject = Join-Path $PSScriptRoot '..\..\backend\src\AiSupport.Api'

if (-not (Test-Path $PsqlPath)) { throw "psql not found at '$PsqlPath'. Pass -PsqlPath." }

# 1. Cryptographically random password (letters and digits only, to avoid escaping issues).
$bytes = New-Object byte[] 24
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$appPassword = [Convert]::ToBase64String($bytes) -replace '[+/=]', ''

# 2. Create role + database. psql will ask for the *postgres* superuser password.
Write-Host "Creating role and database on localhost:$Port (enter the 'postgres' password when prompted)..." -ForegroundColor Cyan
& $PsqlPath -h localhost -p $Port -U postgres -d postgres -v ON_ERROR_STOP=1 -v "app_password=$appPassword" -f (Join-Path $PSScriptRoot 'create-database.sql')
if ($LASTEXITCODE -ne 0) { throw "psql failed (exit code $LASTEXITCODE)." }

# 3. Save the connection string in user-secrets for the API project.
$connectionString = "Host=localhost;Port=$Port;Database=aisupport;Username=aisupport_app;Password=$appPassword"
dotnet user-secrets set "ConnectionStrings:Default" $connectionString --project $apiProject | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Saving the connection string to user-secrets failed." }

# 4. Verify the new role can connect (PGPASSWORD avoids a second prompt; cleared right after).
$env:PGPASSWORD = $appPassword
try {
    & $PsqlPath -h localhost -p $Port -U aisupport_app -d aisupport -tAc "SELECT 'Connected as ' || current_user || ' to ' || current_database()"
    if ($LASTEXITCODE -ne 0) { throw "Verification login as aisupport_app failed." }
}
finally {
    Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
}

Write-Host "Done. Connection string stored in user-secrets as ConnectionStrings:Default." -ForegroundColor Green
