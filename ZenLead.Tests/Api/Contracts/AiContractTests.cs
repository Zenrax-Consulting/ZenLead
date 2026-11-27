using System.Net;
using System.Net.Http.Json;
using ZenLead.Domain.Entities;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;
using ZenLead.Tests.Support.Builders;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>HTTP contract for <c>/api/v1/ai</c> (P1 compose, F23.3 budget) with the deterministic fake composer (<c>Ai:Provider=Fake</c>).</summary>
public class AiContractTests(ContractApiFactory api) : IClassFixture<ContractApiFactory>
{
    private async Task<Lead> LeadAsync(Guid workspaceId)
    {
        var lead = new LeadBuilder(workspaceId).Named("Jane Doe").WithTitle("CTO").Build();
        await api.SeedAsync(async db => { db.Leads.Add(lead); await db.SaveChangesAsync(); });
        return lead;
    }

    [Fact]
    [EndpointTest("POST /api/v1/ai/compose-email")]
    [EndpointTest("GET /api/v1/ai/token-usage")]
    public async Task Compose_returns_subject_body_and_tokens_and_usage_reflects_the_call()
    {
        var t = await api.NewTenantAsync();
        var lead = await LeadAsync(t.WorkspaceId);

        var draft = await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync("/api/v1/ai/compose-email", new { leadId = lead.Id, context = "Met at a conference" }));
        Assert.Equal(["body", "subject", "tokensUsed"], ApiAssert.PropertyNames(draft));
        Assert.Contains("Jane", draft["body"]!.GetValue<string>() + draft["subject"]!.GetValue<string>());

        var usage = await ApiAssert.OkJsonAsync(await t.Client.GetAsync("/api/v1/ai/token-usage"));
        Assert.Equal(["budget", "calls", "estimatedCostUsd", "totalTokens"], ApiAssert.PropertyNames(usage));
        Assert.Equal(["capUsd", "resetsOn", "spentUsd", "state"], ApiAssert.PropertyNames(usage["budget"]!));
        Assert.Equal(1, usage["calls"]!.GetValue<int>());
        Assert.Equal(draft["tokensUsed"]!.GetValue<int>(), usage["totalTokens"]!.GetValue<long>());
    }

    [Fact]
    [EndpointTest("POST /api/v1/ai/compose-email")]
    public async Task Compose_validation_is_a_400_problem()
    {
        var t = await api.NewTenantAsync();
        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync("/api/v1/ai/compose-email", new { leadId = Guid.Empty, context = new string('x', 2001) }),
            HttpStatusCode.BadRequest, "LeadId", "Context");
    }

    [Fact]
    [EndpointTest("POST /api/v1/ai/compose-email")]
    public async Task Budget_exceeded_is_429_with_the_code_the_banner_reads()
    {
        var t = await api.NewTenantAsync();
        var lead = await LeadAsync(t.WorkspaceId);
        await api.SeedAsync(async db =>
        {
            db.AiUsageLogs.Add(new AiUsageLog
            {
                Id = Guid.NewGuid(), WorkspaceId = t.WorkspaceId, Model = "gpt-4o", PromptTokens = 1, CompletionTokens = 1,
                EstimatedCostUsd = 1_000m, CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        });

        await ApiAssert.MessageErrorAsync(await t.Client.PostAsJsonAsync("/api/v1/ai/compose-email", new { leadId = lead.Id }),
            HttpStatusCode.TooManyRequests, "ai_budget_exceeded");
        var usage = await ApiAssert.OkJsonAsync(await t.Client.GetAsync("/api/v1/ai/token-usage"));
        Assert.Equal("Exceeded", usage["budget"]!["state"]!.GetValue<string>());
    }

    [Fact]
    [EndpointTest("POST /api/v1/ai/compose-email")]
    [EndpointTest("GET /api/v1/ai/token-usage")]
    public async Task Workspace_B_gets_404_composing_for_workspace_As_lead_and_never_sees_As_usage()
    {
        var a = await api.NewTenantAsync();
        var b = await api.NewTenantAsync();
        var lead = await LeadAsync(a.WorkspaceId);
        await ApiAssert.OkJsonAsync(await a.Client.PostAsJsonAsync("/api/v1/ai/compose-email", new { leadId = lead.Id }));

        await ApiAssert.ProblemAsync(await b.Client.PostAsJsonAsync("/api/v1/ai/compose-email", new { leadId = lead.Id }), HttpStatusCode.NotFound);
        var usage = await ApiAssert.OkJsonAsync(await b.Client.GetAsync("/api/v1/ai/token-usage"));
        Assert.Equal(0, usage["calls"]!.GetValue<int>());
    }
}
