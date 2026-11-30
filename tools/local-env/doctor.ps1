<#
.SYNOPSIS
  Checks the local prerequisites for ZenLead and prints a pass/fail line with a fix for each (T01).
.DESCRIPTION
  Read-only: changes nothing. Secret values are never printed, only their names (and whether they are long enough).
  Exit code 0 when nothing failed (warnings allowed), 1 otherwise.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\local-env\doctor.ps1
#>
[CmdletBinding()]
param()
. "$PSScriptRoot\LocalEnv.Common.ps1"

$script:failures = 0
$script:warnings = 0
function Fail([string]$m, [string]$fix) { $script:failures++; Write-Bad $m $fix }
function Warn([string]$m, [string]$fix) { $script:warnings++; Write-Warn $m $fix }

Write-Host "ZenLead local doctor ($script:RepoRoot)" -ForegroundColor White
Write-Host ''

# ---- .NET SDK: global.json if present, else the API project's TargetFramework ----
$wantSdk = $null
$globalJson = Join-Path $script:RepoRoot 'global.json'
if (Test-Path $globalJson) {
    $wantSdk = (Get-Content $globalJson -Raw | ConvertFrom-Json).sdk.version
    $wantMajor = [int]($wantSdk.Split('.')[0])
} else {
    $csproj = Get-Content (Join-Path $script:ApiProject 'ZenLead.Api.csproj') -Raw
    if ($csproj -match '<TargetFramework>net(\d+)\.') { $wantMajor = [int]$Matches[1] } else { $wantMajor = 10 }
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Fail ".NET SDK not found" "install the .NET $wantMajor SDK from https://dot.net"
} else {
    $sdks = @(& dotnet --list-sdks | ForEach-Object { ($_ -split ' ')[0] })
    $match = @($sdks | Where-Object { [int]($_.Split('.')[0]) -eq $wantMajor })
    if ($wantSdk -and -not ($sdks -contains $wantSdk)) { Fail ".NET SDK $wantSdk (global.json) not installed; have: $($sdks -join ', ')" "install SDK $wantSdk" }
    elseif ($match.Count -eq 0) { Fail ".NET $wantMajor SDK not installed; have: $($sdks -join ', ')" "install the .NET $wantMajor SDK from https://dot.net" }
    else { Write-Ok ".NET SDK $($match[-1]) (project targets net$wantMajor.0)" }

    $ErrorActionPreference = 'Continue'
    $ef = (& dotnet ef --version 2>$null) | Select-Object -Last 1
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE -ne 0 -or -not $ef) { Fail "dotnet-ef tool not found (reset-db.ps1 and migrations need it)" "dotnet tool install --global dotnet-ef --version $wantMajor.*" }
    elseif ([int]($ef.Trim().Split('.')[0]) -ne $wantMajor) { Warn "dotnet-ef $($ef.Trim()) does not match EF Core $wantMajor" "dotnet tool update --global dotnet-ef --version $wantMajor.*" }
    else { Write-Ok "dotnet-ef $($ef.Trim())" }
}

# ---- Node / npm (Angular 21 needs Node ^20.19 || ^22.12 || >=24) ----
if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    Fail "Node.js not found" "install Node.js 22 LTS or 24 from https://nodejs.org"
} else {
    $nodeV = [version]((& node --version).TrimStart('v'))
    $nodeOk = ($nodeV.Major -eq 20 -and $nodeV.Minor -ge 19) -or ($nodeV.Major -eq 22 -and $nodeV.Minor -ge 12) -or ($nodeV.Major -ge 24)
    $npmV = (& npm --version 2>$null)
    if ($nodeOk) { Write-Ok "Node $nodeV, npm $npmV" } else { Fail "Node $nodeV is not supported by Angular 21 (needs ^20.19, ^22.12 or >=24)" "install Node.js 22 LTS or 24" }
    if (Test-Path (Join-Path $script:ClientDir 'node_modules\@angular\cli')) { Write-Ok "ZenLead.Client/node_modules installed" }
    else { Fail "ZenLead.Client/node_modules missing" "cd ZenLead.Client; npm ci" }
}

# ---- LocalDB ----
$state = Get-LocalDbState
switch ($state) {
    'Running'      { Write-Ok "LocalDB instance '$script:LocalDbInstance' running" }
    'Stopped'      { Warn "LocalDB instance '$script:LocalDbInstance' exists but is stopped (it also starts on first connection)" "sqllocaldb start $script:LocalDbInstance   (start-deps.ps1 does this)" }
    'NotInstalled' { Fail "SqlLocalDB not installed" "install SQL Server Express LocalDB (Visual Studio installer, or https://aka.ms/sqllocaldb)" }
    'Missing'      { Fail "LocalDB instance '$script:LocalDbInstance' not found" "sqllocaldb create $script:LocalDbInstance -s" }
    default        { Warn "LocalDB instance '$script:LocalDbInstance' state: $state" "sqllocaldb start $script:LocalDbInstance" }
}

# ---- Azurite ----
if (Test-PortOpen 10000) { Write-Ok "Azurite (blob) reachable on 10000 ($(Get-PortOwner 10000))" }
elseif (Get-Command azurite -ErrorAction SilentlyContinue) { Warn "Azurite installed but not running (CSV import needs it)" "tools\local-env\start-deps.ps1" }
elseif (Get-Command npx -ErrorAction SilentlyContinue) { Warn "Azurite not running; start-deps.ps1 will run it through npx (first run downloads the azurite package)" "tools\local-env\start-deps.ps1   (or: npm i -g azurite)" }
else { Fail "Azurite not available (no azurite, no npx)" "npm i -g azurite" }

# ---- HTTPS dev certificate ----
$ErrorActionPreference = 'Continue'
& dotnet dev-certs https --check --trust *> $null
$certExit = $LASTEXITCODE
$ErrorActionPreference = 'Stop'
if ($certExit -eq 0) { Write-Ok "ASP.NET Core HTTPS dev certificate is trusted" }
else { Fail "ASP.NET Core HTTPS dev certificate missing or not trusted" "dotnet dev-certs https --trust" }

# ---- user-secrets (names only) ----
Write-Host ''
Write-Host 'user-secrets (ZenLead.Api; names only, values are never printed):' -ForegroundColor White
$secrets = Get-UserSecrets
function Has([string]$k) { return $secrets.ContainsKey($k) -and -not [string]::IsNullOrWhiteSpace($secrets[$k]) }
function SetCmd([string]$k) { return "dotnet user-secrets set `"$k`" `"<value>`" --project ZenLead.Api" }

if (Has 'ConnectionStrings:Default') {
    $server = Get-ConnectionStringPart $secrets['ConnectionStrings:Default'] @('Server', 'Data Source')
    $db = Get-ConnectionStringPart $secrets['ConnectionStrings:Default'] @('Database', 'Initial Catalog')
    if ($server -and $server.ToLowerInvariant().StartsWith('(localdb)')) { Write-Ok "ConnectionStrings:Default (LocalDB database '$db')" }
    else { Warn "ConnectionStrings:Default does not point at LocalDB; reset-db.ps1 will refuse it" "use Server=(localdb)\mssqllocaldb;Database=ZenLead;... for local development" }
} else { Fail "ConnectionStrings:Default missing" "dotnet user-secrets set `"ConnectionStrings:Default`" `"Server=(localdb)\mssqllocaldb;Database=ZenLead;Trusted_Connection=True;`" --project ZenLead.Api" }

foreach ($k in 'Jwt:SigningKey', 'Unsubscribe:SigningKey') {
    if (-not (Has $k)) { Fail "$k missing" "$(SetCmd $k)   (a random string of at least 32 characters)" }
    elseif ([Text.Encoding]::UTF8.GetByteCount($secrets[$k]) -lt 32) { Fail "$k is shorter than 32 bytes (the API refuses to start)" (SetCmd $k) }
    else { Write-Ok $k }
}
foreach ($k in 'Jwt:Issuer', 'Jwt:Audience') { if (Has $k) { Write-Ok $k } else { Fail "$k missing" (SetCmd $k) } }

$aiProvider = 'OpenAI'; if (Has 'Ai:Provider') { $aiProvider = $secrets['Ai:Provider'] }
if ($aiProvider -ieq 'Fake') { Write-Ok "OpenAI:ApiKey not needed (Ai:Provider=Fake)" }
elseif (Has 'OpenAI:ApiKey') { Write-Ok "OpenAI:ApiKey" }
else { Fail "OpenAI:ApiKey missing" "$(SetCmd 'OpenAI:ApiKey')   (or Ai:Provider=Fake for a fake-only machine)" }

foreach ($k in 'SuperAdmin:Email', 'SuperAdmin:Password') {
    if (Has $k) { Write-Ok $k } else { Fail "$k missing (no super admin, so nobody can create a workspace)" "$(SetCmd $k)   (see README, 'Super admin')" }
}

# Email:Provider: user-secrets override appsettings.Development.json ('Log')
$provider = 'Log'; if (Has 'Email:Provider') { $provider = $secrets['Email:Provider'] }
if ($provider -ieq 'SendGrid') {
    Write-Host "   Email:Provider = SendGrid (from user-secrets): real email is sent" -ForegroundColor Yellow
    foreach ($k in 'SendGrid:ApiKey', 'SendGrid:InboundSecret', 'SendGrid:EventWebhook:PublicKey') {
        if (Has $k) { Write-Ok $k } else { Fail "$k missing (required when Email:Provider=SendGrid)" (SetCmd $k) }
    }
    $allow = @($secrets.Keys | Where-Object { $_ -like 'Sending:RecipientAllowList:*' })
    if ($allow.Count -eq 0) { Warn "Sending:RecipientAllowList is empty: Restricted mode mails nobody" "dotnet user-secrets set `"Sending:RecipientAllowList:0`" `"you@example.com`" --project ZenLead.Api" }
    else { Write-Ok "Sending:RecipientAllowList ($($allow.Count) entr$(if ($allow.Count -eq 1) {'y'} else {'ies'}))" }
} else {
    Write-Ok "Email:Provider = $provider (SendGrid keys not needed)"
}

if ((Has 'Sending:Mode') -and $secrets['Sending:Mode'] -ieq 'Live') {
    Warn "Sending:Mode is LIVE in user-secrets: campaign email goes to real prospects" "dotnet user-secrets remove `"Sending:Mode`" --project ZenLead.Api   (Restricted is the default)"
}
$admins = @($secrets.Keys | Where-Object { $_ -like 'Hangfire:AdminEmails:*' })
if ($admins.Count -eq 0) { Warn "Hangfire:AdminEmails not set: no one can open /hangfire or send the ops test email" "dotnet user-secrets set `"Hangfire:AdminEmails:0`" `"you@example.com`" --project ZenLead.Api" }
else { Write-Ok "Hangfire:AdminEmails ($($admins.Count))" }

# ---- ports the dev app uses ----
Write-Host ''
Write-Host 'ports:' -ForegroundColor White
$tracked = @{}; foreach ($e in (Get-TrackedProcesses)) { if (Get-LiveProcess $e) { foreach ($p in $e.ports) { $tracked[[int]$p] = $e.name } } }
foreach ($port in 7242, 5114, 52618) {
    if (-not (Test-PortOpen $port)) { Write-Ok "port $port free" }
    elseif ($tracked.ContainsKey($port)) { Write-Ok "port $port in use by $($tracked[$port]) (started by these scripts)" }
    else { Warn "port $port in use by $(Get-PortOwner $port)" "stop that process, or tools\local-env\stop-all.ps1" }
}

Write-Host ''
if ($script:failures -gt 0) {
    Write-Host "$script:failures problem(s), $script:warnings warning(s). Fix the lines marked $script:MarkBad and run doctor again." -ForegroundColor Red
    exit 1
}
Write-Host "All required checks passed ($script:warnings warning(s))." -ForegroundColor Green
exit 0
