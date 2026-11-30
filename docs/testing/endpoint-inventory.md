# Endpoint inventory

`ZenLead.Tests/Api/Inventory/endpoint-inventory.json` is the single list of every route the API maps and how each one is guarded. T02 owns the file and keeps it in step with the code. T04 Security asserts the runtime behaviour of each auth class against it. Treat its shape as a contract: other suites (T04's matrix, T02's black-box tenancy spec, F29.3's authorization sweep) read it.

## Shape (version 1)

```json
{
  "version": 1,
  "endpoints": [
    { "method": "GET", "route": "/api/v1/leads/{id}", "auth": "Tenant", "rateLimit": null },
    { "method": "POST", "route": "/api/v1/auth/login", "auth": "Anonymous", "rateLimit": "auth" }
  ]
}
```

| Field | Meaning |
|---|---|
| `method` | One HTTP method. A route with two verbs has two rows. |
| `route` | The route template with a leading `/` and **no constraints**: `{id}`, not `{id:guid}`. Parameter names are the controller's. |
| `auth` | One of the auth classes below. |
| `rateLimit` | The `[EnableRateLimiting]` policy name that applies (the action's own, else the controller's), or `null`. |

The key for a row is `"METHOD /route"`, for example `GET /api/v1/leads/{id}`. `[EndpointTest]` attributes and T04 refer to rows by that key.

**Stability rules.** Rows are sorted by `route`, then `method` (ordinal), one row per line. New fields may be added later. Readers must ignore fields they don't know, and adding a field bumps `version`. Renaming or removing a field, or changing what an auth class means, is a breaking change: agree it with T04 first.

## Auth classes

| Class | ASP.NET metadata | The credential | Expected without it (asserted by T04) |
|---|---|---|---|
| `Anonymous` | `[AllowAnonymous]` or no `[Authorize]` | none (refresh, reset and approval tokens are checked by the use case) | n/a |
| `AnyUser` | `Policies.AnyUser` | any valid JWT, super admin included | 401 |
| `Tenant` | default policy (needs the `workspace_id` claim) | a workspace user's JWT | 401 anonymous, **403 for the super admin**, 404 for another workspace's id |
| `SuperAdminOnly` | `Policies.SuperAdminOnly` | the super admin's JWT | 401 anonymous, 403 for a tenant user |
| `WebhookSecret` | `[AllowAnonymous]` | `?secret=` on the Inbound Parse URL | 401 before the body is read |
| `WebhookSignature` | `[AllowAnonymous]` | ECDSA signature over timestamp + body | 401 |
| `UnsubscribeToken` | `[AllowAnonymous]` | HMAC-signed token in the route | the same 404 body for every bad token |
| `HangfireCookie` | not an MVC route | the `zl_ops` data-protected cookie from `POST /api/v1/ops/hangfire-session` | denied |
| `E2EOnly` | `[AllowAnonymous]`, controller only registered in `E2E` | loopback caller | the route doesn't exist outside `E2E`; 403 from a non-loopback IP |

The four JWT classes are checked against the endpoint's metadata. Every credential class has to show up as `[AllowAnonymous]` to ASP.NET, since the guard is something other than a JWT.

## What keeps it honest

`ZenLead.Tests/Api/Inventory/EndpointInventoryTests.cs`:

- **The table equals the mapped routes**, both in `Development` (everything except `E2EOnly` and `HangfireCookie`) and in `E2E` (everything except `HangfireCookie`, which Hangfire maps only when it's enabled). A new route that isn't in the table fails with the JSON row to paste and classify. A row whose route no longer exists fails as stale.
- **The `rateLimit` column matches** the endpoint's `EnableRateLimiting` metadata.
- **The `auth` column matches the policy** for the JWT classes. For the credential classes, the endpoint must be `[AllowAnonymous]`.
- **Every row has at least one contract test**: a test method tagged `[EndpointTest("METHOD /route")]`. Every tag must name a real row.
- `/api/v1/test/*` rows are exactly the `E2EOnly` rows, and `GET /hangfire` is the only `HangfireCookie` row.

`AuthorizationMatrixTests` reads the same table. A route that's reachable without a token must be classified as a credential class. Every `Tenant` row is called with a super admin token and must return 403. `OpenApiSnapshotTests` checks that the OpenAPI document lists exactly the non-test rows.

## Adding or changing a route

1. Add the action. Run `dotnet test ZenLead.Tests --filter FullyQualifiedName~EndpointInventoryTests`.
2. Paste the row the failure prints into `endpoint-inventory.json` in route order. Set `auth` to the real credential (the failure only knows the coarse class from metadata).
3. Write at least one HTTP contract test in `ZenLead.Tests/Api/Contracts/` and tag it `[EndpointTest("METHOD /route")]`. A `Tenant` route needs a case where workspace B calls it with workspace A's id and gets the same 404 as for a random id.
4. Re-run with `UPDATE_SNAPSHOTS=1` to accept the OpenAPI change, and add a request block to `ZenLead.Api/ZenLead.Api.http` (`HttpFileCoverageTests` lists what's missing).

## Using it from TypeScript (T02 black-box suite, T04)

Read the JSON directly: `JSON.parse(fs.readFileSync('../ZenLead.Tests/Api/Inventory/endpoint-inventory.json'))`. Replace each `{param}` with a real id from the seed. `TakesId` in C# is "the route contains `{`". Use the same test for the data-driven cross-workspace spec.
