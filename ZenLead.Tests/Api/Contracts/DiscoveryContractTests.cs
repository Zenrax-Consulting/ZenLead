using System.Net;
using System.Net.Http.Json;
using ZenLead.Domain.Enums;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;
using ZenLead.Tests.Support.Builders;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>
/// HTTP contract for <c>/api/v1/target-profiles</c> and <c>/api/v1/discovery</c> (F14). The fake lead source is used; runs stay queued
/// because Hangfire is off in the test host (the run job itself is T05's).
/// </summary>
public class DiscoveryContractTests(ContractApiFactory api) : IClassFixture<ContractApiFactory>
{
    private static object Criteria(params string[] countries)
        => new { jobTitles = new[] { "CTO" }, industries = Array.Empty<string>(), countries, companySizeMin = (int?)null, companySizeMax = (int?)null, companyDomains = Array.Empty<string>() };

    private static async Task<Guid> CreateProfileAsync(Tenant t, string name = "CTOs in the UK")
        => (await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync("/api/v1/target-profiles", new { name, criteria = Criteria("GB") }),
            HttpStatusCode.Created))["id"]!.GetValue<Guid>();

    [Fact]
    [EndpointTest("POST /api/v1/target-profiles")]
    [EndpointTest("GET /api/v1/target-profiles")]
    [EndpointTest("PUT /api/v1/target-profiles/{id}")]
    [EndpointTest("DELETE /api/v1/target-profiles/{id}")]
    public async Task Profile_crud_shapes_and_validation()
    {
        var t = await api.NewTenantAsync();
        var created = await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync("/api/v1/target-profiles",
            new { name = "  CTOs  ", criteria = Criteria("GB") }), HttpStatusCode.Created);
        Assert.Equal(["createdAt", "criteria", "id", "name", "sourceLeadId"], ApiAssert.PropertyNames(created));
        Assert.Equal(["companyDomains", "companySizeMax", "companySizeMin", "countries", "industries", "jobTitles"], ApiAssert.PropertyNames(created["criteria"]!));
        Assert.Equal("CTOs", created["name"]!.GetValue<string>());
        var id = created["id"]!.GetValue<Guid>();

        Assert.Single((await ApiAssert.OkJsonAsync(await t.Client.GetAsync("/api/v1/target-profiles"))).AsArray());

        var updated = await ApiAssert.OkJsonAsync(await t.Client.PutAsJsonAsync($"/api/v1/target-profiles/{id}", new { name = "Renamed", criteria = Criteria("US") }));
        Assert.Equal("US", updated["criteria"]!["countries"]![0]!.GetValue<string>());

        // two layers, same problem shape: a null non-nullable member fails [ApiController] model validation before FluentValidation runs
        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync("/api/v1/target-profiles", new { name = "x", criteria = (object?)null }),
            HttpStatusCode.BadRequest, "Criteria");
        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync("/api/v1/target-profiles", new { name = "", criteria = Criteria("GB") }),
            HttpStatusCode.BadRequest, "Name");

        await ApiAssert.EmptyAsync(await t.Client.DeleteAsync($"/api/v1/target-profiles/{id}"), HttpStatusCode.NoContent);
        await ApiAssert.ProblemAsync(await t.Client.DeleteAsync($"/api/v1/target-profiles/{id}"), HttpStatusCode.NotFound);
    }

    [Fact]
    [EndpointTest("POST /api/v1/target-profiles/from-leads")]
    public async Task From_leads_needs_1_to_500_ids_and_another_workspaces_ids_resolve_to_404()
    {
        var a = await api.NewTenantAsync();
        var b = await api.NewTenantAsync();
        var mine = new LeadBuilder(a.WorkspaceId).WithTitle("CTO").Build();
        var theirs = new LeadBuilder(b.WorkspaceId).WithTitle("CFO").Build();
        await api.SeedAsync(async db => { db.Leads.AddRange(mine, theirs); await db.SaveChangesAsync(); });

        await ApiAssert.ProblemAsync(await a.Client.PostAsJsonAsync("/api/v1/target-profiles/from-leads", new { leadIds = Array.Empty<Guid>() }),
            HttpStatusCode.BadRequest, "LeadIds");
        await ApiAssert.ProblemAsync(await a.Client.PostAsJsonAsync("/api/v1/target-profiles/from-leads",
            new { leadIds = Enumerable.Range(0, 501).Select(_ => Guid.NewGuid()) }), HttpStatusCode.BadRequest, "LeadIds");

        await ApiAssert.ProblemAsync(await a.Client.PostAsJsonAsync("/api/v1/target-profiles/from-leads", new { leadIds = new[] { theirs.Id } }),
            HttpStatusCode.NotFound);

        var suggested = await ApiAssert.OkJsonAsync(await a.Client.PostAsJsonAsync("/api/v1/target-profiles/from-leads",
            new { leadIds = new[] { mine.Id, theirs.Id } }));
        Assert.Equal(["criteria", "name", "sourceLeadId"], ApiAssert.PropertyNames(suggested));
        Assert.Equal(["CTO"], suggested["criteria"]!["jobTitles"]!.AsArray().Select(x => x!.GetValue<string>()));   // B's lead ignored
        Assert.Empty((await ApiAssert.OkJsonAsync(await a.Client.GetAsync("/api/v1/target-profiles"))).AsArray());       // nothing saved

        await ApiAssert.MessageErrorAsync(await a.Client.PostAsJsonAsync("/api/v1/target-profiles/from-leads",
            new { leadIds = new[] { mine.Id }, onlyReplied = true }), HttpStatusCode.BadRequest);
    }

    [Fact]
    [EndpointTest("POST /api/v1/target-profiles/{id}/runs")]
    [EndpointTest("GET /api/v1/discovery/runs/{id}")]
    [EndpointTest("GET /api/v1/discovery/runs")]
    public async Task Start_run_is_202_with_location_a_second_is_409_and_max_over_the_cap_is_400()
    {
        var t = await api.NewTenantAsync();
        var profile = await CreateProfileAsync(t);

        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync($"/api/v1/target-profiles/{profile}/runs", new { maxLeads = 101 }),
            HttpStatusCode.BadRequest, "MaxLeads");
        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync($"/api/v1/target-profiles/{profile}/runs", new { maxLeads = 0 }),
            HttpStatusCode.BadRequest, "MaxLeads");

        var response = await t.Client.PostAsJsonAsync($"/api/v1/target-profiles/{profile}/runs", new { maxLeads = 10 });
        var run = await ApiAssert.OkJsonAsync(response, HttpStatusCode.Accepted);
        var runId = run["id"]!.GetValue<Guid>();
        Assert.Equal($"/api/v1/discovery/runs/{runId}", response.Headers.Location?.OriginalString);
        Assert.Equal(
            ["createdAt", "creditsUsed", "failureReason", "finishedAt", "foundCount", "id", "importedCount", "noEmailCount", "provider",
             "requestedCount", "skippedDuplicateCount", "skippedSuppressedCount", "status", "targetProfileId"],
            ApiAssert.PropertyNames(run));

        // one run at a time per workspace (the rule F14 settled: 409 while one is queued or running)
        await ApiAssert.MessageErrorAsync(await t.Client.PostAsJsonAsync($"/api/v1/target-profiles/{profile}/runs", new { maxLeads = 10 }),
            HttpStatusCode.Conflict);

        var status = await ApiAssert.OkJsonAsync(await t.Client.GetAsync($"/api/v1/discovery/runs/{runId}"));
        Assert.Equal(10, status["requestedCount"]!.GetValue<int>());
        var runs = (await ApiAssert.OkJsonAsync(await t.Client.GetAsync($"/api/v1/discovery/runs?targetProfileId={profile}"))).AsArray();
        Assert.Equal([runId], runs.Select(r => r!["id"]!.GetValue<Guid>()));
        Assert.Empty((await ApiAssert.OkJsonAsync(await t.Client.GetAsync($"/api/v1/discovery/runs?targetProfileId={Guid.NewGuid()}"))).AsArray());
    }

    [Fact]
    [EndpointTest("GET /api/v1/discovery/credits")]
    public async Task Credits_reports_used_cap_remaining_and_the_per_run_max()
    {
        var t = await api.NewTenantAsync();
        var credits = await ApiAssert.OkJsonAsync(await t.Client.GetAsync("/api/v1/discovery/credits"));
        Assert.Equal(["cap", "maxLeadsPerRun", "providerRemaining", "remaining", "used"], ApiAssert.PropertyNames(credits));
        Assert.Equal(0, credits["used"]!.GetValue<int>());
        Assert.Equal(credits["cap"]!.GetValue<int>(), credits["remaining"]!.GetValue<int>());
        Assert.Equal(100, credits["maxLeadsPerRun"]!.GetValue<int>());
    }

    [Fact]
    [EndpointTest("PUT /api/v1/target-profiles/{id}")]
    [EndpointTest("DELETE /api/v1/target-profiles/{id}")]
    [EndpointTest("POST /api/v1/target-profiles/{id}/runs")]
    [EndpointTest("GET /api/v1/discovery/runs/{id}")]
    [EndpointTest("GET /api/v1/discovery/runs")]
    [EndpointTest("GET /api/v1/target-profiles")]
    public async Task Workspace_B_gets_404_on_workspace_As_profile_and_run_and_never_lists_them()
    {
        var a = await api.NewTenantAsync();
        var b = await api.NewTenantAsync();
        var profile = await CreateProfileAsync(a);
        var run = (await ApiAssert.OkJsonAsync(await a.Client.PostAsJsonAsync($"/api/v1/target-profiles/{profile}/runs", new { maxLeads = 5 }),
            HttpStatusCode.Accepted))["id"]!.GetValue<Guid>();

        await ApiAssert.ProblemAsync(await b.Client.PutAsJsonAsync($"/api/v1/target-profiles/{profile}", new { name = "Mine now", criteria = Criteria("FR") }),
            HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await b.Client.DeleteAsync($"/api/v1/target-profiles/{profile}"), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await b.Client.PostAsJsonAsync($"/api/v1/target-profiles/{profile}/runs", new { maxLeads = 5 }), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await b.Client.GetAsync($"/api/v1/discovery/runs/{run}"), HttpStatusCode.NotFound);
        Assert.Empty((await ApiAssert.OkJsonAsync(await b.Client.GetAsync("/api/v1/target-profiles"))).AsArray());
        Assert.Empty((await ApiAssert.OkJsonAsync(await b.Client.GetAsync("/api/v1/discovery/runs"))).AsArray());
        Assert.Empty((await ApiAssert.OkJsonAsync(await b.Client.GetAsync($"/api/v1/discovery/runs?targetProfileId={profile}"))).AsArray());

        var mine = (await ApiAssert.OkJsonAsync(await a.Client.GetAsync("/api/v1/target-profiles"))).AsArray();
        Assert.Equal("CTOs in the UK", Assert.Single(mine)!["name"]!.GetValue<string>());
    }
}
