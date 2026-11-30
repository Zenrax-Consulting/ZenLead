using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ZenLead.Api;
using ZenLead.Tests.Support;

namespace ZenLead.Tests.Api.Inventory;

/// <summary>
/// How a route is authenticated. The first four come from ASP.NET authorization metadata; the rest are reachable without a JWT
/// (<c>[AllowAnonymous]</c>) and name the credential that guards them instead. T04 asserts the runtime behaviour of each class.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<AuthClass>))]
public enum AuthClass
{
    /// <summary>
    /// No JWT (login, register, refresh, forgot/reset password, approval links, the workspace picker). Where a token travels in the
    /// body or route (refresh, reset, approval) the use case checks it; T04 covers those flows.
    /// </summary>
    Anonymous,
    /// <summary>Any signed-in user, super admin included (<c>Policies.AnyUser</c>).</summary>
    AnyUser,
    /// <summary>A signed-in user with a <c>workspace_id</c> claim (the default policy). The super admin gets 403.</summary>
    Tenant,
    /// <summary><c>Policies.SuperAdminOnly</c>.</summary>
    SuperAdminOnly,
    /// <summary>Anonymous to JWT; the shared secret in the query string is the credential (Inbound Parse).</summary>
    WebhookSecret,
    /// <summary>Anonymous to JWT; the ECDSA signature over timestamp + body is the credential (Event Webhook).</summary>
    WebhookSignature,
    /// <summary>Anonymous to JWT; the HMAC-signed unsubscribe token in the route is the credential.</summary>
    UnsubscribeToken,
    /// <summary>Not an MVC route: the Hangfire dashboard, guarded by the <c>zl_ops</c> data-protected cookie.</summary>
    HangfireCookie,
    /// <summary>Only mapped in the <c>E2E</c> environment, loopback callers only (<c>/api/v1/test/*</c>).</summary>
    E2EOnly
}

/// <summary>One row of <c>endpoint-inventory.json</c>. See <c>docs/testing/endpoint-inventory.md</c> for the contract.</summary>
public sealed record InventoryEntry(string Method, string Route, AuthClass Auth, string? RateLimit)
{
    /// <summary>"GET /api/v1/leads/{id}": the key <see cref="EndpointTestAttribute"/> and T04 refer to.</summary>
    public string Key => $"{Method} {Route}";

    /// <summary>True when the route has a parameter (<c>{id}</c>, <c>{token}</c>…): the cross-workspace suites call these with another tenant's id.</summary>
    public bool TakesId => Route.Contains('{');

    /// <summary>Classes that ASP.NET sees as <c>[AllowAnonymous]</c>, because the credential is something other than a JWT.</summary>
    public bool IsAnonymousToJwt => Auth is AuthClass.Anonymous or AuthClass.WebhookSecret or AuthClass.WebhookSignature
        or AuthClass.UnsubscribeToken or AuthClass.E2EOnly;

    /// <summary>A concrete URL: every route parameter replaced by a fresh guid.</summary>
    public string SampleUrl() => Regex.Replace(Route, @"\{[^}]+\}", _ => Guid.NewGuid().ToString());
}

/// <summary>A controller action as the running app maps it.</summary>
public sealed record DiscoveredEndpoint(string Method, string Route, IReadOnlyList<IAuthorizeData> Authorize, bool AllowAnonymous, string? RateLimit)
{
    public string Key => $"{Method} {Route}";

    /// <summary>The auth class the metadata implies; credential-based classes all look <see cref="AuthClass.Anonymous"/> here.</summary>
    public AuthClass CoarseAuth => AllowAnonymous || Authorize.Count == 0 ? AuthClass.Anonymous
        : Authorize.Any(a => a.Policy == Policies.SuperAdminOnly) ? AuthClass.SuperAdminOnly
        : Authorize.Any(a => a.Policy == Policies.AnyUser) ? AuthClass.AnyUser
        : AuthClass.Tenant;
}

/// <summary>
/// The single source of truth for "which routes exist and how each is guarded" (T02 §1). <see cref="Load"/> reads the checked-in table;
/// <see cref="Discover"/> reads the routes the app really maps. <c>EndpointInventoryTests</c> keeps the two equal.
/// </summary>
public static class EndpointInventory
{
    public const string FileName = "endpoint-inventory.json";

    public static string FilePath => Path.Combine(RepoPaths.TestsProject, "Api", "Inventory", FileName);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static readonly Lazy<IReadOnlyList<InventoryEntry>> Cached = new(() =>
        JsonSerializer.Deserialize<InventoryFile>(File.ReadAllText(FilePath), Json)!.Endpoints);

    public static IReadOnlyList<InventoryEntry> Load() => Cached.Value;

    public static IEnumerable<InventoryEntry> WithAuth(params AuthClass[] classes) => Load().Where(e => classes.Contains(e.Auth));

    /// <summary>Every controller action in the app the provider belongs to, one entry per HTTP method.</summary>
    public static IReadOnlyList<DiscoveredEndpoint> Discover(IServiceProvider services)
        => services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(m => new DiscoveredEndpoint(
                m, NormaliseRoute(e.RoutePattern.RawText!),
                e.Metadata.GetOrderedMetadata<IAuthorizeData>(),
                e.Metadata.GetMetadata<IAllowAnonymous>() is not null,
                e.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName)))
            .OrderBy(e => e.Route, StringComparer.Ordinal).ThenBy(e => e.Method, StringComparer.Ordinal)
            .ToList();

    /// <summary>"api/v1/leads/{id:guid}" → "/api/v1/leads/{id}": constraints and optional markers carry no auth meaning.</summary>
    public static string NormaliseRoute(string raw)
        => "/" + Regex.Replace(raw.TrimStart('/'), @"\{\*{0,2}([^}:?=]+)[^}]*\}", "{$1}");

    /// <summary>JSON for rows, in the file's own format, to paste into the table when a new route appears.</summary>
    public static string ToJson(IEnumerable<InventoryEntry> rows) => JsonSerializer.Serialize(rows, Json);

    private sealed record InventoryFile(int Version, IReadOnlyList<InventoryEntry> Endpoints);
}
