using System.Text.RegularExpressions;
using Xunit.Abstractions;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Support;

namespace ZenLead.Tests.Api;

/// <summary>
/// <c>ZenLead.Api/ZenLead.Api.http</c> (the manual request file) should have a request for every inventory row (T02 §5). Rows it doesn't
/// mention are listed in the test output as a warning; the test only fails when the file can't be read or parsed at all.
/// </summary>
public partial class HttpFileCoverageTests(ITestOutputHelper output)
{
    public static string HttpFilePath => Path.Combine(RepoPaths.ApiProject, "ZenLead.Api.http");

    [Fact]
    public void Http_file_mentions_every_inventory_row_or_the_gap_is_reported()
    {
        var requests = Parse(File.ReadAllLines(HttpFilePath)).ToList();
        Assert.True(requests.Count > 10, $"Parsed only {requests.Count} requests from {HttpFilePath}; has the format changed?");

        var rows = EndpointInventory.Load().Where(e => e.Auth is not (AuthClass.E2EOnly or AuthClass.HangfireCookie)).ToList();
        var missing = rows.Where(r => !requests.Any(q => q.Method == r.Method && Matches(r.Route, q.Path))).ToList();

        if (missing.Count == 0) output.WriteLine($"ZenLead.Api.http covers all {rows.Count} inventory rows.");
        else
        {
            output.WriteLine($"WARNING: ZenLead.Api.http has no request for {missing.Count} of {rows.Count} inventory rows:");
            foreach (var m in missing) output.WriteLine($"  {m.Key}");
        }
    }

    /// <summary>"GET {{host}}/api/v1/leads/{{leadId}}?page=2" → ("GET", "/api/v1/leads/{{leadId}}").</summary>
    public static IEnumerable<(string Method, string Path)> Parse(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            var m = RequestLine().Match(line);
            if (!m.Success) continue;
            var url = m.Groups["url"].Value;
            var path = HostVariable().Replace(url, "");        // {{ZenLead.Api_HostAddress}} or {{host}}
            path = path.Split('?')[0];
            if (!path.StartsWith('/')) path = "/" + path;
            yield return (m.Groups["method"].Value, path);
        }
    }

    /// <summary>Segment by segment: a route parameter ({id}) matches any one segment of the request, including a {{variable}}.</summary>
    public static bool Matches(string route, string path)
    {
        var r = route.Split('/');
        var p = path.Split('/');
        return r.Length == p.Length && r.Zip(p).All(x => x.First.StartsWith('{') || string.Equals(x.First, x.Second, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Parser_and_matcher_understand_the_file_conventions()
    {
        var parsed = Parse(["GET {{ZenLead.Api_HostAddress}}/api/v1/leads/{{leadId}}?x=1", "Authorization: Bearer x", "POST {{host}}/api/v1/campaigns/<campaign id>/steps HTTP/1.1"]).ToList();
        Assert.Equal([("GET", "/api/v1/leads/{{leadId}}"), ("POST", "/api/v1/campaigns/<campaign id>/steps")], parsed);
        Assert.True(Matches("/api/v1/leads/{id}", "/api/v1/leads/{{leadId}}"));
        Assert.False(Matches("/api/v1/leads/{id}", "/api/v1/leads"));
        Assert.False(Matches("/api/v1/leads/import", "/api/v1/leads/{{leadId}}/x"));
    }

    [GeneratedRegex(@"^(?<method>GET|POST|PUT|DELETE|PATCH)\s+(?<url>.+?)(\s+HTTP/\S+)?\s*$")]   // placeholders like <campaign id> contain spaces
    private static partial Regex RequestLine();

    [GeneratedRegex(@"^\{\{[^}]*(Host|host)[^}]*\}\}")]
    private static partial Regex HostVariable();
}
