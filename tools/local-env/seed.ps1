<#
.SYNOPSIS
  Gives manual testers realistic data (T01): starts the API in the E2E environment against its own LocalDB database,
  seeds a T00 scenario, prints the logins, and leaves the app running for browsing.
.DESCRIPTION
  1. Starts `dotnet run --project ZenLead.Api --no-launch-profile` with ASPNETCORE_ENVIRONMENT=E2E on -ApiPort (5198; T07 Playwright uses 5199),
     database -Database (ZenLeadLocalSeed). Fakes only: fake AI and lead source, Pickup email, Hangfire off, Restricted
     sending to *@example.test. Secrets are generated for this run and passed as environment variables.
  2. POST /api/v1/test/reset (drops and migrates the database; skipped with -Keep), then POST /api/v1/test/seed/<scenario>.
  3. Prints the super admin and workspace logins to the console only (never to a file).
  4. Starts `ng serve` on -SpaPort (4301; T07 uses 4300) proxying to the API, so you sign in at http://localhost:4301.
     -NoServe stops the API after seeding instead.
  Emails (approval, reset links) land as JSON files in .local-env/seed-mail. Background jobs (CSV import, discovery,
  classification, the campaign sender) do not run by themselves in E2E: trigger them with /api/v1/test/jobs/* (see
  docs/testing/local-env.md). Running seed.ps1 again restarts these processes.
.EXAMPLE
  tools\local-env\seed.ps1 -Scenario gate2
.EXAMPLE
  tools\local-env\seed.ps1 -Scenario analytics -NoServe
#>
[CmdletBinding()]
param(
    [ValidateSet('empty', 'gate2', 'inbox', 'analytics')] [string]$Scenario = 'gate2',
    [string]$Database = 'ZenLeadLocalSeed',
    [int]$ApiPort = 5198,
    [int]$SpaPort = 4301,
    [switch]$NoServe,
    [switch]$Keep,
    [int]$TimeoutSeconds = 300
)
. "$PSScriptRoot\LocalEnv.Common.ps1"

if (-not (Test-LocalDbName $Database)) { throw "Invalid database name '$Database'." }

# idempotent: a previous seed run is replaced
Stop-TrackedProcess 'seed-spa'
Stop-TrackedProcess 'seed-api'
Assert-PortFree $ApiPort 'the E2E API'
if (-not $NoServe) {
    Assert-PortFree $SpaPort 'ng serve'
    if (-not (Test-Path (Join-Path $script:ClientDir 'node_modules\@angular\cli\bin\ng.js'))) { throw "ZenLead.Client/node_modules missing. Run: cd ZenLead.Client; npm ci" }
}
Start-LocalDb
if (-not (Test-PortOpen 10000)) { Write-Warn "Azurite is not running: CSV upload will fail in the seeded app" "tools\local-env\start-deps.ps1" }

$envVars = New-E2EEnvironment $Database $ApiPort
$mailDir = Join-Path $script:StateDir 'seed-mail'
$envVars['Email__PickupDirectory'] = $mailDir
$envVars['App__PublicBaseUrl'] = "http://localhost:$SpaPort"
$superEmail = $envVars['SuperAdmin__Email']
$superPassword = $envVars['SuperAdmin__Password']

Write-Step "Starting the API in E2E on http://localhost:$ApiPort (database $Database; builds first)"
$api = Start-TrackedProcess -Name 'seed-api' -FilePath 'dotnet' -ArgumentList @('run', '--project', 'ZenLead.Api', '--no-launch-profile') `
    -Environment $envVars -Ports @($ApiPort)
$base = "http://localhost:$ApiPort/api/v1/test"
Wait-ForHttp "$base/clock" 'E2E API' -TimeoutSeconds $TimeoutSeconds -Process $api -LogName 'seed-api' | Out-Null

$needReset = -not $Keep
if ($Keep -and -not (Test-LocalDbDatabase $Database)) { Write-Step "-Keep given but '$Database' does not exist yet: resetting"; $needReset = $true }
if ($needReset) {
    Write-Step "POST /api/v1/test/reset (drop and migrate $Database)"
    $r = Invoke-Http 'POST' "$base/reset" -TimeoutMs 300000
    if (-not $r -or $r.Status -ne 200) { Show-LogTail 'seed-api'; throw "Reset failed: HTTP $(if ($r) { $r.Status } else { 'no response' }) $(if ($r) { $r.Body })" }
    Write-Ok "Database '$Database' reset"
} else {
    Write-Warn "-Keep: seeding on top of existing data. The super admin keeps the password from the run that created it."
}

Write-Step "POST /api/v1/test/seed/$Scenario"
$r = Invoke-Http 'POST' "$base/seed/$Scenario" -TimeoutMs 120000
if (-not $r -or $r.Status -ne 200) { Show-LogTail 'seed-api'; throw "Seeding failed: HTTP $(if ($r) { $r.Status } else { 'no response' }) $(if ($r) { $r.Body })" }
$seed = $r.Body | ConvertFrom-Json
Write-Ok "Seeded '$($seed.scenario)' (run id $($seed.runId); $(@($seed.leadIds).Count) leads, $(@($seed.companyIds).Count) companies in the main workspace)"

Write-Host ''
Write-Host 'Logins (console only; generated for this run):' -ForegroundColor White
$rows = @()
if ($needReset) { $rows += [pscustomobject]@{ Who = 'Super admin'; Workspace = '-'; Email = $superEmail; Password = $superPassword } }
else { $rows += [pscustomobject]@{ Who = 'Super admin'; Workspace = '-'; Email = $seed.superAdminEmail; Password = '(unchanged from the run that created it)' } }
if ($seed.workspaces) {
    foreach ($prop in $seed.workspaces.PSObject.Properties) {
        $w = $prop.Value
        $rows += [pscustomobject]@{ Who = "Admin ($($prop.Name))"; Workspace = $w.name; Email = $w.adminEmail; Password = $w.adminPassword }
    }
}
$rows | Format-Table -AutoSize | Out-String -Width 220 | Write-Host

if ($NoServe) {
    Stop-TrackedProcess 'seed-api'
    Write-Host "Seeded $Database and stopped the API (-NoServe). Browse it later with: tools\local-env\start-app.ps1 -Database $Database" -ForegroundColor Green
    Write-Host "  (Development reads your user-secrets, so the logins above work but the JWT/secrets differ; that is fine.)" -ForegroundColor DarkGray
    return
}

Write-Step "Starting ng serve on http://localhost:$SpaPort (proxy to the E2E API)"
$ngEnv = @{ 'ASPNETCORE_URLS' = "http://localhost:$ApiPort"; 'ASPNETCORE_HTTPS_PORT' = $null; 'NG_CLI_ANALYTICS' = 'false' }
$spa = Start-TrackedProcess -Name 'seed-spa' -FilePath 'node' -ArgumentList @('node_modules/@angular/cli/bin/ng.js', 'serve', '--port', "$SpaPort", '--proxy-config', 'src/proxy.conf.js') `
    -WorkingDirectory $script:ClientDir -Environment $ngEnv -Ports @($SpaPort)
Wait-ForPort $SpaPort 'ng serve' -TimeoutSeconds $TimeoutSeconds -Process $spa -LogName 'seed-spa'

Write-Host ''
Write-Host "Seeded app running:" -ForegroundColor Green
Write-Host "  Sign in    http://localhost:$SpaPort   (with a login above)"
Write-Host "  API        http://localhost:$ApiPort   (E2E, test endpoints at /api/v1/test/*)"
Write-Host "  Emails     $mailDir"
Write-Host "  Stop       tools\local-env\stop-all.ps1"
