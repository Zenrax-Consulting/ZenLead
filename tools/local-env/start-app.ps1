<#
.SYNOPSIS
  Starts ZenLead locally in the background (T01): the dev app (default) or the published single artifact (-Published).
.DESCRIPTION
  Default: `dotnet run --project ZenLead.Api --launch-profile https` in Development (user-secrets, Log email, Hangfire on).
  The SPA proxy starts `ng serve` on 52618. API: https://localhost:7242 and http://localhost:5114.
  -Database points the dev app at another LocalDB database (default: the one in user-secrets).

  -Published: `ng build`, then `dotnet publish -c Release -o .publish`, then runs .publish/ZenLead.Api.dll on ONE port
  (-Port, default 5200) serving both the SPA (wwwroot) and /api/v1. This is the build T06 and T10 point at.
    -Environment E2E (default): fakes only (AI, lead source, Pickup email to .local-env/published-mail), secrets generated
       per run and passed as environment variables, Hangfire off, the loopback-only /api/v1/test/* endpoints on.
       Database -Database (default ZenLeadPublished), migrated before start.
    -Environment Production: real providers. The caller must already have these environment variables set:
       Jwt__SigningKey, Unsubscribe__SigningKey, OpenAI__ApiKey, SendGrid__ApiKey, SendGrid__InboundSecret,
       SendGrid__EventWebhook__PublicKey, LeadSource__Pdl__ApiKey, SuperAdmin__Email, SuperAdmin__Password.
       Sending:Mode is forced to Restricted; pass Sending__RecipientAllowList__0 to receive campaign mail.
  Processes are tracked in .local-env/pids.json; stop them with stop-all.ps1. Logs: .local-env/logs/.
.EXAMPLE
  tools\local-env\start-app.ps1
.EXAMPLE
  tools\local-env\start-app.ps1 -Published
.EXAMPLE
  tools\local-env\start-app.ps1 -Published -SkipBuild -Port 5201 -Database ZenLeadPerf
#>
[CmdletBinding()]
param(
    [switch]$Published,
    [string]$Database,
    [ValidateSet('E2E', 'Production')] [string]$Environment = 'E2E',
    [int]$Port = 5200,
    [switch]$SkipBuild,
    [int]$TimeoutSeconds = 300
)
. "$PSScriptRoot\LocalEnv.Common.ps1"

function Start-DevApp {
    $running = Get-TrackedProcess 'api'
    if ($running) { Write-Ok "Dev app already running (pid $($running.pid)): https://localhost:52618 (SPA), https://localhost:7242 (API)"; return }
    Assert-PortFree 7242 'the API (https)'
    Assert-PortFree 5114 'the API (http)'
    if (Test-PortOpen 52618) { Write-Warn "Port 52618 is already in use by $(Get-PortOwner 52618); the SPA proxy will reuse whatever answers there" }

    $envVars = @{ 'NG_CLI_ANALYTICS' = 'false' }   # inherited by the ng serve the SPA proxy starts
    if ($Database) {
        $envVars['ConnectionStrings__Default'] = Get-LocalDbConnectionString $Database
        Write-Step "Using LocalDB database '$Database' instead of the user-secrets connection string"
        Start-LocalDb
        if (-not (Test-LocalDbDatabase $Database)) { Invoke-EfDatabaseUpdate $envVars['ConnectionStrings__Default'] }
    }
    if (-not (Test-PortOpen 10000)) { Write-Warn "Azurite is not running: CSV import will fail" "tools\local-env\start-deps.ps1" }

    Write-Step "dotnet run --project ZenLead.Api --launch-profile https (Development; builds first)"
    $p = Start-TrackedProcess -Name 'api' -FilePath 'dotnet' -ArgumentList @('run', '--project', 'ZenLead.Api', '--launch-profile', 'https') `
        -Environment $envVars -Ports @(7242, 5114, 52618)
    # the first request makes the SPA proxy launch `npm start` (ng serve on 52618)
    Wait-ForHttp 'http://localhost:5114/' 'API' -TimeoutSeconds $TimeoutSeconds -Process $p -LogName 'api' | Out-Null
    Wait-ForPort 52618 'ng serve (started by the SPA proxy)' -TimeoutSeconds $TimeoutSeconds -Process $p -LogName 'api'

    Write-Host ''
    Write-Host 'Dev app running:' -ForegroundColor Green
    Write-Host '  SPA        https://localhost:52618   (login page)'
    Write-Host '  API        https://localhost:7242  /  http://localhost:5114   (/scalar for the API reference)'
    Write-Host '  Emails     printed to the API log (Email:Provider=Log): .local-env\logs\api.out.log'
    Write-Host '  Stop       tools\local-env\stop-all.ps1'
}

function Start-PublishedApp {
    $running = Get-TrackedProcess 'api-published'
    if ($running) { Write-Ok "Published app already running (pid $($running.pid)) on port $(($running.ports) -join ','); stop-all.ps1 to restart it"; return }
    Assert-PortFree $Port 'the published app'

    $publishDir = $script:PublishDir
    if (-not $SkipBuild) {
        Invoke-NgBuild   # see LocalEnv.Common.ps1: ng build does not exit by itself here, so it is run and watched separately
        # the esproj would run `npm run build` again during publish (and hang the same way); PublishCommand replaces that
        # step, so publish copies the dist/ just built into wwwroot
        Write-Step "dotnet publish ZenLead.Api -c Release -o .publish (SPA from the ng build above)"
        & dotnet publish (Join-Path $script:ApiProject 'ZenLead.Api.csproj') -c Release -o $publishDir '-p:PublishCommand=rem' '-nodeReuse:false'
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)." }
    }
    $index = Join-Path $publishDir 'wwwroot\index.html'
    if (-not (Test-Path (Join-Path $publishDir 'ZenLead.Api.dll'))) { throw "No publish output in $publishDir. Run without -SkipBuild." }
    if (-not (Test-Path $index)) { throw "Publish output has no wwwroot\index.html: the Angular build was not included." }
    Write-Ok "Publish output: $publishDir (wwwroot\index.html present)"

    if (-not $Database) { $Database = 'ZenLeadPublished' }
    $cs = Get-LocalDbConnectionString $Database
    Start-LocalDb
    Invoke-EfDatabaseUpdate $cs
    if (-not (Test-PortOpen 10000)) { Write-Warn "Azurite is not running: CSV import will fail" "tools\local-env\start-deps.ps1" }

    if ($Environment -eq 'E2E') {
        $envVars = New-E2EEnvironment $Database $Port
        $envVars['Email__PickupDirectory'] = Join-Path $script:StateDir 'published-mail'
        $envVars['App__PublicBaseUrl'] = "http://localhost:$Port"
    } else {
        $required = 'Jwt__SigningKey', 'Unsubscribe__SigningKey', 'OpenAI__ApiKey', 'SendGrid__ApiKey', 'SendGrid__InboundSecret',
                    'SendGrid__EventWebhook__PublicKey', 'LeadSource__Pdl__ApiKey', 'SuperAdmin__Email', 'SuperAdmin__Password'
        $missing = @($required | Where-Object { [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($_, 'Process')) })
        if ($missing.Count -gt 0) { throw "-Environment Production needs these environment variables set first (values are not printed): $($missing -join ', ')" }
        $envVars = @{
            'ASPNETCORE_ENVIRONMENT'     = 'Production'
            'ASPNETCORE_URLS'            = "http://localhost:$Port"
            'ASPNETCORE_HTTPS_PORT'      = $null
            'ConnectionStrings__Default' = $cs
            'Email__Provider'            = 'SendGrid'
            'Ai__Provider'               = 'OpenAI'
            'LeadSource__Provider'       = 'Pdl'
            'Sending__Mode'              = 'Restricted'
            'App__PublicBaseUrl'         = "http://localhost:$Port"
        }
        foreach ($k in 'Jwt__Issuer', 'Jwt__Audience') {
            if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($k, 'Process'))) { $envVars[$k] = 'zenlead-local' }
        }
        Write-Warn "Production mode uses REAL SendGrid, OpenAI and PDL keys; Sending:Mode is forced to Restricted"
    }

    Write-Step "dotnet ZenLead.Api.dll ($Environment) on http://localhost:$Port"
    $p = Start-TrackedProcess -Name 'api-published' -FilePath 'dotnet' -ArgumentList @('ZenLead.Api.dll') -WorkingDirectory $publishDir `
        -Environment $envVars -Ports @($Port)
    $r = Wait-ForHttp "http://localhost:$Port/" 'Published app' -TimeoutSeconds 120 -Process $p -LogName 'api-published'
    if ($r.Status -eq 200 -and $r.Body -match '<app-root') { Write-Ok "GET / serves the SPA (index.html)" }
    else { Write-Warn "GET / returned HTTP $($r.Status) without the SPA shell; check .local-env\logs\api-published.out.log" }

    Write-Host ''
    Write-Host "Published app running ($Environment):" -ForegroundColor Green
    Write-Host "  App        http://localhost:$Port   (SPA and /api/v1 on one port)"
    Write-Host "  Database   (localdb)\mssqllocaldb $Database"
    if ($Environment -eq 'E2E') {
        Write-Host "  Emails     $(Join-Path $script:StateDir 'published-mail') (Pickup, one JSON file per message)"
        Write-Host "  Seed       POST http://localhost:$Port/api/v1/test/seed/gate2   (loopback only; returns the logins)"
    }
    Write-Host '  Stop       tools\local-env\stop-all.ps1'
}

if ($Published) { Start-PublishedApp } else { Start-DevApp }
