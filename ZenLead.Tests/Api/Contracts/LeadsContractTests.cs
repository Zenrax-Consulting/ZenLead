using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using ZenLead.Domain.Entities;
using ZenLead.Domain.Enums;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;
using ZenLead.Tests.Support.Builders;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>HTTP contract for <c>/api/v1/leads</c> and <c>/api/v1/companies</c> (F11, F13): paging, sorting, filters, CRUD rules, tenancy.</summary>
public class LeadsContractTests(ContractApiFactory api) : IClassFixture<ContractApiFactory>
{
    private static readonly DateTime T0 = new(2026, 3, 1, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>Five leads whose name, email, status, company and created-at orders are all different and fully determined.</summary>
    private async Task<List<Lead>> SeedSortableAsync(Guid workspaceId)
    {
        var leads = new List<Lead>();
        await api.SeedAsync(async db =>
        {
            var companies = new[] { "delta", "alpha", "echo", "charlie", "bravo" }
                .Select(n => new CompanyBuilder(workspaceId).Named(n).Build()).ToArray();
            db.Companies.AddRange(companies);
            var names = new[] { "carol", "erin", "alice", "dave", "bob" };
            var emails = new[] { "e", "c", "a", "d", "b" };
            var statuses = new[] { LeadStatus.Replied, LeadStatus.New, LeadStatus.Bounced, LeadStatus.Contacted, LeadStatus.Unsubscribed };
            var hours = new[] { 3, 1, 4, 0, 2 };
            for (var i = 0; i < 5; i++)
                leads.Add(new LeadBuilder(workspaceId).Named(names[i]).WithEmail($"{emails[i]}-{Guid.NewGuid():N}@example.test")
                    .WithStatus(statuses[i]).AtCompany(companies[i]).CreatedAt(T0.AddHours(hours[i])).Build());
            for (var i = 0; i < 5; i++) leads[i].Company = companies[i];
            db.Leads.AddRange(leads);
            await db.SaveChangesAsync();
        });
        return leads;
    }

    private static List<string> Names(JsonNode page) => page["items"]!.AsArray().Select(i => i!["name"]!.GetValue<string>()).ToList();

    [Fact]
    [EndpointTest("GET /api/v1/leads")]
    public async Task List_returns_paging_metadata_and_only_the_callers_leads()
    {
        var a = await api.NewTenantAsync();
        var b = await api.NewTenantAsync();
        await api.SeedAsync(async db =>
        {
            for (var i = 0; i < 23; i++) db.Leads.Add(new LeadBuilder(a.WorkspaceId).Named($"lead {i:00}").CreatedAt(T0.AddMinutes(i)).Build());
            db.Leads.Add(new LeadBuilder(b.WorkspaceId).Named("not yours").Build());
            await db.SaveChangesAsync();
        });

        var page = await ApiAssert.OkJsonAsync(await a.Client.GetAsync("/api/v1/leads?page=3&pageSize=10&sort=name"));

        Assert.Equal(["items", "page", "pageSize", "total"], ApiAssert.PropertyNames(page));
        Assert.Equal(23, page["total"]!.GetValue<int>());
        Assert.Equal(3, page["page"]!.GetValue<int>());
        Assert.Equal(10, page["pageSize"]!.GetValue<int>());
        Assert.Equal(["lead 20", "lead 21", "lead 22"], Names(page));
        Assert.Equal(["company", "createdAt", "email", "emailVerificationStatus", "id", "name", "source", "sourceRunId", "status", "title"],
            ApiAssert.PropertyNames(page["items"]![0]!));

        // a page past the end is an empty page, not an error
        var past = await ApiAssert.OkJsonAsync(await a.Client.GetAsync("/api/v1/leads?page=9&pageSize=10"));
        Assert.Empty(past["items"]!.AsArray());
        Assert.Equal(23, past["total"]!.GetValue<int>());

        // B only ever sees its own lead
        var other = await ApiAssert.OkJsonAsync(await b.Client.GetAsync("/api/v1/leads?pageSize=100"));
        Assert.Equal(["not yours"], Names(other));
    }

    [Fact]
    [EndpointTest("GET /api/v1/leads")]
    public async Task List_defaults_are_page_1_size_25_newest_first()
    {
        var a = await api.NewTenantAsync();
        var leads = await SeedSortableAsync(a.WorkspaceId);
        var page = await ApiAssert.OkJsonAsync(await a.Client.GetAsync("/api/v1/leads"));
        Assert.Equal(1, page["page"]!.GetValue<int>());
        Assert.Equal(25, page["pageSize"]!.GetValue<int>());
        Assert.Equal(leads.OrderByDescending(l => l.CreatedAt).Select(l => l.Name), Names(page));
    }

    [Theory]
    [InlineData("pageSize=0", "PageSize")]
    [InlineData("pageSize=-1", "PageSize")]
    [InlineData("pageSize=101", "PageSize")]
    [InlineData("page=0", "Page")]
    [InlineData("sort=salary", "Sort")]
    [InlineData("sort=--name", "Sort")]
    [InlineData("status=Nope", "Status")]
    [InlineData("source=Nope", "Source")]
    [EndpointTest("GET /api/v1/leads")]
    public async Task List_rejects_out_of_range_paging_unknown_sort_and_bad_enums_with_400(string query, string field)
    {
        // pageSize is validated, never clamped: 1..100 (documented in docs/testing/api-contract-findings.md)
        var a = await api.NewTenantAsync();
        var response = await a.Client.GetAsync($"/api/v1/leads?{query}");
        if (field is "Status" or "Source")
            await ApiAssert.ProblemAsync(response, HttpStatusCode.BadRequest);   // model binding rejects the enum before the validator runs
        else
            await ApiAssert.ProblemAsync(response, HttpStatusCode.BadRequest, field);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("email")]
    [InlineData("status")]
    [InlineData("company")]
    [InlineData("createdAt")]
    [EndpointTest("GET /api/v1/leads")]
    public async Task Every_sort_key_sorts_both_directions(string key)
    {
        var a = await api.NewTenantAsync();
        var leads = await SeedSortableAsync(a.WorkspaceId);
        Func<Lead, object> by = key switch
        {
            "name" => l => l.Name,
            "email" => l => l.Email,
            "status" => l => (int)l.Status,
            "company" => l => l.Company!.Name,
            _ => l => l.CreatedAt
        };
        var ascending = leads.OrderBy(by, Comparer<object>.Create((x, y) => x is string s ? string.CompareOrdinal(s, (string)y) : Comparer<object>.Default.Compare(x, y)))
            .Select(l => l.Name).ToList();

        Assert.Equal(ascending, Names(await ApiAssert.OkJsonAsync(await a.Client.GetAsync($"/api/v1/leads?sort={key}"))));
        Assert.Equal(ascending.AsEnumerable().Reverse(), Names(await ApiAssert.OkJsonAsync(await a.Client.GetAsync($"/api/v1/leads?sort=-{key}"))));
    }

    [Fact]
    [EndpointTest("GET /api/v1/leads")]
    public async Task Filters_combine_and_q_treats_wildcards_literally()
    {
        var a = await api.NewTenantAsync();
        var runId = Guid.NewGuid();
        Guid companyId = default;
        await api.SeedAsync(async db =>
        {
            var acme = await new CompanyBuilder(a.WorkspaceId).Named("Acme").SaveAsync(db);
            companyId = acme.Id;
            db.Leads.AddRange(
                new LeadBuilder(a.WorkspaceId).Named("match").WithStatus(LeadStatus.Contacted).AtCompany(acme).FromSource(LeadSource.Discovery, runId).Build(),
                new LeadBuilder(a.WorkspaceId).Named("wrong status").WithStatus(LeadStatus.New).AtCompany(acme).FromSource(LeadSource.Discovery, runId).Build(),
                new LeadBuilder(a.WorkspaceId).Named("wrong source").WithStatus(LeadStatus.Contacted).AtCompany(acme).FromSource(LeadSource.Csv).Build(),
                new LeadBuilder(a.WorkspaceId).Named("no company").WithStatus(LeadStatus.Contacted).FromSource(LeadSource.Discovery, runId).Build(),
                new LeadBuilder(a.WorkspaceId).Named("100% sure_thing").Build(),
                new LeadBuilder(a.WorkspaceId).Named("1000 sureXthing").Build());
            await db.SaveChangesAsync();
        });

        var filtered = await ApiAssert.OkJsonAsync(await a.Client.GetAsync(
            $"/api/v1/leads?status=Contacted&companyId={companyId}&source=Discovery&sourceRunId={runId}"));
        Assert.Equal(["match"], Names(filtered));

        Assert.Equal(["100% sure_thing"], Names(await ApiAssert.OkJsonAsync(await a.Client.GetAsync("/api/v1/leads?q=0%25%20sure_"))));
        await ApiAssert.ProblemAsync(await a.Client.GetAsync($"/api/v1/leads?q={new string('x', 101)}"), HttpStatusCode.BadRequest, "Q");
    }

    [Fact]
    [EndpointTest("POST /api/v1/leads")]
    [EndpointTest("GET /api/v1/leads/{id}")]
    public async Task Create_returns_201_with_location_and_the_lead_reads_back()
    {
        var a = await api.NewTenantAsync();
        var response = await a.Client.PostAsJsonAsync("/api/v1/leads",
            new { name = "Jane Doe", email = "Jane.Doe@Example.test", title = "CTO", companyName = "Acme", companyDomain = "acme.test" });

        var created = await ApiAssert.OkJsonAsync(response, HttpStatusCode.Created);
        var id = created["id"]!.GetValue<Guid>();
        Assert.Equal($"/api/v1/leads/{id}", response.Headers.Location?.AbsolutePath);
        Assert.Equal("jane.doe@example.test", created["email"]!.GetValue<string>());
        Assert.Equal("New", created["status"]!.GetValue<string>());
        Assert.Equal("Manual", created["source"]!.GetValue<string>());
        Assert.Equal("Acme", created["company"]!["name"]!.GetValue<string>());

        var read = await ApiAssert.OkJsonAsync(await a.Client.GetAsync($"/api/v1/leads/{id}"));

        // F-04 pinned: the create response serialises the in-memory UTC DateTime ("…Z"); the read-back comes from the database with
        // DateTimeKind.Unspecified and loses the "Z". Same instant, different string. When F29 adds a UTC converter, compare whole bodies.
        var createdAt = created["createdAt"]!.GetValue<string>();
        var readAt = read["createdAt"]!.GetValue<string>();
        Assert.EndsWith("Z", createdAt);
        Assert.Equal(createdAt.TrimEnd('Z'), readAt);
        created.AsObject().Remove("createdAt");
        read.AsObject().Remove("createdAt");
        Assert.Equal(created.ToJsonString(), read.ToJsonString());
    }

    [Fact]
    [EndpointTest("POST /api/v1/leads")]
    public async Task Create_validation_is_a_problem_with_field_errors_and_duplicate_email_is_409()
    {
        var a = await api.NewTenantAsync();
        await ApiAssert.ProblemAsync(await a.Client.PostAsJsonAsync("/api/v1/leads", new { name = "", email = "not-an-email" }),
            HttpStatusCode.BadRequest, "Name", "Email");

        var email = $"dup-{Guid.NewGuid():N}@example.test";
        await ApiAssert.StatusAsync(await a.Client.PostAsJsonAsync("/api/v1/leads", new { name = "One", email }), HttpStatusCode.Created);
        await ApiAssert.MessageErrorAsync(await a.Client.PostAsJsonAsync("/api/v1/leads", new { name = "Two", email = email.ToUpperInvariant() }),
            HttpStatusCode.Conflict);

        // the same address in another workspace is not a duplicate
        var b = await api.NewTenantAsync();
        await ApiAssert.StatusAsync(await b.Client.PostAsJsonAsync("/api/v1/leads", new { name = "Mine", email }), HttpStatusCode.Created);
    }

    [Fact]
    [EndpointTest("PUT /api/v1/leads/{id}")]
    public async Task Update_applies_allowed_transitions_and_409s_the_rest()
    {
        var a = await api.NewTenantAsync();
        var lead = new LeadBuilder(a.WorkspaceId).WithStatus(LeadStatus.New).Build();
        await api.SeedAsync(async db => { db.Leads.Add(lead); await db.SaveChangesAsync(); });

        var updated = await ApiAssert.OkJsonAsync(await a.Client.PutAsJsonAsync($"/api/v1/leads/{lead.Id}",
            new { name = "  Renamed  ", title = "VP", status = "Contacted", companyName = "Globex", companyDomain = (string?)null }));
        Assert.Equal("Renamed", updated["name"]!.GetValue<string>());
        Assert.Equal("Contacted", updated["status"]!.GetValue<string>());
        Assert.Equal("Globex", updated["company"]!["name"]!.GetValue<string>());

        await ApiAssert.MessageErrorAsync(await a.Client.PutAsJsonAsync($"/api/v1/leads/{lead.Id}",
            new { name = "Renamed", status = "New" }), HttpStatusCode.Conflict);
        await ApiAssert.ProblemAsync(await a.Client.PutAsJsonAsync($"/api/v1/leads/{lead.Id}",
            new { name = "", status = "Contacted" }), HttpStatusCode.BadRequest, "Name");
    }

    [Fact]
    [EndpointTest("DELETE /api/v1/leads/{id}")]
    [EndpointTest("GET /api/v1/leads/{id}")]
    public async Task Delete_is_204_then_the_soft_deleted_lead_is_404_everywhere()
    {
        var a = await api.NewTenantAsync();
        var lead = new LeadBuilder(a.WorkspaceId).Build();
        await api.SeedAsync(async db => { db.Leads.Add(lead); await db.SaveChangesAsync(); });

        await ApiAssert.EmptyAsync(await a.Client.DeleteAsync($"/api/v1/leads/{lead.Id}"), HttpStatusCode.NoContent);

        await ApiAssert.ProblemAsync(await a.Client.GetAsync($"/api/v1/leads/{lead.Id}"), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await a.Client.DeleteAsync($"/api/v1/leads/{lead.Id}"), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await a.Client.PutAsJsonAsync($"/api/v1/leads/{lead.Id}", new { name = "x", status = "New" }), HttpStatusCode.NotFound);
        Assert.Empty((await ApiAssert.OkJsonAsync(await a.Client.GetAsync("/api/v1/leads")))["items"]!.AsArray());
    }

    [Fact]
    [EndpointTest("GET /api/v1/leads/{id}")]
    [EndpointTest("PUT /api/v1/leads/{id}")]
    [EndpointTest("DELETE /api/v1/leads/{id}")]
    public async Task Workspace_B_gets_the_same_404_as_a_random_id_on_workspace_As_lead()
    {
        var a = await api.NewTenantAsync();
        var b = await api.NewTenantAsync();
        var lead = new LeadBuilder(a.WorkspaceId).Build();
        await api.SeedAsync(async db => { db.Leads.Add(lead); await db.SaveChangesAsync(); });

        var body = new { name = "Hijack", status = "Contacted" };
        await ApiAssert.ProblemAsync(await b.Client.GetAsync($"/api/v1/leads/{lead.Id}"), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await b.Client.PutAsJsonAsync($"/api/v1/leads/{lead.Id}", body), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await b.Client.DeleteAsync($"/api/v1/leads/{lead.Id}"), HttpStatusCode.NotFound);

        // untouched for its owner
        var mine = await ApiAssert.OkJsonAsync(await a.Client.GetAsync($"/api/v1/leads/{lead.Id}"));
        Assert.Equal(lead.Name, mine["name"]!.GetValue<string>());
        Assert.Equal("New", mine["status"]!.GetValue<string>());
    }

    [Fact]
    [EndpointTest("GET /api/v1/companies")]
    [EndpointTest("GET /api/v1/companies/{id}")]
    public async Task Companies_search_and_get_are_scoped_and_capped()
    {
        var a = await api.NewTenantAsync();
        var b = await api.NewTenantAsync();
        Company acme = null!;
        await api.SeedAsync(async db =>
        {
            for (var i = 0; i < 25; i++) db.Companies.Add(new CompanyBuilder(a.WorkspaceId).Named($"Acme {i:00}").Build());
            acme = new CompanyBuilder(a.WorkspaceId).Named("Acme Prime").WithDomain("acme.test").InIndustry("Software").InCountry("US").Build();
            db.Companies.Add(acme);
            await db.SaveChangesAsync();
        });

        var list = (await ApiAssert.OkJsonAsync(await a.Client.GetAsync("/api/v1/companies?q=Acme"))).AsArray();
        Assert.Equal(20, list.Count);
        Assert.Equal(["country", "domain", "id", "industry", "name"], ApiAssert.PropertyNames(list[0]!));
        await ApiAssert.MessageErrorAsync(await a.Client.GetAsync($"/api/v1/companies?q={new string('x', 101)}"), HttpStatusCode.BadRequest);

        var one = await ApiAssert.OkJsonAsync(await a.Client.GetAsync($"/api/v1/companies/{acme.Id}"));
        Assert.Equal("acme.test", one["domain"]!.GetValue<string>());

        // workspace B: A's company is a 404 and never in B's search
        await ApiAssert.ProblemAsync(await b.Client.GetAsync($"/api/v1/companies/{acme.Id}"), HttpStatusCode.NotFound);
        Assert.Empty((await ApiAssert.OkJsonAsync(await b.Client.GetAsync("/api/v1/companies?q=Acme"))).AsArray());
    }
}
