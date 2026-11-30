using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;
using ZenLead.Tests.Support.Builders;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>HTTP contract for <c>/api/v1/workspaces*</c> (F20 picker, F23 time zone) and <c>/api/v1/admin/workspaces</c> (F19).</summary>
public class WorkspacesContractTests(ContractApiFactory api) : IClassFixture<ContractApiFactory>
{
    private HttpClient Anonymous => api.ClientFor(null);

    [Fact]
    [EndpointTest("GET /api/v1/workspaces")]
    public async Task Picker_returns_at_most_20_and_only_id_and_name()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        await api.SeedAsync(async db =>
        {
            for (var i = 0; i < 22; i++)
                db.Workspaces.Add(new WorkspaceBuilder().Named($"Picker {tag} {i:00}").WithAdminEmail($"secret-{i}@picker.test").Build());
            await db.SaveChangesAsync();
        });

        var list = (await ApiAssert.OkJsonAsync(await Anonymous.GetAsync($"/api/v1/workspaces?q=Picker {tag}"))).AsArray();
        Assert.Equal(20, list.Count);
        Assert.All(list, w => Assert.Equal(["id", "name"], ApiAssert.PropertyNames(w!)));   // never the admin email or time zone

        // empty and missing q both answer (capped), never 400
        Assert.InRange((await ApiAssert.OkJsonAsync(await Anonymous.GetAsync("/api/v1/workspaces?q="))).AsArray().Count, 1, 20);
        Assert.InRange((await ApiAssert.OkJsonAsync(await Anonymous.GetAsync("/api/v1/workspaces"))).AsArray().Count, 1, 20);
    }

    [Fact]
    [EndpointTest("GET /api/v1/workspaces")]
    public async Task Picker_treats_percent_and_underscore_literally_and_ignores_an_overlong_q()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        await api.SeedAsync(async db =>
        {
            db.Workspaces.Add(new WorkspaceBuilder().Named($"Lit {tag} 100%_off").Build());
            db.Workspaces.Add(new WorkspaceBuilder().Named($"Lit {tag} 1000Xoff").Build());
            await db.SaveChangesAsync();
        });

        var names = (await ApiAssert.OkJsonAsync(await Anonymous.GetAsync($"/api/v1/workspaces?q={tag} 100%25_"))).AsArray()
            .Select(w => w!["name"]!.GetValue<string>()).ToList();
        Assert.Equal([$"Lit {tag} 100%_off"], names);

        // q over 100 characters is treated as no filter (documented behaviour, not a 400)
        await ApiAssert.OkJsonAsync(await Anonymous.GetAsync($"/api/v1/workspaces?q={new string('x', 101)}"));
    }

    [Fact]
    [EndpointTest("GET /api/v1/workspaces/current")]
    public async Task Current_returns_only_id_and_name_of_the_callers_workspace()
    {
        var a = await api.NewTenantAsync();
        var body = await ApiAssert.OkJsonAsync(await a.Client.GetAsync("/api/v1/workspaces/current"));
        Assert.Equal(["id", "name"], ApiAssert.PropertyNames(body));
        Assert.Equal(a.WorkspaceId, body["id"]!.GetValue<Guid>());

        var (_, superToken) = await api.CreateSuperAdminAsync();
        await ApiAssert.EmptyAsync(await api.ClientFor(superToken).GetAsync("/api/v1/workspaces/current"), HttpStatusCode.Forbidden);
        await ApiAssert.EmptyAsync(await Anonymous.GetAsync("/api/v1/workspaces/current"), HttpStatusCode.Unauthorized);
    }

    [Fact]
    [EndpointTest("PUT /api/v1/workspaces/current/time-zone")]
    public async Task Time_zone_204_on_an_iana_id_400_problem_otherwise()
    {
        var a = await api.NewTenantAsync();
        await ApiAssert.EmptyAsync(await a.Client.PutAsJsonAsync("/api/v1/workspaces/current/time-zone", new { timeZone = "Asia/Dubai" }),
            HttpStatusCode.NoContent);
        await ApiAssert.ProblemAsync(await a.Client.PutAsJsonAsync("/api/v1/workspaces/current/time-zone", new { timeZone = "Mars/Olympus" }),
            HttpStatusCode.BadRequest, "TimeZone");
        await ApiAssert.ProblemAsync(await a.Client.PutAsJsonAsync("/api/v1/workspaces/current/time-zone", new { timeZone = (string?)null }),
            HttpStatusCode.BadRequest, "TimeZone");
    }

    [Fact]
    [EndpointTest("PUT /api/v1/workspaces/current/time-zone")]
    [EndpointTest("GET /api/v1/workspaces/current")]
    public async Task Workspace_B_can_only_ever_change_and_read_its_own_workspace()
    {
        // "current" has no id in the route: the workspace comes from the token, so B's calls can never reach A's row
        var a = await api.NewTenantAsync();
        var b = await api.NewTenantAsync();

        await ApiAssert.EmptyAsync(await b.Client.PutAsJsonAsync("/api/v1/workspaces/current/time-zone", new { timeZone = "Pacific/Auckland" }),
            HttpStatusCode.NoContent);

        var zones = await api.WithDbAsync(db => db.Workspaces.Where(w => w.Id == a.WorkspaceId || w.Id == b.WorkspaceId)
            .ToDictionaryAsync(w => w.Id, w => w.TimeZone));
        Assert.Equal("UTC", zones[a.WorkspaceId]);
        Assert.Equal("Pacific/Auckland", zones[b.WorkspaceId]);
        Assert.Equal(b.WorkspaceId, (await ApiAssert.OkJsonAsync(await b.Client.GetAsync("/api/v1/workspaces/current")))["id"]!.GetValue<Guid>());
    }

    [Fact]
    [EndpointTest("POST /api/v1/admin/workspaces")]
    [EndpointTest("GET /api/v1/admin/workspaces")]
    public async Task Admin_create_is_201_with_the_admin_shape_and_the_list_has_no_tenant_content_fields()
    {
        var (_, token) = await api.CreateSuperAdminAsync();
        var client = api.ClientFor(token);
        var name = $"Admin {Guid.NewGuid():N}";

        var created = await ApiAssert.OkJsonAsync(await client.PostAsJsonAsync("/api/v1/admin/workspaces",
            new { name, adminEmail = "Owner@Admin.test", timeZone = "Europe/London" }), HttpStatusCode.Created);
        var shape = new[] { "adminEmail", "createdAt", "id", "name", "timeZone", "userCount" };
        Assert.Equal(shape, ApiAssert.PropertyNames(created));
        Assert.Equal("owner@admin.test", created["adminEmail"]!.GetValue<string>());

        var list = (await ApiAssert.OkJsonAsync(await client.GetAsync("/api/v1/admin/workspaces"))).AsArray();
        Assert.Contains(list, w => w!["id"]!.GetValue<Guid>() == created["id"]!.GetValue<Guid>());
        Assert.All(list, w => Assert.Equal(shape, ApiAssert.PropertyNames(w!)));   // counts only: no leads, campaigns or messages
    }

    [Fact]
    [EndpointTest("POST /api/v1/admin/workspaces")]
    public async Task Admin_duplicate_name_is_409_and_bad_input_is_a_400_problem()
    {
        var (_, token) = await api.CreateSuperAdminAsync();
        var client = api.ClientFor(token);
        var name = $"Dup {Guid.NewGuid():N}";
        await ApiAssert.StatusAsync(await client.PostAsJsonAsync("/api/v1/admin/workspaces", new { name, adminEmail = "a@dup.test" }), HttpStatusCode.Created);

        await ApiAssert.MessageErrorAsync(await client.PostAsJsonAsync("/api/v1/admin/workspaces",
            new { name = $" {name.ToUpperInvariant()} ", adminEmail = "b@dup.test" }), HttpStatusCode.Conflict);
        await ApiAssert.ProblemAsync(await client.PostAsJsonAsync("/api/v1/admin/workspaces", new { name = "Valid name", adminEmail = "not-an-email" }),
            HttpStatusCode.BadRequest, "AdminEmail");
        await ApiAssert.ProblemAsync(await client.PostAsJsonAsync("/api/v1/admin/workspaces", new { name = "X", adminEmail = "a@b.test" }),
            HttpStatusCode.BadRequest, "Name");
    }

    [Fact]
    [EndpointTest("GET /api/v1/admin/workspaces")]
    [EndpointTest("POST /api/v1/admin/workspaces")]
    public async Task Admin_routes_are_an_empty_403_for_a_tenant_user_and_401_anonymously()
    {
        var a = await api.NewTenantAsync();
        await ApiAssert.EmptyAsync(await a.Client.GetAsync("/api/v1/admin/workspaces"), HttpStatusCode.Forbidden);
        await ApiAssert.EmptyAsync(await a.Client.PostAsJsonAsync("/api/v1/admin/workspaces", new { name = "Sneaky", adminEmail = "a@b.test" }),
            HttpStatusCode.Forbidden);
        await ApiAssert.EmptyAsync(await Anonymous.GetAsync("/api/v1/admin/workspaces"), HttpStatusCode.Unauthorized);
    }
}
