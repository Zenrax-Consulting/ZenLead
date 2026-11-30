# ZenLead.E2E

End-to-end tests (T07) with Playwright + TypeScript: the real Angular UI against the real API in the `E2E` environment (pickup mail, fake AI and lead source, recorded jobs, adjustable clock; see the root README "E2E environment"). Spec: [plans/testing-features/T07-e2e-playwright.md](../plans/testing-features/T07-e2e-playwright.md).

## Run

Needs Node, the .NET SDK, LocalDB and Azurite (CSV uploads use blob storage). The client's `node_modules` must be installed (`cd ZenLead.Client; npm ci`).

```powershell
cd ZenLead.E2E
npm ci
npx playwright install chromium
```

Let Playwright start everything (Azurite, the API on 5199 in `E2E`, `ng serve` on 4300) and stop it afterwards:

```powershell
$env:E2E_START='1'; npx playwright test
```

For a fast edit-run loop, keep the servers up in one terminal and run tests in another:

```powershell
npm run servers
```

```powershell
npx playwright test --grep @smoke
```

```powershell
npx playwright test tests/journeys/gate2-loop.spec.ts --headed
```

```powershell
npx playwright show-report
```

`npm run servers -- --no-azurite` if Azurite already runs (for example from T01's `start-deps.ps1`). Every run starts with `POST /api/v1/test/reset`, which drops and re-creates the LocalDB database `ZenLeadE2E`.

| Variable | Effect |
|---|---|
| `E2E_START=1` | Playwright starts Azurite, the API and `ng serve` (reuses ones already running, except on CI) |
| `E2E_AZURITE=0` | With `E2E_START`, don't start Azurite |
| `E2E_TARGET=published` | One server on the published build (`E2E_PUBLISH_DIR`, default `../.e2e/publish`); `BASE_URL` = `API_URL`. For T08's nightly run |
| `E2E_WORKERS` | Worker count (default 2: one LocalDB) |
| `BASE_URL`, `API_URL`, … | Override single values from `.env.e2e` |

## Secrets

`e2e-env.ts` generates `.env.e2e` (git-ignored) on first use: JWT and unsubscribe signing keys, the inbound webhook secret, the super admin's password and a P-256 key pair for Event Webhook signatures. The same file feeds the API process and the tests, so they always agree. Delete it to rotate. There are no fixed passwords anywhere: seeds return generated passwords, and `support/data.ts` makes a new one per user. `.env.e2e.example` documents the keys.

## Layout

```
playwright.config.ts   projects (chromium + serial journeys), web servers, reporters (list, html, junit)
e2e-env.ts             .env.e2e loading/generation; env for the API and ng serve processes
global-setup.ts        checks the API, resets the DB, creates the super admin, parks the app clock on a Monday 10:00 London
fixtures/test.ts       api, mailbox, seed, workspace, loggedInAs, newSession, pages
pages/                 page objects (one class per screen, grouped by area), selectors by role/label first
support/               api-client (incl. /test/*), mailbox (pickup JSON), sendgrid (inbound + signed events),
                       csv (generated files), campaigns (API set-up helpers), data (unique ids/emails/passwords), ui
tests/                 smoke auth admin leads import discovery campaigns inbox analytics public journeys
                       (api/ security/ browser/ are for T02, T04 and T08)
scripts/servers.mjs    npm run servers
```

## How the tests stay independent

- **Fresh data per test.** Each test calls `seed('gate2' | 'inbox' | 'analytics')` or uses the `workspace` fixture (the super admin creates a workspace, its admin registers and is approved through the emailed link). Workspace names and emails carry a run id, so tests run in parallel and nothing is cleaned up.
- **Signing in.** `loggedInAs(creds)` logs in through the API and puts the real refresh token in `localStorage` before the app boots; the app's silent refresh does the rest. That is fast and exercises the same path as a reload. The login form itself is covered by `smoke`, `auth/login-logout` and the journeys. The access token stays in memory, as in production.
- **Mail.** `mailbox.waitForEmail({ to, subjectContains, bodyContains })` polls the pickup folder; `mailbox.link(email, /pattern/)` returns the link as a path, so it opens on the app under test.
- **Jobs.** Hangfire is off in E2E. A test triggers the UI action, waits for its API call (`clickAndWait`), then drains with `api.test.runPendingJobs('csv' | 'discovery' | 'classify')`. The campaign sender runs with `api.test.runSender()`.
- **The clock is shared.** Global setup sets the app clock to the next Monday 10:00 Europe/London, so default send windows are open. Only `campaigns/activate.spec.ts` moves it, to an absolute time (anchor + 3 days), so retries land on the same Thursday. Campaigns made by `support/campaigns.ts` send every day, all day, so other tests don't care where the clock is. The browser clock is the real one; analytics specs therefore pass explicit `?from=&to=` ranges taken from `api.test.serverNow()`.
- **The sender is shared too.** `runSender()` sends whatever is due in every workspace. Tests assert only on their own leads and campaigns, and avoid states another test's sender run could change (for example `pausing…` enrolls its second lead only after the pause).
- **Webhooks.** `postInboundReply(api.http, email, { text })` posts a SendGrid Inbound Parse multipart to the message's Reply-To with the secret. The fake classifier reads `[[unsubscribe]]`, `[[ooo]]`, `[[not-interested]]` and `[[review]]`. `postEvents(api.http, serverNow, [...])` signs an Event Webhook batch with the run's key.
- **Polling.** The inbox polls every 30 s; `inbox/polling.spec.ts` fast-forwards with Playwright's `page.clock` rather than waiting.

## Tags

Every test has exactly one of `@smoke` or `@regression`; `@critical` marks the P0 flows; feature tags are `@F11`…`@F28` and `@P1`. `@a11y` and `@visual` arrive with T08. Filter with `--grep`, for example `npx playwright test --grep "@critical"`.

## Known gaps (tests marked `test.fixme`)

| Test | Why |
|---|---|
| `campaigns/new-campaign.spec.ts` (2) | Bug: the New campaign dialog and the picker's "New campaign" form do a native submit (no `FormsModule`). Other specs create campaigns through the API meanwhile |
| `auth/session-refresh.spec.ts`: expired-session message | F29.6 not built |
| `discovery/hangfire-access.spec.ts` (2) | Hangfire is off in E2E |

Details and other findings are in [docs/parking-lot.md](../docs/parking-lot.md) under "Testing (T07 E2E Playwright)". A test that fails, passes on retry, then fails again is quarantined with `test.fixme` and an issue; it never stays flaky in the regression pack.

## Extending (T08)

Add browser projects in `browserProjects()` in `playwright.config.ts` (Firefox, WebKit, Edge, mobile); `tests/browser/**` is already excluded from the default projects. `@axe-core/playwright` is installed.

## Evidence

`tests/journeys/gate2-loop.spec.ts` writes a screenshot per step to `test-results/gate2/<run id>/`, and `gate1-regression.spec.ts` to `test-results/gate1/<run id>/`. Copy them to `docs/testing/evidence/<date>-gate2/` when they're needed as UAT evidence.
