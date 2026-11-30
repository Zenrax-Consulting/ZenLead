# tools/local-env

One-command local environment for ZenLead (testing workstream T01). Full guide: [docs/testing/local-env.md](../../docs/testing/local-env.md). Manual smoke path: [docs/testing/local-smoke-checklist.md](../../docs/testing/local-smoke-checklist.md).

```powershell
tools\local-env\doctor.ps1                 # prerequisites, with a fix for each failure (read-only)
tools\local-env\reset-db.ps1 [-Name db]    # drop + migrate a LocalDB database (default: the one in user-secrets)
tools\local-env\start-deps.ps1             # LocalDB + Azurite + blob container
tools\local-env\start-app.ps1              # dev app: https://localhost:52618
tools\local-env\start-app.ps1 -Published   # publish output on http://localhost:5200 (E2E fakes by default)
tools\local-env\seed.ps1 -Scenario gate2   # E2E API on ZenLeadLocalSeed + seed + logins; sign in at http://localhost:4301
tools\local-env\stop-all.ps1               # stop everything these scripts started
```

`LocalEnv.Common.ps1` holds the shared helpers (LocalDB, user-secrets by name, per-run E2E secrets, tracked background processes, readiness checks). Later workstreams (T09 runner, T10 parity) dot-source it instead of copying it. Keep it Windows PowerShell 5.1 compatible and ASCII-only.
