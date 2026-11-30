# Shared helpers for tools/local-env/*.ps1 (T01). Dot-source it: . "$PSScriptRoot\LocalEnv.Common.ps1"
# Windows PowerShell 5.1 compatible: no ?? / ?: / &&, ASCII-only source (status marks are built from char codes).
# Reused by later workstreams (T10 parity, T09 runner), so keep functions generic and side effects explicit.

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = [Text.Encoding]::UTF8 } catch { }

$script:RepoRoot     = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script:ApiProject   = Join-Path $script:RepoRoot 'ZenLead.Api'
$script:InfraProject = Join-Path $script:RepoRoot 'ZenLead.Infrastructure'
$script:ClientDir    = Join-Path $script:RepoRoot 'ZenLead.Client'
$script:StateDir     = Join-Path $script:RepoRoot '.local-env'
$script:LogDir       = Join-Path $script:StateDir 'logs'
$script:PidFile      = Join-Path $script:StateDir 'pids.json'
$script:PublishDir   = Join-Path $script:RepoRoot '.publish'
$script:LocalDbInstance = 'mssqllocaldb'

$script:MarkOk   = [string][char]0x2705   # check mark button
$script:MarkBad  = [string][char]0x274C   # cross mark
$script:MarkWarn = [string][char]0x26A0   # warning sign

function Write-Step([string]$Message) { Write-Host "-> $Message" -ForegroundColor Cyan }
function Write-Ok([string]$Message)   { Write-Host "$script:MarkOk $Message" -ForegroundColor Green }
function Write-Warn([string]$Message, [string]$Fix) {
    Write-Host "$script:MarkWarn  $Message" -ForegroundColor Yellow
    if ($Fix) { Write-Host "     fix: $Fix" -ForegroundColor DarkYellow }
}
function Write-Bad([string]$Message, [string]$Fix) {
    Write-Host "$script:MarkBad $Message" -ForegroundColor Red
    if ($Fix) { Write-Host "     fix: $Fix" -ForegroundColor DarkYellow }
}

# ---------- LocalDB ----------

function Test-LocalDbName([string]$Name) {
    return ($Name -match '^[A-Za-z0-9_]{1,100}$')
}

function Get-LocalDbConnectionString([string]$Database, [string]$Instance = $script:LocalDbInstance) {
    if (-not (Test-LocalDbName $Database)) { throw "Refusing database name '$Database': use letters, digits and underscores only (a LocalDB database name, not a connection string)." }
    return "Server=(localdb)\$Instance;Database=$Database;Trusted_Connection=True;MultipleActiveResultSets=true"
}

function Get-LocalDbState([string]$Instance = $script:LocalDbInstance) {
    $ErrorActionPreference = 'Continue'   # native stderr must not throw (PowerShell 5.1)
    if (-not (Get-Command sqllocaldb -ErrorAction SilentlyContinue)) { return 'NotInstalled' }
    $info = (& sqllocaldb info $Instance 2>&1) | Out-String
    if ($LASTEXITCODE -ne 0) { return 'Missing' }
    if ($info -match 'State:\s+(\w+)') { return $Matches[1] }
    return 'Unknown'
}

function Start-LocalDb([string]$Instance = $script:LocalDbInstance) {
    $state = Get-LocalDbState $Instance
    if ($state -eq 'Running') { Write-Ok "LocalDB '$Instance' already running"; return }
    if ($state -eq 'NotInstalled' -or $state -eq 'Missing') { throw "LocalDB instance '$Instance' not found ($state). Run tools/local-env/doctor.ps1." }
    & sqllocaldb start $Instance | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sqllocaldb start $Instance failed." }
    Write-Ok "Started LocalDB '$Instance'"
}

function Invoke-LocalDbNonQuery([string]$Sql, [string]$Instance = $script:LocalDbInstance) {
    $cn = New-Object System.Data.SqlClient.SqlConnection "Server=(localdb)\$Instance;Database=master;Trusted_Connection=True;Connect Timeout=60"
    try {
        $cn.Open()
        $cmd = $cn.CreateCommand(); $cmd.CommandText = $Sql; $cmd.CommandTimeout = 120
        return $cmd.ExecuteScalar()
    } finally { $cn.Dispose() }
}

function Test-LocalDbDatabase([string]$Database, [string]$Instance = $script:LocalDbInstance) {
    if (-not (Test-LocalDbName $Database)) { throw "Invalid database name '$Database'." }
    $id = Invoke-LocalDbNonQuery "SELECT DB_ID(N'$Database')" $Instance
    return -not ($null -eq $id -or $id -is [DBNull])
}

function Invoke-EfDatabaseUpdate([string]$ConnectionString) {
    Push-Location $script:RepoRoot
    try {
        # dotnet ef builds but does not restore; a fresh clone has no obj/project.assets.json yet
        if (-not (Test-Path (Join-Path $script:InfraProject 'obj\project.assets.json')) -or -not (Test-Path (Join-Path $script:ApiProject 'obj\project.assets.json'))) {
            Write-Step "dotnet restore ZenLead.Api (first build in this checkout)"
            & dotnet restore (Join-Path $script:ApiProject 'ZenLead.Api.csproj')
            if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed (exit $LASTEXITCODE)." }
        }
        Write-Step "dotnet ef database update (migrations from ZenLead.Infrastructure)"
        # keep the console readable: no per-statement SQL log while migrating
        $logKey = 'Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command'
        $savedLog = [Environment]::GetEnvironmentVariable($logKey, 'Process')
        [Environment]::SetEnvironmentVariable($logKey, 'Warning', 'Process')
        try {
            & dotnet ef database update -p $script:InfraProject -s $script:ApiProject --connection $ConnectionString
            if ($LASTEXITCODE -ne 0) { throw "dotnet ef database update failed (exit $LASTEXITCODE)." }
        } finally { [Environment]::SetEnvironmentVariable($logKey, $savedLog, 'Process') }
    } finally { Pop-Location }
}

# ---------- user-secrets (names are printed, values never are) ----------

function Get-UserSecrets {
    $ErrorActionPreference = 'Continue'
    $map = @{}
    $lines = & dotnet user-secrets list --project $script:ApiProject 2>$null
    if ($LASTEXITCODE -ne 0) { return $map }
    foreach ($line in $lines) {
        $i = $line.IndexOf(' = ')
        if ($i -gt 0) { $map[$line.Substring(0, $i).Trim()] = $line.Substring($i + 3) }
    }
    return $map
}

function Get-ConnectionStringPart([string]$ConnectionString, [string[]]$Keys) {
    foreach ($part in $ConnectionString.Split(';')) {
        $kv = $part.Split('=', 2)
        if ($kv.Count -eq 2 -and ($Keys -contains $kv[0].Trim())) { return $kv[1].Trim() }
    }
    return $null
}

# ---------- secrets for the E2E environment (generated per run, never written to disk) ----------

function New-RandomSecret([int]$Bytes = 48) {
    $buf = New-Object byte[] $Bytes
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($buf) } finally { $rng.Dispose() }
    return [Convert]::ToBase64String($buf)
}

function New-E2EEnvironment([string]$Database, [int]$Port) {
    # same shape as the README "E2E environment" section; user-secrets are not read in E2E
    return @{
        'ASPNETCORE_ENVIRONMENT'      = 'E2E'
        'ASPNETCORE_URLS'             = "http://localhost:$Port"
        'ASPNETCORE_HTTPS_PORT'       = $null
        'ConnectionStrings__Default'  = (Get-LocalDbConnectionString $Database)
        'Jwt__SigningKey'             = (New-RandomSecret)
        'Unsubscribe__SigningKey'     = (New-RandomSecret)
        'SendGrid__InboundSecret'     = ([Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N'))
        'SuperAdmin__Email'           = 'platform-admin@example.test'
        'SuperAdmin__Password'        = ('Zl!' + [Guid]::NewGuid().ToString('N') + 'A1')
    }
}

# ---------- tracked processes (.local-env/pids.json) ----------

function Get-TrackedProcesses {
    $list = @()
    if (Test-Path $script:PidFile) {
        $text = Get-Content $script:PidFile -Raw
        if ($text -and $text.Trim()) { foreach ($p in (ConvertFrom-Json $text)) { $list += $p } }
    }
    return ,$list
}

function Save-TrackedProcesses($List) {
    New-Item -ItemType Directory -Force $script:StateDir | Out-Null
    $arr = @($List)
    if ($arr.Count -eq 0) { if (Test-Path $script:PidFile) { Remove-Item $script:PidFile -Force }; return }
    ConvertTo-Json -InputObject $arr -Depth 4 | Set-Content -Path $script:PidFile -Encoding UTF8
}

# the live process for an entry, or $null when it exited or the PID was reused by something else
function Get-LiveProcess($Entry) {
    $p = Get-Process -Id $Entry.pid -ErrorAction SilentlyContinue
    if (-not $p) { return $null }
    try { if ($p.StartTime.ToUniversalTime().ToString('o') -ne $Entry.startedUtc) { return $null } } catch { }
    return $p
}

function Get-TrackedProcess([string]$Name) {
    foreach ($e in (Get-TrackedProcesses)) { if ($e.name -eq $Name -and (Get-LiveProcess $e)) { return $e } }
    return $null
}

function Stop-TrackedProcess([string]$Name) {
    $ErrorActionPreference = 'Continue'
    $keep = @()
    foreach ($e in (Get-TrackedProcesses)) {
        if ($e.name -ne $Name) { $keep += $e; continue }
        $p = Get-LiveProcess $e
        if ($p) {
            & taskkill.exe /PID $e.pid /T /F 2>&1 | Out-Null
            Write-Ok "Stopped $($e.name) (pid $($e.pid), ports $(($e.ports) -join ','))"
        } else {
            Write-Host "   $($e.name) (pid $($e.pid)) was not running" -ForegroundColor DarkGray
        }
    }
    Save-TrackedProcesses $keep
}

# Starts a background process with extra environment variables (restored afterwards, so the caller's session is untouched)
# and logs to .local-env/logs/<name>.*.log. A $null value removes the variable for the child. Not tracked; see below.
function Start-LoggedProcess {
    param(
        [Parameter(Mandatory)] [string]$Name,
        [Parameter(Mandatory)] [string]$FilePath,
        [string[]]$ArgumentList = @(),
        [string]$WorkingDirectory = $script:RepoRoot,
        [hashtable]$Environment = @{}
    )
    New-Item -ItemType Directory -Force $script:LogDir | Out-Null
    $out = Join-Path $script:LogDir "$Name.out.log"
    $err = Join-Path $script:LogDir "$Name.err.log"
    $saved = @{}
    foreach ($k in $Environment.Keys) {
        $saved[$k] = [Environment]::GetEnvironmentVariable($k, 'Process')
        [Environment]::SetEnvironmentVariable($k, $Environment[$k], 'Process')
    }
    # Start-Process -Redirect* makes the child inherit this process's handles, so a caller that captures our output (a
    # runner, a pipe) would hang until the app exits. ShellExecute (no -Redirect*) inherits no handles; cmd does the logging.
    $quoted = @($FilePath) + @($ArgumentList) | ForEach-Object { if ($_ -match '[\s&|<>^]') { "`"$_`"" } else { $_ } }
    $cmdLine = "/s /c `"$($quoted -join ' ') 1> `"$out`" 2> `"$err`"`""
    try {
        $p = Start-Process -FilePath 'cmd.exe' -ArgumentList $cmdLine -WorkingDirectory $WorkingDirectory -WindowStyle Hidden -PassThru
    } finally {
        foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k], 'Process') }
    }
    return $p
}

# Start-LoggedProcess, plus a record in .local-env/pids.json so stop-all.ps1 can stop it.
function Start-TrackedProcess {
    param(
        [Parameter(Mandatory)] [string]$Name,
        [Parameter(Mandatory)] [string]$FilePath,
        [string[]]$ArgumentList = @(),
        [string]$WorkingDirectory = $script:RepoRoot,
        [hashtable]$Environment = @{},
        [int[]]$Ports = @()
    )
    $p = Start-LoggedProcess -Name $Name -FilePath $FilePath -ArgumentList $ArgumentList -WorkingDirectory $WorkingDirectory -Environment $Environment
    $out = Join-Path $script:LogDir "$Name.out.log"
    $list = Get-TrackedProcesses
    $list += [pscustomobject]@{
        name = $Name; pid = $p.Id; startedUtc = $p.StartTime.ToUniversalTime().ToString('o'); ports = @($Ports)
        command = "$FilePath $($ArgumentList -join ' ')"; log = $out
    }
    Save-TrackedProcesses $list
    Write-Ok "Started $Name (pid $($p.Id)); log: $out"
    return $p
}

# ---------- readiness ----------

# true when something accepts connections on the port over IPv4 or IPv6 loopback (ng serve binds "localhost" = ::1)
function Test-PortOpen([int]$Port) {
    foreach ($addr in [Net.IPAddress]::Loopback, [Net.IPAddress]::IPv6Loopback) {
        $c = New-Object Net.Sockets.TcpClient($addr.AddressFamily)
        try {
            $ar = $c.BeginConnect($addr, $Port, $null, $null)
            if ($ar.AsyncWaitHandle.WaitOne(500)) { $c.EndConnect($ar); return $true }
        } catch { } finally { $c.Close() }
    }
    return $false
}

function Get-PortOwner([int]$Port) {
    try {
        $conn = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction Stop | Select-Object -First 1
        $proc = Get-Process -Id $conn.OwningProcess -ErrorAction SilentlyContinue
        if ($proc) { return "$($proc.ProcessName) (pid $($proc.Id))" }
        return "pid $($conn.OwningProcess)"
    } catch { return $null }
}

function Show-LogTail([string]$Name, [int]$Lines = 25) {
    foreach ($suffix in 'out', 'err') {
        $f = Join-Path $script:LogDir "$Name.$suffix.log"
        if ((Test-Path $f) -and (Get-Item $f).Length -gt 0) {
            Write-Host "---- last lines of $f ----" -ForegroundColor DarkGray
            Get-Content $f -Tail $Lines | ForEach-Object { Write-Host "   $_" -ForegroundColor DarkGray }
        }
    }
}

function Wait-ForPort([int]$Port, [string]$What, [int]$TimeoutSeconds = 180, $Process = $null, [string]$LogName = $null) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (Test-PortOpen $Port) { Write-Ok "$What is listening on $Port"; return }
        if ($Process -and $Process.HasExited) {
            if ($LogName) { Show-LogTail $LogName }
            throw "$What exited (code $($Process.ExitCode)) before listening on port $Port."
        }
        Start-Sleep -Milliseconds 1000
    }
    if ($LogName) { Show-LogTail $LogName }
    throw "$What did not listen on port $Port within $TimeoutSeconds s."
}

# Any HTTP status counts as "up". Returns @{ Status; ContentType; Body } or $null on a connection failure.
function Invoke-Http([string]$Method, [string]$Url, [string]$Body = $null, [int]$TimeoutMs = 30000) {
    try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch { }
    $req = [Net.HttpWebRequest]::Create($Url)
    $req.Method = $Method; $req.Timeout = $TimeoutMs; $req.AllowAutoRedirect = $false
    if (-not [string]::IsNullOrEmpty($Body)) {   # [string] turns $null into '', so test for empty
        $bytes = [Text.Encoding]::UTF8.GetBytes($Body)
        $req.ContentType = 'application/json'; $req.ContentLength = $bytes.Length
        $s = $req.GetRequestStream(); $s.Write($bytes, 0, $bytes.Length); $s.Close()
    } elseif ($Method -ne 'GET') { $req.ContentLength = 0 }
    try { $resp = $req.GetResponse() }
    catch [Net.WebException] {
        if ($_.Exception.Response) { $resp = $_.Exception.Response } else { return $null }
    }
    try {
        $reader = New-Object IO.StreamReader($resp.GetResponseStream())
        return @{ Status = [int]$resp.StatusCode; ContentType = $resp.ContentType; Body = $reader.ReadToEnd() }
    } finally { $resp.Close() }
}

function Wait-ForHttp([string]$Url, [string]$What, [int]$TimeoutSeconds = 180, $Process = $null, [string]$LogName = $null) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        $r = Invoke-Http 'GET' $Url -TimeoutMs 5000
        if ($r) { Write-Ok "$What answers at $Url (HTTP $($r.Status))"; return $r }
        if ($Process -and $Process.HasExited) {
            if ($LogName) { Show-LogTail $LogName }
            throw "$What exited (code $($Process.ExitCode)) before answering at $Url."
        }
        Start-Sleep -Milliseconds 1500
    }
    if ($LogName) { Show-LogTail $LogName }
    throw "$What did not answer at $Url within $TimeoutSeconds s."
}

function Assert-PortFree([int]$Port, [string]$What) {
    if (Test-PortOpen $Port) {
        $owner = Get-PortOwner $Port
        throw "Port $Port (for $What) is already in use by $owner. Run tools/local-env/stop-all.ps1, or stop that process, or pick another port."
    }
}

# ---------- Angular production build ----------

# Runs `ng build` (production) in ZenLead.Client and returns when the build is done.
# On this machine (Angular 21, Node 24, Windows) ng build writes dist/ and prints "Output location:" but its process never
# exits: the esbuild service child (esbuild.exe --service --ping) keeps node alive. `dotnet publish` hangs on it too. So this
# waits for the success line (or the process exiting), gives it a grace period, then stops the leftover process tree.
function Invoke-NgBuild([int]$TimeoutSeconds = 600, [int]$GraceSeconds = 10) {
    if (-not (Test-Path (Join-Path $script:ClientDir 'node_modules\@angular\cli\bin\ng.js'))) { throw "ZenLead.Client/node_modules missing. Run: cd ZenLead.Client; npm ci" }
    Write-Step "ng build (production) in ZenLead.Client"
    $p = Start-LoggedProcess -Name 'ng-build' -FilePath 'node' -ArgumentList @('node_modules/@angular/cli/bin/ng.js', 'build') `
        -WorkingDirectory $script:ClientDir -Environment @{ 'NG_CLI_ANALYTICS' = 'false' }
    $out = Join-Path $script:LogDir 'ng-build.out.log'
    $err = Join-Path $script:LogDir 'ng-build.err.log'
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $doneAt = $null
    while ($true) {
        $text = ''
        foreach ($f in $out, $err) { if (Test-Path $f) { $text += (Get-Content $f -Raw -ErrorAction SilentlyContinue) } }
        if ($p.HasExited) {
            if ($p.ExitCode -ne 0) { Show-LogTail 'ng-build' 40; throw "ng build failed (exit $($p.ExitCode))." }
            Write-Ok "ng build finished"; return
        }
        if ($text -match 'Application bundle generation failed' -or $text -match '(?m)^\S*\s*\[ERROR\]') {
            & taskkill.exe /PID $p.Id /T /F 2>&1 | Out-Null
            Show-LogTail 'ng-build' 40; throw "ng build failed (see .local-env\logs\ng-build.*.log)."
        }
        if ($text -match 'Output location:') {
            if (-not $doneAt) { $doneAt = Get-Date }
            elseif (((Get-Date) - $doneAt).TotalSeconds -ge $GraceSeconds) {
                & taskkill.exe /PID $p.Id /T /F 2>&1 | Out-Null
                Write-Ok "ng build finished (stopped its leftover esbuild service, which kept the process alive)"
                return
            }
        }
        if ((Get-Date) -gt $deadline) {
            & taskkill.exe /PID $p.Id /T /F 2>&1 | Out-Null
            Show-LogTail 'ng-build' 40; throw "ng build did not finish within $TimeoutSeconds s."
        }
        Start-Sleep -Milliseconds 1000
    }
}
