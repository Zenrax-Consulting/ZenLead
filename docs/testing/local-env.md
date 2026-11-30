# Local environment (T01)

How to bring up ZenLead on a Windows dev machine with one command, what runs where, and how to switch modes safely. Secrets, settings and the E2E environment itself are described in the root [README](../../README.md) (sections *Local setup* and *E2E environment*); this page doesn't repeat them. The manual smoke path is [local-smoke-checklist.md](local-smoke-checklist.md).

## Scripts (`tools/local-env/`)

Windows PowerShell 5.1 or later, from the repo root. Each script is idempotent and prints what it did. If script execution is blocked, run them as `powershell -ExecutionPolicy Bypass -File tools\local-env\<script>.ps1`.

| Script | Does |
|---|---|
| `doctor.ps1` | Checks prerequisites and prints a pass/fail line with a fix for each: .NET SDK (from `global.json` or the API's `TargetFramework`), `dotnet-ef`, Node/npm and `ZenLead.Client/node_modules`, LocalDB `mssqllocaldb`, Azurite, the trusted HTTPS dev cert, the user-secrets the app needs (**names only**, plus a length check on the signing keys), SendGrid keys only when `Email:Provider=SendGrid`, a warning if `Sending:Mode` is `Live`, and whether the dev ports are free. Changes nothing. Exit code 1 if anything failed. |
| `reset-db.ps1 [-Name <db>]` | Drops and recreates a LocalDB database and runs `dotnet ef database update` (restoring first on a fresh clone). Without `-Name` it uses the database in the `ConnectionStrings:Default` user-secret and refuses if that isn't LocalDB. Names must be plain identifiers, so it can't reach a remote server; system databases are refused. **All data in that database is lost.** |
| `start-deps.ps1` | Starts LocalDB and Azurite (global `azurite`, else `npx --yes azurite`; data in `.azurite/`) and creates the app's blob container `zenlead`. |
| `start-app.ps1` | Dev app: `dotnet run --project ZenLead.Api --launch-profile https` in the background; the SPA proxy starts `ng serve`. `-Database <db>` points it at another LocalDB database (migrated first if missing). |
| `start-app.ps1 -Published` | `ng build`, `dotnet publish -c Release -o .publish -p:PublishCommand=rem` (publish reuses that build instead of running `npm run build` again), then runs `.publish/ZenLead.Api.dll` on **one** port (`-Port`, default 5200) serving the SPA and `/api/v1`. Default `-Environment E2E` (fakes, see below). `-SkipBuild` reuses `.publish/`. This is the target for T06 load tests and T10 parity. |
| `seed.ps1 [-Scenario gate2]` | Starts the API in `E2E` against `ZenLeadLocalSeed`, resets it, seeds a T00 scenario (`empty`, `gate2`, `inbox`, `analytics`) and prints the logins **to the console only**. Then starts `ng serve` so you can sign in and click around. `-NoServe` seeds and stops; `-Keep` seeds on top of existing data. |
| `stop-all.ps1 [-Name a,b]` | Stops what these scripts started (process trees from `.local-env/pids.json`, after checking the PID wasn't reused) and reports ports that are still busy. LocalDB is left running. |

Logs of background processes: `.local-env/logs/<name>.out.log` / `.err.log`. All of `.local-env/`, `.azurite/` and `.publish/` are git-ignored.

### Fresh machine

```powershell
tools\local-env\doctor.ps1        # fix every line marked with a cross, then run it again
tools\local-env\reset-db.ps1      # the dev database from user-secrets
tools\local-env\start-deps.ps1
tools\local-env\start-app.ps1     # then open https://localhost:52618
```

Manual testing with ready-made data:

```powershell
tools\local-env\seed.ps1 -Scenario gate2    # sign in at http://localhost:4301 with a printed login
```

## Ports

| What | Port | Started by |
|---|---|---|
| API (Development) | https 7242, http 5114 | `start-app.ps1`, `dotnet run` |
| SPA dev server (Development) | https 52618 | the SPA proxy (`npm start`) |
| Published app (SPA + API) | http 5200 (`-Port`) | `start-app.ps1 -Published` |
| Seed API (E2E) / its SPA | http 5198 / http 4301 (`-ApiPort` / `-SpaPort`) | `seed.ps1` |
| E2E API / SPA for Playwright | http 5199 / http 4300 | `ZenLead.E2E` (`E2E_START=1` or `npm run servers`), Gate 1 rehearsal |
| Azurite blob / queue / table | 10000 / 10001 / 10002 | `start-deps.ps1` |

`seed.ps1` deliberately avoids 5199/4300 so a manual session can run next to a Playwright run.

## Databases (all on `(localdb)\mssqllocaldb`)

| Database | Used by | Reset by |
|---|---|---|
| the one in `ConnectionStrings:Default` (README suggests `ZenLead`; older setups use `ZenLeadDb`) | Development: `dotnet run`, `start-app.ps1` | `reset-db.ps1` |
| `ZenLeadE2E` | E2E environment (`appsettings.E2E.json`): Playwright (T07/T08) | `POST /api/v1/test/reset` |
| `ZenLeadLocalSeed` | `seed.ps1` | `seed.ps1` (unless `-Keep`) |
| `ZenLeadPublished` | `start-app.ps1 -Published` (`-Database` to change) | `POST /api/v1/test/reset` on the published port, or `reset-db.ps1 -Name ZenLeadPublished` |
| `ZenLeadPerf` | T06 load tests (`start-app.ps1 -Published -Database ZenLeadPerf`) | T06 tooling |

Integration tests (`ZenLead.IntegrationTests`, T03) create a `ZenLeadIT_{guid}` database per test class and drop it afterwards.

## Which configuration each mode uses

| Mode | `ASPNETCORE_ENVIRONMENT` | Config sources | Email | AI / lead source | Jobs |
|---|---|---|---|---|---|
| Dev (`start-app.ps1`) | Development | `appsettings.json` + `appsettings.Development.json` + user-secrets | `Log` (console) unless you switch it | real OpenAI (your key), `Fake` lead source | Hangfire, in the dev database |
| Seed (`seed.ps1`) | E2E | `appsettings.E2E.json` + environment variables generated per run (no user-secrets) | `Pickup` → `.local-env/seed-mail/` | fakes | recorded; run them with `/api/v1/test/jobs/*` |
| Published (`-Published`) | E2E (default) | publish output's `appsettings*.json` + generated env vars | `Pickup` → `.local-env/published-mail/` | fakes | recorded |
| Published (`-Published -Environment Production`) | Production | publish output + env vars **you** set first (the script lists missing ones) | SendGrid, `Sending:Mode` forced to `Restricted` | real OpenAI and PDL | Hangfire |
| Playwright (T07, `ZenLead.E2E/`) | E2E | `appsettings.E2E.json` + runner env vars (`ZenLead.E2E/.env.e2e`) | `Pickup` → `.e2e/mail/` | fakes | recorded |

In the E2E modes background work doesn't run by itself. Drive it from the console, for example after a CSV upload:

```powershell
Invoke-RestMethod -Method Post http://localhost:5198/api/v1/test/jobs/run-pending          # CSV, discovery, classification
Invoke-RestMethod -Method Post http://localhost:5198/api/v1/test/jobs/campaign-sender/run  # one sender run
Invoke-RestMethod -Method Post http://localhost:5198/api/v1/test/clock/advance -ContentType 'application/json' -Body '{"minutes":1440}'
```

The fake reply classifier and the full endpoint list are in the README's *E2E environment* section.

## Switching `Email:Provider` safely

| Provider | Where allowed | What happens | How to select |
|---|---|---|---|
| `Log` | Development only | Each message, including approval and reset links, is written to the API console (`.local-env/logs/api.out.log` when started by the script). | Default in `appsettings.Development.json`. Remove any override: `dotnet user-secrets remove "Email:Provider" --project ZenLead.Api` |
| `Pickup` | Development, E2E | One JSON file per message in `Email:PickupDirectory`. | Automatic in the E2E modes. In Development: `dotnet user-secrets set "Email:Provider" "Pickup"` and `"Email:PickupDirectory" "<folder>"` |
| `SendGrid` | anywhere | Real email. Needs `SendGrid:ApiKey`, `SendGrid:InboundSecret`, `SendGrid:EventWebhook:PublicKey`. | `dotnet user-secrets set "Email:Provider" "SendGrid" --project ZenLead.Api` |

Before switching to `SendGrid`:
1. Keep `Sending:Mode` at `Restricted` (the default; `doctor.ps1` warns if it is `Live`) and set `Sending:RecipientAllowList:0` to your own address or domain. An empty allow-list mails nobody.
2. Only enroll leads whose addresses you own.
3. Switch back to `Log` when done, so a later demo doesn't send real mail.

Startup refuses unknown providers, `Log` outside Development and `Pickup` outside Development/E2E (`StartupConfiguration`).

## Webhooks through the dev tunnel (F25, F28)

SendGrid can't reach `localhost`, so Inbound Parse and the Event Webhook reach the local API through the persistent dev tunnel:

1. Start the dev app (`start-app.ps1`) and the tunnel to port 7242.
2. Inbound Parse URL: `https://<tunnel host>/api/v1/webhooks/sendgrid/inbound?secret=<SendGrid:InboundSecret>`.
3. Event Webhook URL: `https://<tunnel host>/api/v1/webhooks/sendgrid/events`, signed, with the verification key in `SendGrid:EventWebhook:PublicKey`.

The inbound secret travels **in the query string**, so keep request-URL logging off on the tunnel and anything in front of the API (until F29's log redaction covers `secret`). Don't paste the full URL into tickets or chat. Settings and behaviour are in the README (*Inbound replies*, *Delivery events & analytics*); DNS and SendGrid account status in [sendgrid-dns-status.md](../sendgrid-dns-status.md).

## Local test layers (the order to run them)

1. **Pre-commit (seconds):** `dotnet build ZenLead.slnx`, then `dotnet test ZenLead.Tests --filter "Category!=Integration&Category!=Azurite&Category!=Performance&Category!=Live"`, then `cd ZenLead.Client; npx ng test --watch=false` (or only the touched specs).
2. **Pre-PR (minutes):** `tools/test-runner/run.ps1 -Pack pr` (arrives with T09): unit, integration on LocalDB, Vitest, Playwright `@smoke` on Chromium. Until T09: `dotnet test ZenLead.IntegrationTests`, then `cd ZenLead.E2E; $env:E2E_START='1'; npx playwright test --grep @smoke` (it can reuse Azurite from `start-deps.ps1`: `npm run servers -- --no-azurite`).
3. **Before merging a cross-feature change:** the earlier feature's suites from the "cross-feature touchpoints" table in [plans/phase-2-features/README.md](../../plans/phase-2-features/README.md). T09 turns that into `-Pack touchpoint -Feature F23`.
4. **Manual smoke** ([local-smoke-checklist.md](local-smoke-checklist.md)) before demos and release candidates.

## Troubleshooting

- **A script says a port is in use:** `stop-all.ps1`, then `doctor.ps1` shows who owns the dev ports. Another worktree's app (or a Playwright run) may be using it; pass another port where the script allows it.
- **A background process exited:** the script prints the last log lines; full logs are in `.local-env/logs/`.
- **`dotnet ef` fails on a fresh clone:** `reset-db.ps1` restores first; if it still fails, run `dotnet build ZenLead.slnx` and read the error.
- **`ng build` never exits (and `dotnet publish` hangs at `> ng build`):** on this setup (Angular 21, Node 24, Windows) the build finishes and prints `Output location:`, but its esbuild service child (`esbuild.exe --service --ping`) keeps the process alive. `start-app.ps1 -Published` works around it (`Invoke-NgBuild` in `LocalEnv.Common.ps1` waits for that line, then stops the leftover process) and tells publish not to rebuild the SPA. By hand: wait for `Output location:`, then Ctrl+C. Tracked in [parking-lot.md](../parking-lot.md) for F30 CI.
- **Angular CLI waits for input:** the scripts set `NG_CLI_ANALYTICS=false`; when running `ng` by hand the first time, answer the analytics prompt once.
