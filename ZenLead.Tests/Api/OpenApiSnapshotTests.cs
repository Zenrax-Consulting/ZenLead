using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZenLead.Tests.Api.Support;
using ZenLead.Tests.Support;

namespace ZenLead.Tests.Api;

/// <summary>
/// The OpenAPI document is the API's contract (T02 §3): an unintended change to a route, parameter or schema fails here. For an intended
/// change, re-run with <c>UPDATE_SNAPSHOTS=1</c> and commit <c>openapi.snapshot.json</c>; the diff shows in the PR. T10 compares the same
/// document with the Angular client.
/// </summary>
public class OpenApiSnapshotTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    public static string SnapshotPath => Path.Combine(RepoPaths.TestsProject, "Api", "openapi.snapshot.json");

    /// <summary>Prose and host-specific values: they change without changing the contract.</summary>
    private static readonly HashSet<string> Stripped = ["description", "summary", "servers", "x-generator"];

    [Fact]
    public async Task OpenApi_document_matches_the_checked_in_snapshot()
    {
        var response = await api.ClientFor(null).GetAsync("/openapi/v1.json");
        response.EnsureSuccessStatusCode();
        var actual = Normalise(JsonNode.Parse(await response.Content.ReadAsStringAsync()));

        if (RepoPaths.UpdateSnapshots || !File.Exists(SnapshotPath))
        {
            await File.WriteAllTextAsync(SnapshotPath, actual);
            Assert.True(RepoPaths.UpdateSnapshots, $"{SnapshotPath} did not exist and was created; review and commit it.");
            return;
        }

        var expected = Normalise(JsonNode.Parse(await File.ReadAllTextAsync(SnapshotPath)));
        Assert.True(expected == actual,
            "The OpenAPI document changed. If the change is intended, run `$env:UPDATE_SNAPSHOTS='1'; dotnet test ZenLead.Tests --filter " +
            "FullyQualifiedName~OpenApiSnapshotTests` and commit ZenLead.Tests/Api/openapi.snapshot.json. First difference: " + FirstDifference(expected, actual));
    }

    [Fact]
    public async Task Snapshot_lists_every_non_test_route_in_the_inventory()
    {
        // the two contracts must agree: a route in the inventory but missing from OpenAPI (or the reverse) means one of them is stale
        var doc = JsonNode.Parse(await File.ReadAllTextAsync(SnapshotPath))!;
        var documented = doc["paths"]!.AsObject()
            .SelectMany(p => p.Value!.AsObject().Select(op => $"{op.Key.ToUpperInvariant()} {p.Key}"))
            .ToHashSet();
        var inventory = Inventory.EndpointInventory.Load()
            .Where(e => e.Auth is not (Inventory.AuthClass.E2EOnly or Inventory.AuthClass.HangfireCookie))
            .Select(e => e.Key).ToHashSet();
        Assert.Equal(inventory.Order(StringComparer.Ordinal), documented.Order(StringComparer.Ordinal));
    }

    /// <summary>Sorted keys, no prose, indented, LF line endings: stable across machines and runs.</summary>
    public static string Normalise(JsonNode? node)
        => Sort(node)!.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).ReplaceLineEndings("\n") + "\n";

    private static JsonNode? Sort(JsonNode? node) => node switch
    {
        // only prose values (strings) are stripped, so a schema property that happens to be called "summary" survives
        JsonObject o => new JsonObject(o.Where(p => !(Stripped.Contains(p.Key) && p.Value is JsonValue or JsonArray)).OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => KeyValuePair.Create(p.Key, Sort(p.Value)))),
        JsonArray a => new JsonArray(a.Select(Sort).ToArray()),
        null => null,
        _ => node.DeepClone()
    };

    private static string FirstDifference(string expected, string actual)
    {
        var e = expected.Split('\n');
        var a = actual.Split('\n');
        for (var i = 0; i < Math.Max(e.Length, a.Length); i++)
        {
            var el = i < e.Length ? e[i] : "<end>";
            var al = i < a.Length ? a[i] : "<end>";
            if (el != al) return $"line {i + 1}: snapshot `{el.Trim()}` vs now `{al.Trim()}`";
        }
        return "(none)";
    }
}
