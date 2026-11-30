<#
.SYNOPSIS
  Starts the local dependencies: LocalDB and Azurite (blob on 10000), and creates the app's blob container (T01).
.DESCRIPTION
  Idempotent: anything already running is left alone. Azurite data lives in .azurite/ at the repo root (git-ignored).
  Uses a global `azurite` if installed, otherwise `npx --yes azurite` (the first run downloads the package).
  The app writes CSV uploads to the container 'zenlead' (blob paths imports/<workspace>/<batch>.csv); it would create the
  container on first upload too, this just makes it visible up front.
.EXAMPLE
  tools\local-env\start-deps.ps1
#>
[CmdletBinding()]
param(
    [string]$Container = 'zenlead'
)
. "$PSScriptRoot\LocalEnv.Common.ps1"

Start-LocalDb

# ---- Azurite ----
if (Test-PortOpen 10000) {
    Write-Ok "Azurite already listening on 10000 ($(Get-PortOwner 10000)); not starting another"
} else {
    $location = Join-Path $script:RepoRoot '.azurite'
    New-Item -ItemType Directory -Force $location | Out-Null
    $azArgs = @('--silent', '--location', $location, '--skipApiVersionCheck', '--blobHost', '127.0.0.1', '--queueHost', '127.0.0.1', '--tableHost', '127.0.0.1')
    if (Get-Command azurite -ErrorAction SilentlyContinue) { $exe = 'azurite' }
    elseif (Get-Command npx -ErrorAction SilentlyContinue) { $exe = 'npx'; $azArgs = @('--yes', 'azurite') + $azArgs; Write-Step "Starting Azurite through npx (first run downloads the azurite package)" }
    else { throw "Neither azurite nor npx found. Install Node.js, or: npm i -g azurite" }
    $p = Start-TrackedProcess -Name 'azurite' -FilePath $exe -ArgumentList $azArgs -Ports @(10000, 10001, 10002)
    Wait-ForPort 10000 'Azurite blob' -TimeoutSeconds 120 -Process $p -LogName 'azurite'
}

# ---- blob container (Shared Key auth with Azurite's well-known development account; not a secret) ----
$account = 'devstoreaccount1'
$key = [Convert]::FromBase64String('Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==')
$date = [DateTime]::UtcNow.ToString('R')
$version = '2021-08-06'
$canonHeaders = "x-ms-date:$date`nx-ms-version:$version`n"
$canonResource = "/$account/$account/$Container`nrestype:container"
$toSign = "PUT`n`n`n`n`n`n`n`n`n`n`n`n$canonHeaders$canonResource"
$hmac = New-Object Security.Cryptography.HMACSHA256 (, $key)
$sig = [Convert]::ToBase64String($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes($toSign)))

$req = [Net.HttpWebRequest]::Create("http://127.0.0.1:10000/$account/$Container`?restype=container")
$req.Method = 'PUT'; $req.ContentLength = 0
$req.Headers.Add('x-ms-date', $date); $req.Headers.Add('x-ms-version', $version)
$req.Headers.Add('Authorization', "SharedKey ${account}:$sig")
try {
    $resp = $req.GetResponse(); $status = [int]$resp.StatusCode; $resp.Close()
} catch [Net.WebException] {
    if (-not $_.Exception.Response) { throw }
    $status = [int]$_.Exception.Response.StatusCode; $_.Exception.Response.Close()
}
if ($status -eq 201) { Write-Ok "Created blob container '$Container'" }
elseif ($status -eq 409) { Write-Ok "Blob container '$Container' already exists" }
else { throw "Creating blob container '$Container' failed: HTTP $status" }

Write-Host ''
Write-Host "Dependencies ready. Next: tools\local-env\start-app.ps1" -ForegroundColor Green
