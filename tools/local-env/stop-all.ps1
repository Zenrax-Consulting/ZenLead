<#
.SYNOPSIS
  Stops everything the local-env scripts started (T01): Azurite, the dev API (and the ng serve its SPA proxy launched),
  the published app, and the seed API + ng serve. Only processes recorded in .local-env/pids.json are touched.
.DESCRIPTION
  Each process is stopped with its whole process tree (taskkill /T). A recorded PID is only killed if the process start
  time still matches, so a reused PID is never hit. Ports still in use afterwards are reported, not killed.
  LocalDB is left running (it stops itself when idle).
.EXAMPLE
  tools\local-env\stop-all.ps1
.EXAMPLE
  tools\local-env\stop-all.ps1 -Name seed-api,seed-spa
#>
[CmdletBinding()]
param(
    [string[]]$Name
)
. "$PSScriptRoot\LocalEnv.Common.ps1"
# `powershell -File stop-all.ps1 -Name a,b` passes "a,b" as one string
if ($Name) { $Name = @($Name | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }

$entries = Get-TrackedProcesses
if ($entries.Count -eq 0) { Write-Ok "Nothing tracked in .local-env\pids.json; nothing to stop" }

$ports = @()
foreach ($n in @($entries | ForEach-Object { $_.name } | Select-Object -Unique)) {
    if ($Name -and -not ($Name -contains $n)) { continue }
    foreach ($e in $entries) { if ($e.name -eq $n) { $ports += @($e.ports) } }
    Stop-TrackedProcess $n
}

Start-Sleep -Milliseconds 500
foreach ($port in ($ports | Select-Object -Unique)) {
    if (Test-PortOpen ([int]$port)) {
        Write-Warn "Port $port is still in use by $(Get-PortOwner ([int]$port)) (not started by these scripts, or it outlived its parent)" "Stop-Process -Id <pid>   after checking what it is"
    }
}
