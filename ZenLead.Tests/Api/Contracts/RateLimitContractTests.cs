using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>Every configurable per-IP limit set to one request, so the second call in a test is the rejected one.</summary>
public class OnePermitApiFactory : ApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        foreach (var key in new[] { "Auth", "Register", "Picker", "Forgot", "Unsubscribe" })
            builder.UseSetting($"RateLimits:{key}PermitLimit", "1");
    }
}

/// <summary>
/// The shape of a 429 from the rate limiter: <c>Retry-After: 60</c> and no body (F-01). Each test uses a different policy, since all
/// TestServer requests share one "IP". Partitioning by real client IP is checked against the running host in the black-box suite.
/// </summary>
public class RateLimitContractTests(OnePermitApiFactory api) : IClassFixture<OnePermitApiFactory>
{
    private HttpClient Anonymous => api.ClientFor(null);

    private static async Task AssertRejectedAsync(HttpResponseMessage response)
    {
        await ApiAssert.EmptyAsync(response, HttpStatusCode.TooManyRequests);
        Assert.Equal(TimeSpan.FromSeconds(60), response.Headers.RetryAfter?.Delta);
    }

    [Fact]
    [EndpointTest("POST /api/v1/auth/login")]
    public async Task Login_burst_gets_429_with_retry_after()
    {
        var body = new { email = "burst@contract.test", password = "Wrong-password-1!" };
        await ApiAssert.StatusAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/login", body), HttpStatusCode.Unauthorized);
        await AssertRejectedAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/login", body));
    }

    [Fact]
    [EndpointTest("POST /api/v1/auth/register")]
    public async Task Register_burst_gets_429_with_retry_after()
    {
        var body = new { email = "x", password = "", displayName = "", workspaceId = Guid.Empty };
        await ApiAssert.StatusAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/register", body), HttpStatusCode.BadRequest);
        await AssertRejectedAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/register", body));
    }

    [Fact]
    [EndpointTest("GET /api/v1/workspaces")]
    public async Task Picker_burst_gets_429_with_retry_after()
    {
        await ApiAssert.StatusAsync(await Anonymous.GetAsync("/api/v1/workspaces?q=a"), HttpStatusCode.OK);
        await AssertRejectedAsync(await Anonymous.GetAsync("/api/v1/workspaces?q=a"));
    }

    [Fact]
    [EndpointTest("POST /api/v1/auth/forgot-password")]
    public async Task Forgot_burst_gets_429_with_retry_after()
    {
        await ApiAssert.StatusAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = "a@contract.test" }), HttpStatusCode.OK);
        await AssertRejectedAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = "a@contract.test" }));
    }

    [Fact]
    [EndpointTest("GET /api/v1/unsubscribe/{token}")]
    public async Task Unsubscribe_burst_gets_429_with_retry_after()
    {
        await ApiAssert.StatusAsync(await Anonymous.GetAsync("/api/v1/unsubscribe/not-a-token"), HttpStatusCode.NotFound);
        await AssertRejectedAsync(await Anonymous.GetAsync("/api/v1/unsubscribe/not-a-token"));
    }
}
