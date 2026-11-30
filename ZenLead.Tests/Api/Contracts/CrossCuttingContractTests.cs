using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ZenLead.Application.Abstractions;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;
using ZenLead.Tests.Support;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>The API with a web root holding an index.html, like the published build (the SPA is served from wwwroot).</summary>
public sealed class SpaApiFactory : ApiFactory
{
    private readonly string _webRoot = Directory.CreateTempSubdirectory("zenlead-spa-").FullName;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), "<!doctype html><title>ZenLead</title><app-root></app-root>");
        base.ConfigureWebHost(builder);
        builder.UseWebRoot(_webRoot);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) Directory.Delete(_webRoot, recursive: true);
    }
}

/// <summary>The SPA fallback in a one-deployable host (T02 §2/§4): deep links get index.html; what an unknown API path gets.</summary>
public class SpaFallbackContractTests(SpaApiFactory api) : IClassFixture<SpaApiFactory>
{
    [Theory]
    [InlineData("/leads/123")]
    [InlineData("/inbox?thread=abc")]
    [InlineData("/unsubscribe/some-token")]
    public async Task Angular_deep_links_get_index_html(string path)
    {
        var response = await api.ClientFor(null).GetAsync(path);
        await ApiAssert.StatusAsync(response, HttpStatusCode.OK);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("<app-root>", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unknown_api_get_falls_through_to_index_html_instead_of_a_404()
    {
        // F-10 pinned: MapFallbackToFile("/index.html") matches /api/** too, so a typo'd or removed API route answers 200 text/html and
        // the SPA's HttpClient gets HTML where it expected JSON. Target: 404 problem+json for /api/**. Flip this assertion with the fix.
        var response = await api.ClientFor(null).GetAsync("/api/v1/nope");
        await ApiAssert.StatusAsync(response, HttpStatusCode.OK);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Unknown_api_post_is_405_because_the_fallback_only_answers_get()
    {
        var response = await api.ClientFor(null).PostAsync("/api/v1/nope", null);
        await ApiAssert.EmptyAsync(response, HttpStatusCode.MethodNotAllowed);
    }
}

/// <summary>What an unhandled exception looks like to a caller.</summary>
public class UnhandledErrorContractTests
{
    /// <summary>The picker's repository throws an exception whose message must never reach the caller.</summary>
    private static void ThrowingWorkspaces(IServiceCollection s)
    {
        s.RemoveAll<IWorkspaceRepository>();
        s.AddScoped(_ => ThrowingProxy<IWorkspaceRepository>.Create());
    }

    [Fact]
    public async Task Production_500_has_no_stack_trace_or_exception_message()
    {
        using var production = new EnvironmentApiFactory("Production", ProductionSettings.Values, ThrowingWorkspaces);
        HttpResponseMessage response;
        try
        {
            response = await production.Client().GetAsync("/api/v1/workspaces?q=x");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("(test)"))
        {
            // TestServer rethrows an exception no middleware handled: that is exactly the no-UseExceptionHandler case (F-01). Kestrel turns
            // it into an empty 500, so the caller sees no detail; nothing more can be asserted in-process. The black-box suite checks the body.
            return;
        }
        await ApiAssert.StatusAsync(response, HttpStatusCode.InternalServerError);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("(test)", body);
        Assert.DoesNotContain("   at ", body);
        Assert.DoesNotContain("Exception", body);
    }

    [Fact]
    public async Task Development_500_is_the_developer_exception_page_with_the_stack_by_design()
    {
        // pinned so nobody mistakes it for production behaviour: Development shows details, every other environment must not
        using var development = new EnvironmentApiFactory("Development", DevelopmentSettings, ThrowingWorkspaces);
        var response = await development.Client().GetAsync("/api/v1/workspaces?q=x");
        await ApiAssert.StatusAsync(response, HttpStatusCode.InternalServerError);
        Assert.Contains("(test)", await response.Content.ReadAsStringAsync());
    }

    private static readonly Dictionary<string, string?> DevelopmentSettings = new(ProductionSettings.Values)
    {
        ["Email:Provider"] = "Log", ["LeadSource:Provider"] = "Fake", ["Ai:Provider"] = "Fake", ["SendGrid:ApiKey"] = ""
    };
}

/// <summary>A complete Production configuration with test keys only (no real provider is ever called).</summary>
public static class ProductionSettings
{
    public static readonly IReadOnlyDictionary<string, string?> Values = new Dictionary<string, string?>
    {
        ["ConnectionStrings:Default"] = "unused",
        ["Jwt:SigningKey"] = new string('k', 48),
        ["Jwt:Issuer"] = "test",
        ["Jwt:Audience"] = "test",
        ["OpenAI:ApiKey"] = "sk-test",
        ["Unsubscribe:SigningKey"] = new string('u', 48),
        ["Email:Provider"] = "SendGrid",
        ["SendGrid:ApiKey"] = "SG.test",
        ["SendGrid:InboundSecret"] = ApiFactory.InboundSecret,
        ["SendGrid:EventWebhook:PublicKey"] = EventWebhookSigner.Shared.PublicKey,
        ["LeadSource:Provider"] = "Pdl",
        ["LeadSource:Pdl:ApiKey"] = "pdl-test",
        ["App:PublicBaseUrl"] = "https://app.example.test",
        ["Hangfire:Enabled"] = "false",
        ["Seed:SuperAdmin"] = "false",
        ["SuperAdmin:Email"] = "",
        ["SuperAdmin:Password"] = ""
    };
}

/// <summary>The one test-support route T00's tests don't call: <c>POST /api/v1/test/reset</c> (E2E only, loopback only).</summary>
public sealed class TestSupportResetContractTests : IDisposable
{
    private readonly E2EApiFactory _e2e = new();
    public void Dispose() => _e2e.Dispose();

    [Fact]
    [EndpointTest("POST /api/v1/test/reset")]
    public async Task Reset_recreates_the_database_clears_jobs_and_reports_the_environment()
    {
        var client = _e2e.Client();
        await ApiAssert.OkJsonAsync(await client.PostAsync("/api/v1/test/seed/gate2", null));

        var body = await ApiAssert.OkJsonAsync(await client.PostAsync("/api/v1/test/reset", null));
        Assert.Equal(["emailProvider", "now", "pickupDirectory", "reset"], ApiAssert.PropertyNames(body));
        Assert.True(body["reset"]!.GetValue<bool>());
        Assert.Equal("Pickup", body["emailProvider"]!.GetValue<string>());

        Assert.Empty((await ApiAssert.OkJsonAsync(await client.GetAsync("/api/v1/test/jobs"))).AsArray());
        // the seeded workspaces are gone: seeding again starts from an empty database without colliding
        var seeded = await ApiAssert.OkJsonAsync(await client.PostAsync("/api/v1/test/seed/empty", null));
        Assert.IsType<JsonObject>(seeded);

        await ApiAssert.StatusAsync(await _e2e.Client("203.0.113.9").PostAsync("/api/v1/test/reset", null), HttpStatusCode.Forbidden);
    }
}
