using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZenLead.Tests.Api.Support;

/// <summary>
/// The cross-cutting response assertions every T02 contract test uses (T02 §2). Where today's behaviour differs from the target
/// contract in the spec, the helper pins today's behaviour and the gap is listed in <c>docs/testing/api-contract-findings.md</c>
/// (F-numbers below) for F29 to fix; change the helper when the fix lands.
/// </summary>
public static partial class ApiAssert
{
    /// <summary>A 2xx JSON body: <c>application/json</c>, camelCase property names, ISO-8601 dates. Returns the parsed body.</summary>
    public static async Task<JsonNode> OkJsonAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        await StatusAsync(response, expected);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        CamelCase(body);
        IsoDates(body);
        return body;
    }

    public static async Task<T> OkAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        await OkJsonAsync(response, expected);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>
    /// An RFC 9457 error from <c>ValidationProblem()</c> / <c>Problem()</c>: <c>application/problem+json</c> with <c>status</c> and
    /// <c>traceId</c>, and, for each named field, an entry in <c>errors</c> (field names compare case-insensitively: ModelState keys keep
    /// the C# casing, F-03).
    /// </summary>
    public static Task<JsonNode> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected, params string[] fields)
        => ProblemAsync(response, expected, traceId: true, fields);

    /// <param name="traceId">
    /// False only where a controller builds the <c>ValidationProblemDetails</c> itself instead of going through the
    /// ProblemDetailsFactory, so no traceId is added (F-06: the CSV import mapping error).
    /// </param>
    public static async Task<JsonNode> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected, bool traceId, params string[] fields)
    {
        await StatusAsync(response, expected);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal((int)expected, body["status"]!.GetValue<int>());
        if (traceId) Assert.False(string.IsNullOrEmpty(body["traceId"]?.GetValue<string>()), "problem+json without a traceId");
        else Assert.Null(body["traceId"]);   // pinned gap: flip this branch when F29 routes the error through the factory
        foreach (var field in fields)
        {
            var errors = body["errors"]?.AsObject();
            Assert.True(errors is not null && errors.Any(e => string.Equals(e.Key, field, StringComparison.OrdinalIgnoreCase)),
                $"expected a validation error for '{field}', got: {body.ToJsonString()}");
        }
        return body;
    }

    /// <summary>
    /// A business-rule error returned as <c>new {{ code?, message }}</c> (409, some 400/403/429): plain <c>application/json</c>, not
    /// problem+json, and no traceId (F-02). Pinned as-is; returns the body so the test can check <c>code</c>.
    /// </summary>
    public static async Task<JsonNode> MessageErrorAsync(HttpResponseMessage response, HttpStatusCode expected, string? code = null)
    {
        await StatusAsync(response, expected);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.False(string.IsNullOrWhiteSpace(body["message"]?.GetValue<string>()), $"error body without a message: {body.ToJsonString()}");
        if (code is not null) Assert.Equal(code, body["code"]?.GetValue<string>());
        CamelCase(body);
        return body;
    }

    /// <summary>
    /// <c>NotFound()</c> / <c>Unauthorized()</c> / <c>Forbid()</c> and the auth middleware's 401/403: no body at all today (F-01). The
    /// cross-workspace cases use this, so a 404 for another tenant's id looks exactly like one for a random id.
    /// </summary>
    public static async Task EmptyAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        await StatusAsync(response, expected);
        Assert.Equal(string.Empty, await response.Content.ReadAsStringAsync());
    }

    public static async Task StatusAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode != expected)
            Assert.Fail($"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.PathAndQuery}: expected {(int)expected}, " +
                        $"got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    /// <summary>Every property name in the tree starts lower-case (System.Text.Json's web defaults). Dictionary-valued <c>errors</c> are skipped.</summary>
    public static void CamelCase(JsonNode? node, string path = "$")
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (key, value) in o)
                {
                    Assert.True(key.Length > 0 && !char.IsUpper(key[0]), $"{path}.{key} is not camelCase");
                    if (key != "errors") CamelCase(value, $"{path}.{key}");
                }
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) CamelCase(a[i], $"{path}[{i}]");
                break;
        }
    }

    /// <summary>
    /// Every date-time string is ISO-8601 with no offset other than UTC. The trailing <c>Z</c> is not guaranteed today: values read back
    /// from the database have <c>DateTimeKind.Unspecified</c> and serialise without it (F-04). Date-only values (<c>yyyy-MM-dd</c>) pass.
    /// </summary>
    public static void IsoDates(JsonNode? node, string path = "$")
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (key, value) in o) IsoDates(value, $"{path}.{key}");
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) IsoDates(a[i], $"{path}[{i}]");
                break;
            case JsonValue v when v.TryGetValue<string>(out var s) && LooksLikeDateTime().IsMatch(s):
                Assert.True(IsoUtcDateTime().IsMatch(s), $"{path} = '{s}' is not an ISO-8601 UTC date-time");
                break;
        }
    }

    /// <summary>The JSON property names of an object, for allow-list assertions ("only id and name").</summary>
    public static IReadOnlyList<string> PropertyNames(JsonNode node) => node.AsObject().Select(p => p.Key).Order(StringComparer.OrdinalIgnoreCase).ToList();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:")]
    private static partial Regex LooksLikeDateTime();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|\+00:00)?$")]
    private static partial Regex IsoUtcDateTime();
}
