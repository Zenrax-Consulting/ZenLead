using System.Globalization;
using System.Net;
using ZenLead.Domain.Entities;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;
using ZenLead.Tests.Support.Builders;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>HTTP contract for <c>/api/v1/analytics</c> (F28): date-range rules, the summary shapes, null rates, tenancy.</summary>
public class AnalyticsContractTests(ContractApiFactory api) : IClassFixture<ContractApiFactory>
{
    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    [EndpointTest("GET /api/v1/analytics/workspace/summary")]
    public async Task Workspace_summary_defaults_to_the_last_30_days_and_has_null_rates_with_nothing_sent()
    {
        var t = await api.NewTenantAsync();
        var body = await ApiAssert.OkJsonAsync(await t.Client.GetAsync("/api/v1/analytics/workspace/summary"));
        Assert.Equal(["campaigns", "from", "timeZone", "to", "totals", "trend"], ApiAssert.PropertyNames(body));

        var from = DateOnly.Parse(body["from"]!.GetValue<string>(), CultureInfo.InvariantCulture);
        var to = DateOnly.Parse(body["to"]!.GetValue<string>(), CultureInfo.InvariantCulture);
        Assert.Equal(29, to.DayNumber - from.DayNumber);           // 30 local days, both ends inclusive
        Assert.Equal(30, body["trend"]!.AsArray().Count);          // zero-filled, one point per day
        Assert.Equal("UTC", body["timeZone"]!.GetValue<string>());

        var totals = body["totals"]!;
        Assert.Equal(
            ["bounced", "bounceRate", "contactedLeads", "delivered", "deliveredRate", "opened", "openRate", "opensApproximate", "repliedLeads",
             "replyRate", "sent"],
            ApiAssert.PropertyNames(totals));
        // zero denominators: the rate is serialised as JSON null, never 0 or NaN
        foreach (var rate in new[] { "deliveredRate", "openRate", "replyRate", "bounceRate" })
        {
            Assert.True(totals.AsObject().ContainsKey(rate));
            Assert.Null(totals[rate]);
        }
        Assert.True(totals["opensApproximate"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("from=2026-01-10&to=2026-01-09")]              // from after to
    [InlineData("from=2025-01-01&to=2026-01-02")]              // 367 days
    [InlineData("from=yesterday")]                             // not yyyy-MM-dd
    [EndpointTest("GET /api/v1/analytics/workspace/summary")]
    [EndpointTest("GET /api/v1/analytics/campaigns/{id}/summary")]
    public async Task Invalid_ranges_are_400_problems_on_both_summaries(string query)
    {
        var t = await api.NewTenantAsync();
        Campaign campaign = null!;
        await api.SeedAsync(async db => campaign = await new CampaignBuilder(t.WorkspaceId).SaveAsync(db));

        var workspace = await ApiAssert.ProblemAsync(await t.Client.GetAsync($"/api/v1/analytics/workspace/summary?{query}"), HttpStatusCode.BadRequest);
        // a malformed date never reaches the action: [ApiController] model validation answers with the generic validation problem
        // naming the field, so the controller's own "must be yyyy-MM-dd" branch is unreachable (F-09)
        if (query.Contains("yesterday")) Assert.NotNull(workspace["errors"]!["from"]);
        else Assert.Equal("Invalid date range", workspace["title"]!.GetValue<string>());
        await ApiAssert.ProblemAsync(await t.Client.GetAsync($"/api/v1/analytics/campaigns/{campaign.Id}/summary?{query}"), HttpStatusCode.BadRequest);
    }

    [Fact]
    [EndpointTest("GET /api/v1/analytics/workspace/summary")]
    public async Task Exactly_366_days_is_allowed()
    {
        var t = await api.NewTenantAsync();
        var to = new DateOnly(2026, 6, 30);
        var body = await ApiAssert.OkJsonAsync(await t.Client.GetAsync($"/api/v1/analytics/workspace/summary?from={Day(to.AddDays(-365))}&to={Day(to)}"));
        Assert.Equal(366, body["trend"]!.AsArray().Count);
    }

    [Fact]
    [EndpointTest("GET /api/v1/analytics/campaigns/{id}/summary")]
    public async Task Campaign_summary_shape_and_workspace_B_gets_404_for_workspace_As_campaign()
    {
        var a = await api.NewTenantAsync();
        var b = await api.NewTenantAsync();
        Campaign campaign = null!;
        await api.SeedAsync(async db => campaign = await new CampaignBuilder(a.WorkspaceId).Named("Q1").WithStep(0).WithStep(3).SaveAsync(db));

        var body = await ApiAssert.OkJsonAsync(await a.Client.GetAsync($"/api/v1/analytics/campaigns/{campaign.Id}/summary"));
        Assert.Equal(["campaignId", "from", "name", "status", "steps", "timeZone", "to", "totals", "trend"], ApiAssert.PropertyNames(body));
        Assert.Equal(2, body["steps"]!.AsArray().Count);
        Assert.Equal(["bounced", "delivered", "opened", "order", "replies", "sent", "stepId", "subjectTemplate"],
            ApiAssert.PropertyNames(body["steps"]![0]!));

        await ApiAssert.ProblemAsync(await b.Client.GetAsync($"/api/v1/analytics/campaigns/{campaign.Id}/summary"), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await b.Client.GetAsync($"/api/v1/analytics/campaigns/{Guid.NewGuid()}/summary"), HttpStatusCode.NotFound);
        Assert.Empty((await ApiAssert.OkJsonAsync(await b.Client.GetAsync("/api/v1/analytics/workspace/summary")))["campaigns"]!.AsArray());
    }
}
