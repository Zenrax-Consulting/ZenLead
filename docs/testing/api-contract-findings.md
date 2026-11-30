# API contract findings (T02)

T02 found these while writing the HTTP contract tests (`ZenLead.Tests/Api/Contracts/`). Where the API differs from the target contract in [T02 §2](../../plans/testing-features/T02-api-testing.md), the tests **pin today's behaviour** so the suite stays green. They also name the gap, so whoever fixes it flips one assertion. Fixing these is product work for F29 hardening, not test work.

Found 2026-11-28 against `master` at `39045ab`.

## Gaps to fix (F29 candidates)

| # | Finding | Today | Target | Pinned in | Severity |
|---|---|---|---|---|---|
| F-01 | No ProblemDetails for errors the framework or middleware produces. There's no `AddProblemDetails`, `UseExceptionHandler` or `UseStatusCodePages`. | 401/403 from the auth middleware, `Forbid()`, 429 from the rate limiter and 415 from model binding all have an **empty body**. An unhandled exception has no handler: Kestrel sends an empty 500 (TestServer rethrows it). Development shows the developer exception page, by design. | Every error is `application/problem+json` with `status` and `traceId`. Unhandled exceptions go through `UseExceptionHandler` and never include a stack or message outside Development. | `ApiAssert.EmptyAsync` (all uses), `RateLimitContractTests`, `UnhandledErrorContractTests`, `LeadImportContractTests` (415) | Medium |
| F-02 | Business-rule errors aren't problem+json. | 409s and some 400/403/429s return `{ code?, message }` as `application/json`, with no `traceId`: duplicate lead, status transition, activation blocked, step in use, already used, wrong password, invalid reset token, AI budget exceeded, pending approval. | Decide one format. Either keep `{code, message}` (the Angular client reads `code`) and document it, or move to problem+json with `code` as an extension member and a `traceId`. | `ApiAssert.MessageErrorAsync` (all uses) | Low |
| F-03 | Validation error keys keep C# casing. | `errors` keys are `"Email"`, `"PageSize"`, `"WorkspaceId"`, while every other JSON name is camelCase. | camelCase keys, after checking which Angular forms map server errors by key. | `ApiAssert.ProblemAsync` compares keys case-insensitively | Low |
| F-04 | Dates read back from the database lose their `Z`. | Entities read through EF have `DateTimeKind.Unspecified`, so `createdAt` serialises as `2026-11-27T18:24:30.9512822`. The create response serialises the in-memory value as `…Z`. Same instant, two strings. Same on SQL Server (`datetime2`). | A UTC value converter on every `DateTime` in `ZenLeadDbContext`, so every date-time ends in `Z`. | `LeadsContractTests.Create_returns_201_with_location_and_the_lead_reads_back`, `ApiAssert.IsoDates` (accepts a missing `Z`) | Medium: clients in other zones may parse these as local time |
| F-06 | The CSV import mapping error has no `traceId`. | `LeadImportController.Start` builds `ValidationProblemDetails` by hand, so the ProblemDetailsFactory never adds `traceId`. | `ValidationProblem(ModelState)` like every other validation error. | `LeadImportContractTests` (`traceId: false`) | Low |
| F-09 | Part of the analytics range check can't be reached. | A malformed `from`/`to` (`?from=yesterday`) is rejected by `[ApiController]` model validation with the generic "One or more validation errors" problem. The controller's own "must be yyyy-MM-dd" branch never runs. | Remove the dead branch, or let the action handle binding errors so the message is the friendly one. | `AnalyticsContractTests.Invalid_ranges_are_400_problems_on_both_summaries` | Low |
| F-10 | **The SPA fallback answers unknown API GETs with `index.html`.** | `MapFallbackToFile("/index.html")` also matches `/api/**`, so `GET /api/v1/nope` (a typo, or a route removed in a deploy) returns `200 text/html`. The SPA's HttpClient then gets HTML where it expected JSON. Unknown API POSTs get 405. | `GET /api/**` with no route returns 404 problem+json. For example, map `/api/{**rest}` to a 404 before the SPA fallback, or constrain the fallback pattern. | `SpaFallbackContractTests.Unknown_api_get_falls_through_to_index_html_instead_of_a_404` | Medium (the classic one-deployable bug) |
| F-11 | There's no server-side logout. | The spec lists `logout`, but there's no endpoint. Signing out only drops tokens in the browser, and the refresh token stays valid until it's rotated or expires. | `POST /api/v1/auth/logout` that revokes the caller's refresh token. It could fit F29.6 (expired-session behaviour). | none (no route to test) | Medium |

## Spec assumptions that were wrong (contract accepted as built)

These match what the code was designed to do. The T02 spec has been corrected, and the tests pin the built behaviour as the contract.

| # | Spec said | The API does | Why it stays |
|---|---|---|---|
| F-05 | Auth responses carry `accessToken`, `expiresIn`, and maybe no refresh token in the body. | `{ accessToken, refreshToken }`. There's no `expiresIn`; the client reads `exp` from the JWT. The refresh token travels in the body because the SPA keeps it in `localStorage` (CLAUDE.md). | It's the documented design. |
| F-07 | Activating with no steps or an unresolvable token is a 400 listing every problem. | 409 `activation_blocked` with `problems: [{code, message, stepOrder}]`, listing every problem in one response. | The request is well-formed; it conflicts with the campaign's state. The UI already reads this shape. |
| F-08 | An invalid unsubscribe token is a 400 with a generic page. | 404 with one fixed `{ message }` body for every failure (bad, tampered, or for an unknown lead), on GET and POST. | F23 chose this deliberately, so a response never tells a bad token from an unknown lead. |

## Documented behaviour (the spec asked to verify)

- **Leads paging:** `pageSize` must be 1–100 and `page` ≥ 1. Values outside that are a 400 problem naming the field; they're never clamped. An unknown `sort` key, or `--name`, is a 400. A page past the end returns 200 with empty `items` and the real `total`. The inbox thread list has the same rules.
- **Concurrency:** no endpoint uses `If-Match`/ETags. Lead and campaign updates are last-write-wins.
- **Workspace picker:** `q` over 100 characters is treated as no filter (200, not 400). `%` and `_` match literally. At most 20 results, and only `{id, name}`.
- **Companies search:** `q` over 100 characters is a 400 `{message}`, unlike the picker.
- **Discovery:** one run at a time per workspace. Starting another while one is queued or running is a 409. `maxLeads` must be between 1 and `LeadSource:MaxLeadsPerRun` (default 100); anything outside is a 400.
- **CSV upload:** a JSON body gets a bare 415. A missing file, a non-`.csv` name (`leads.csv.exe` included) or an unparseable file is a 400 problem. Over 10 MB, but inside the 11 MB request limit, is the action's own 413 problem. The errors CSV is `text/csv; charset=utf-8` with `Content-Disposition: attachment; filename=import-{batchId:N}-issues.csv`.
- **Two validation layers:** a null non-nullable member (for example `criteria: null`) fails `[ApiController]` model validation before FluentValidation runs. So that response names only that field, in the same problem shape.
- **Rate-limit rejections:** `429` with `Retry-After: 60` and no body (see F-01).
