using System.Reflection;
using ZenLead.Tests.Api.Support;

namespace ZenLead.Tests.Api.Inventory;

/// <summary>
/// Keeps <c>endpoint-inventory.json</c> equal to what the app maps (T02 §1, the F29.3 authorization sweep made continuous):
/// a new route that isn't in the table fails here with the JSON row to paste and classify. Also checks that every row has at least one
/// <see cref="EndpointTestAttribute"/> contract test. T04 asserts the runtime behaviour of each <see cref="AuthClass"/>.
/// </summary>
public class EndpointInventoryTests(ApiFactory development) : IClassFixture<ApiFactory>
{
    private static IReadOnlyList<InventoryEntry> Table => EndpointInventory.Load();

    [Fact]
    public void Table_is_sorted_has_unique_rows_and_known_methods()
    {
        var keys = Table.Select(e => e.Key).ToList();
        Assert.Equal(keys.Distinct().Count(), keys.Count);

        var sorted = Table.OrderBy(e => e.Route, StringComparer.Ordinal).ThenBy(e => e.Method, StringComparer.Ordinal).Select(e => e.Key);
        Assert.Equal(sorted, keys);   // keeps diffs small and stable: add new rows in route order

        Assert.All(Table, e => Assert.Contains(e.Method, new[] { "GET", "POST", "PUT", "DELETE", "PATCH" }));
        Assert.All(Table, e => Assert.StartsWith("/", e.Route));
        Assert.All(Table, e => Assert.DoesNotContain(":", e.Route));   // constraints are dropped: {id}, not {id:guid}
    }

    [Fact]
    public void Development_routes_match_the_table_exactly()
        => AssertMatches(EndpointInventory.Discover(development.Services),
            Table.Where(e => e.Auth is not (AuthClass.E2EOnly or AuthClass.HangfireCookie)).ToList(), "Development");

    [Fact]
    public void E2E_routes_match_the_table_exactly_including_the_test_support_routes()
    {
        using var e2e = new E2EApiFactory();
        _ = e2e.Client();
        AssertMatches(EndpointInventory.Discover(e2e.Services), Table.Where(e => e.Auth is not AuthClass.HangfireCookie).ToList(), "E2E");
    }

    [Fact]
    public void E2EOnly_rows_are_exactly_the_test_support_routes()
    {
        Assert.All(Table.Where(e => e.Route.StartsWith("/api/v1/test/")), e => Assert.Equal(AuthClass.E2EOnly, e.Auth));
        Assert.All(Table.Where(e => e.Auth == AuthClass.E2EOnly), e => Assert.StartsWith("/api/v1/test/", e.Route));
    }

    [Fact]
    public void HangfireCookie_is_only_the_dashboard()
        => Assert.Equal(["GET /hangfire"], Table.Where(e => e.Auth == AuthClass.HangfireCookie).Select(e => e.Key));

    [Fact]
    public void Every_row_has_at_least_one_contract_test_and_every_test_names_a_real_row()
    {
        var tagged = typeof(EndpointInventoryTests).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .SelectMany(m => m.GetCustomAttributes<EndpointTestAttribute>().Select(a => (a.Key, Test: $"{m.DeclaringType!.Name}.{m.Name}")))
            .ToList();

        var keys = Table.Select(e => e.Key).ToHashSet();
        var stale = tagged.Where(t => !keys.Contains(t.Key)).Select(t => $"{t.Test}: [EndpointTest(\"{t.Key}\")] names no inventory row").ToList();
        Assert.True(stale.Count == 0, string.Join(Environment.NewLine, stale));

        var covered = tagged.Select(t => t.Key).ToHashSet();
        var untested = Table.Where(e => !covered.Contains(e.Key)).Select(e => $"{e.Key} has no [EndpointTest] contract test").ToList();
        Assert.True(untested.Count == 0, string.Join(Environment.NewLine, untested));
    }

    private static void AssertMatches(IReadOnlyList<DiscoveredEndpoint> discovered, IReadOnlyList<InventoryEntry> expected, string environment)
    {
        Assert.NotEmpty(discovered);
        var rows = expected.ToDictionary(e => e.Key);
        var problems = new List<string>();

        var unclassified = discovered.Where(d => !rows.ContainsKey(d.Key)).ToList();
        if (unclassified.Count > 0)
            problems.Add($"{environment} maps routes that are not in {EndpointInventory.FileName}. Classify them (auth and rateLimit) and add, in route order:"
                         + Environment.NewLine + EndpointInventory.ToJson(unclassified.Select(d => new InventoryEntry(d.Method, d.Route, d.CoarseAuth, d.RateLimit))));

        var found = discovered.Select(d => d.Key).ToHashSet();
        problems.AddRange(expected.Where(e => !found.Contains(e.Key)).Select(e => $"{e.Key} is in the table but {environment} doesn't map it (stale row?)"));

        foreach (var d in discovered.Where(d => rows.ContainsKey(d.Key)))
        {
            var row = rows[d.Key];
            if (row.RateLimit != d.RateLimit)
                problems.Add($"{d.Key}: table says rateLimit '{row.RateLimit ?? "null"}', the endpoint uses '{d.RateLimit ?? "null"}'");

            // the credential classes are all [AllowAnonymous] to ASP.NET; the JWT classes must match the policy exactly
            var coarse = row.IsAnonymousToJwt ? AuthClass.Anonymous : row.Auth;
            if (coarse != d.CoarseAuth)
                problems.Add($"{d.Key}: table says auth '{row.Auth}', the endpoint's metadata implies '{d.CoarseAuth}'");
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }
}
