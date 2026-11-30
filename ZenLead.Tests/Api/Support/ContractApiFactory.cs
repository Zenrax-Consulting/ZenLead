using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ZenLead.Application.Abstractions;
using ZenLead.Infrastructure.Persistence;
using ZenLead.Tests.Application.Csv;

namespace ZenLead.Tests.Api.Support;

/// <summary>
/// <see cref="ApiFactory"/> set up for the T02 contract tests: the deterministic fake AI (<c>Ai:Provider=Fake</c>, never OpenAI),
/// in-memory blob storage instead of Azurite, an ops admin email, and per-IP limits high enough that one test class never trips them
/// (rate limits have their own tests). Every test makes its own workspaces, so tests in a class never see each other's data.
/// </summary>
public class ContractApiFactory : ApiFactory
{
    public const string OpsEmail = "ops@zenlead.test";

    public InMemoryBlobStorage Blobs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        var settings = new Dictionary<string, string?>
        {
            ["Ai:Provider"] = "Fake",
            ["LeadSource:Provider"] = "Fake",
            ["Hangfire:AdminEmails:0"] = OpsEmail,
            ["RateLimits:AuthPermitLimit"] = "100000",
            ["RateLimits:RegisterPermitLimit"] = "100000",
            ["RateLimits:PickerPermitLimit"] = "100000",
            ["RateLimits:ForgotPermitLimit"] = "100000",
            ["RateLimits:UnsubscribePermitLimit"] = "100000",
            ["RateLimits:ReplyPermitLimit"] = "100000"
        };
        foreach (var (key, value) in settings) builder.UseSetting(key, value);
        builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(settings));
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<IBlobStorage>();
            s.AddSingleton<IBlobStorage>(Blobs);
        });
    }

    /// <summary>A fresh workspace with one active user, and a client that sends their token.</summary>
    public async Task<Tenant> NewTenantAsync(string? email = null)
    {
        email ??= $"user-{Guid.NewGuid():N}@zenlead.test";
        var (workspaceId, userId, token) = await CreateWorkspaceAndUserAsync($"Contract {Guid.NewGuid():N}", email);
        return new Tenant(workspaceId, userId, email, token, ClientFor(token));
    }

    /// <summary>Adds rows through a context with no current workspace (builders set WorkspaceId explicitly).</summary>
    public Task SeedAsync(Func<ZenLeadDbContext, Task> seed) => WithDbAsync(async db => { await seed(db); return 0; });
}

/// <summary>A workspace, its user and a client authenticated as that user.</summary>
public sealed record Tenant(Guid WorkspaceId, Guid UserId, string Email, string Token, HttpClient Client)
{
    public AuthenticationHeaderValue Bearer => new("Bearer", Token);
}
