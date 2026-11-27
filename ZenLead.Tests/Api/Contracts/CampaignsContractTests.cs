using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ZenLead.Application.Abstractions;
using ZenLead.Application.UseCases.Campaigns;
using ZenLead.Domain.Entities;
using ZenLead.Domain.Enums;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;
using ZenLead.Tests.Support.Builders;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>
/// HTTP contract for <c>/api/v1/campaigns</c> (F22 builder, F24 sender and activation preview). The full builder flow is also in
/// CampaignsControllerTests; this file pins shapes, error formats and the rules the spec lists.
/// </summary>
public class CampaignsContractTests(ContractApiFactory api) : IClassFixture<ContractApiFactory>
{
    private const string Url = "/api/v1/campaigns";

    private static object NewCampaign(string name = "Spring outreach", int cap = 30, string start = "09:00", string end = "17:00")
        => new { name, fromName = (string?)null, dailySendCap = cap, windowStart = start, windowEnd = end, sendDays = "Weekdays", timeZoneId = (string?)null };

    private static object NewStep(int delay = 0, string subject = "Hello {{firstName|there}}", string body = "Hi {{firstName|there}}", bool ai = false)
        => new { delayDays = delay, subjectTemplate = subject, bodyTemplate = body, useAiPersonalisation = ai };

    private static async Task<Guid> CreateAsync(Tenant t)
        => (await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync(Url, NewCampaign()), HttpStatusCode.Created))["id"]!.GetValue<Guid>();

    private static async Task<Guid> AddStepAsync(Tenant t, Guid campaignId, object step)
        => (await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync($"{Url}/{campaignId}/steps", step), HttpStatusCode.Created))["id"]!.GetValue<Guid>();

    private async Task<Lead> LeadAsync(Guid workspaceId, Action<Lead>? configure = null)
    {
        var lead = new LeadBuilder(workspaceId).Named("Jane Doe").Build();
        lead.EmailVerificationStatus = EmailVerificationStatus.Verified;
        configure?.Invoke(lead);
        await api.SeedAsync(async db => { db.Leads.Add(lead); await db.SaveChangesAsync(); });
        return lead;
    }

    [Fact]
    [EndpointTest("POST /api/v1/campaigns")]
    [EndpointTest("GET /api/v1/campaigns/{id}")]
    [EndpointTest("GET /api/v1/campaigns")]
    public async Task Create_is_201_with_location_and_the_documented_shapes()
    {
        var t = await api.NewTenantAsync();
        var response = await t.Client.PostAsJsonAsync(Url, NewCampaign());
        var created = await ApiAssert.OkJsonAsync(response, HttpStatusCode.Created);
        var id = created["id"]!.GetValue<Guid>();
        Assert.Equal($"{Url}/{id}", response.Headers.Location?.AbsolutePath);
        Assert.Equal(
            ["activatedAt", "counts", "createdAt", "dailySendCap", "effectiveTimeZone", "fromName", "id", "name", "sendDays", "status",
             "steps", "stepsStarted", "timeZoneId", "windowEnd", "windowStart", "workspaceTimeZone"],
            ApiAssert.PropertyNames(created));
        Assert.Equal("Draft", created["status"]!.GetValue<string>());
        Assert.Equal("Weekdays", created["sendDays"]!.GetValue<string>());   // enums travel as strings
        Assert.Equal(["active", "bounced", "completed", "failed", "replied", "total", "unsubscribed"], ApiAssert.PropertyNames(created["counts"]!));

        await ApiAssert.OkJsonAsync(await t.Client.GetAsync($"{Url}/{id}"));
        var list = (await ApiAssert.OkJsonAsync(await t.Client.GetAsync(Url))).AsArray();
        Assert.Equal(["counts", "createdAt", "id", "name", "sent", "status", "stepCount"], ApiAssert.PropertyNames(Assert.Single(list)!));
    }

    [Fact]
    [EndpointTest("POST /api/v1/campaigns")]
    [EndpointTest("PUT /api/v1/campaigns/{id}")]
    public async Task Create_and_update_validation_are_400_problems_naming_each_field()
    {
        var t = await api.NewTenantAsync();
        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync(Url, NewCampaign(name: "", cap: 0, start: "17:00", end: "09:00")),
            HttpStatusCode.BadRequest, "Name", "DailySendCap", "WindowEnd");

        var id = await CreateAsync(t);
        var updated = await ApiAssert.OkJsonAsync(await t.Client.PutAsJsonAsync($"{Url}/{id}", NewCampaign(name: "Renamed", cap: 50)));
        Assert.Equal("Renamed", updated["name"]!.GetValue<string>());
        Assert.Equal(50, updated["dailySendCap"]!.GetValue<int>());
        await ApiAssert.ProblemAsync(await t.Client.PutAsJsonAsync($"{Url}/{id}", NewCampaign(cap: 501)), HttpStatusCode.BadRequest, "DailySendCap");
    }

    [Fact]
    [EndpointTest("POST /api/v1/campaigns/{id}/steps")]
    [EndpointTest("PUT /api/v1/campaigns/{id}/steps/{stepId}")]
    [EndpointTest("DELETE /api/v1/campaigns/{id}/steps/{stepId}")]
    [EndpointTest("POST /api/v1/campaigns/{id}/steps/reorder")]
    public async Task Steps_crud_and_reorder_on_a_draft()
    {
        var t = await api.NewTenantAsync();
        var id = await CreateAsync(t);
        var s1 = await AddStepAsync(t, id, NewStep());
        var s2 = await AddStepAsync(t, id, NewStep(3, "Following up"));
        var s3 = await AddStepAsync(t, id, NewStep(7, "Last note"));

        var edited = await ApiAssert.OkJsonAsync(await t.Client.PutAsJsonAsync($"{Url}/{id}/steps/{s2}", NewStep(4, "Edited")));
        Assert.Equal(["bodyTemplate", "delayDays", "id", "order", "subjectTemplate", "useAiPersonalisation"], ApiAssert.PropertyNames(edited));
        Assert.Equal(4, edited["delayDays"]!.GetValue<int>());

        var reordered = (await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync($"{Url}/{id}/steps/reorder",
            new { orderedStepIds = new[] { s1, s3, s2 } }))).AsArray();
        Assert.Equal([s1, s3, s2], reordered.Select(s => s!["id"]!.GetValue<Guid>()));
        Assert.Equal([1, 2, 3], reordered.Select(s => s!["order"]!.GetValue<int>()));

        await ApiAssert.EmptyAsync(await t.Client.DeleteAsync($"{Url}/{id}/steps/{s3}"), HttpStatusCode.NoContent);
        await ApiAssert.ProblemAsync(await t.Client.DeleteAsync($"{Url}/{id}/steps/{s3}"), HttpStatusCode.NotFound);

        // reorder must list every step once: a missing id is an Invalid outcome (problem with a detail), a duplicate is a field error
        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync($"{Url}/{id}/steps/reorder", new { orderedStepIds = new[] { s1 } }),
            HttpStatusCode.BadRequest);
        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync($"{Url}/{id}/steps/reorder", new { orderedStepIds = new[] { s1, s1 } }),
            HttpStatusCode.BadRequest, "OrderedStepIds");
        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync($"{Url}/{id}/steps", NewStep(91, "x\ny", "{{nope}}")),
            HttpStatusCode.BadRequest, "DelayDays", "SubjectTemplate", "BodyTemplate");
    }

    [Fact]
    [EndpointTest("PUT /api/v1/campaigns/{id}/steps/{stepId}")]
    [EndpointTest("DELETE /api/v1/campaigns/{id}/steps/{stepId}")]
    [EndpointTest("POST /api/v1/campaigns/{id}/steps/reorder")]
    public async Task Active_campaign_step_text_stays_editable_but_a_sent_step_cannot_be_deleted_or_reordered()
    {
        // F22.4: once leads have been sent step 1, its text can change (future sends) but its position can't
        var t = await api.NewTenantAsync();
        var lead = await LeadAsync(t.WorkspaceId);
        Campaign campaign = null!;
        await api.SeedAsync(async db =>
        {
            campaign = await new CampaignBuilder(t.WorkspaceId).Active(DateTime.UtcNow.AddDays(-1)).WithStep(0).WithStep(3).SaveAsync(db);
            await new EnrollmentBuilder(campaign, lead).DueAt(DateTime.UtcNow.AddDays(2), stepOrder: 2).SaveAsync(db);
        });
        var step1 = campaign.Steps.Single(s => s.Order == 1).Id;
        var step2 = campaign.Steps.Single(s => s.Order == 2).Id;

        await ApiAssert.OkJsonAsync(await t.Client.PutAsJsonAsync($"{Url}/{campaign.Id}/steps/{step1}", NewStep(0, "Better subject")));
        await ApiAssert.MessageErrorAsync(await t.Client.DeleteAsync($"{Url}/{campaign.Id}/steps/{step1}"), HttpStatusCode.Conflict, "step_in_use");
        await ApiAssert.MessageErrorAsync(await t.Client.PostAsJsonAsync($"{Url}/{campaign.Id}/steps/reorder",
            new { orderedStepIds = new[] { step2, step1 } }), HttpStatusCode.Conflict, "step_in_use");
    }

    [Fact]
    [EndpointTest("POST /api/v1/campaigns/{id}/activate")]
    [EndpointTest("POST /api/v1/campaigns/{id}/pause")]
    public async Task Activate_lists_every_problem_in_one_409_then_succeeds_once_fixed_and_pause_works()
    {
        // the spec asked for 400; the API answers 409 activation_blocked with the full problem list (F-07, accepted as the contract)
        var t = await api.NewTenantAsync();
        Campaign campaign = null!;
        await api.SeedAsync(async db =>
            campaign = await new CampaignBuilder(t.WorkspaceId).WithStep(2, subject: "Hi {{shoeSize}}").WithStep(1, body: "Bye {{favouriteColour}}").SaveAsync(db));

        var blocked = await ApiAssert.MessageErrorAsync(await t.Client.PostAsync($"{Url}/{campaign.Id}/activate", null),
            HttpStatusCode.Conflict, "activation_blocked");
        var codes = blocked["problems"]!.AsArray().Select(p => p!["code"]!.GetValue<string>()).ToList();
        Assert.Contains("first_delay", codes);
        Assert.Equal(2, codes.Count(c => c == "bad_token"));   // one per step: every problem, not just the first
        Assert.All(blocked["problems"]!.AsArray(), p => Assert.Equal(["code", "message", "stepOrder"], ApiAssert.PropertyNames(p!)));

        var ready = await CreateAsync(t);
        await AddStepAsync(t, ready, NewStep());
        var active = await ApiAssert.OkJsonAsync(await t.Client.PostAsync($"{Url}/{ready}/activate", null));
        Assert.Equal("Active", active["status"]!.GetValue<string>());
        Assert.NotNull(active["activatedAt"]);

        var paused = await ApiAssert.OkJsonAsync(await t.Client.PostAsync($"{Url}/{ready}/pause", null));
        Assert.Equal("Paused", paused["status"]!.GetValue<string>());
    }

    [Fact]
    [EndpointTest("POST /api/v1/campaigns/{id}/enroll")]
    [EndpointTest("GET /api/v1/campaigns/{id}/enrollments")]
    public async Task Enroll_counts_every_skip_reason_and_dry_run_writes_nothing()
    {
        var t = await api.NewTenantAsync();
        var other = await api.NewTenantAsync();
        var id = await CreateAsync(t);
        await AddStepAsync(t, id, NewStep(body: "About {{company}}"));   // no fallback: leads without a company can't render

        var ok = await LeadAsync(t.WorkspaceId, l => l.Company = new CompanyBuilder(t.WorkspaceId).Named("Acme").Build());
        var unverified = await LeadAsync(t.WorkspaceId, l => { l.Company = new CompanyBuilder(t.WorkspaceId).Named("Beta").Build(); l.EmailVerificationStatus = EmailVerificationStatus.Unverified; });
        var unsubscribed = await LeadAsync(t.WorkspaceId, l => l.Status = LeadStatus.Unsubscribed);
        var invalid = await LeadAsync(t.WorkspaceId, l => l.EmailVerificationStatus = EmailVerificationStatus.Invalid);
        var noCompany = await LeadAsync(t.WorkspaceId);
        var foreign = await LeadAsync(other.WorkspaceId);
        var ids = new[] { ok.Id, unverified.Id, unsubscribed.Id, invalid.Id, noCompany.Id, foreign.Id, Guid.NewGuid() };

        var dry = await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync($"{Url}/{id}/enroll", new { leadIds = ids, dryRun = true }));
        Assert.Equal(
            ["alreadyEnrolled", "enrolled", "notFound", "skippedInvalidEmail", "skippedMissingTokens", "skippedSuppressed", "truncated", "warnRisky", "warnUnverified"],
            ApiAssert.PropertyNames(dry));
        Assert.Empty((await ApiAssert.OkJsonAsync(await t.Client.GetAsync($"{Url}/{id}/enrollments")))["items"]!.AsArray());

        var result = await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync($"{Url}/{id}/enroll", new { leadIds = ids }));
        Assert.Equal(dry.ToJsonString(), result.ToJsonString());   // the dry run predicts exactly
        Assert.Equal(2, result["enrolled"]!.GetValue<int>());
        Assert.Equal(1, result["warnUnverified"]!.GetValue<int>());
        Assert.Equal(1, result["skippedSuppressed"]!.GetValue<int>());
        Assert.Equal(1, result["skippedInvalidEmail"]!.GetValue<int>());
        Assert.Equal(1, result["skippedMissingTokens"]!.GetValue<int>());
        Assert.Equal(2, result["notFound"]!.GetValue<int>());      // another workspace's lead looks exactly like a random id

        var again = await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync($"{Url}/{id}/enroll", new { leadIds = new[] { ok.Id } }));
        Assert.Equal(1, again["alreadyEnrolled"]!.GetValue<int>());

        var page = await ApiAssert.OkJsonAsync(await t.Client.GetAsync($"{Url}/{id}/enrollments?status=Active&page=1&pageSize=1"));
        Assert.Equal(2, page["total"]!.GetValue<int>());
        Assert.Single(page["items"]!.AsArray());
        Assert.Equal(["failureReason", "id", "leadEmail", "leadId", "leadName", "nextSendAt", "nextStepOrder", "status"],
            ApiAssert.PropertyNames(page["items"]![0]!));

        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync($"{Url}/{id}/enroll", new { leadIds = Array.Empty<Guid>() }),
            HttpStatusCode.BadRequest, "LeadIds");
    }

    [Fact]
    [EndpointTest("GET /api/v1/campaigns/{id}/activation-preview")]
    public async Task Activation_preview_estimate_matches_AiPricing()
    {
        var t = await api.NewTenantAsync();
        var a = await LeadAsync(t.WorkspaceId);
        var b = await LeadAsync(t.WorkspaceId);
        Campaign campaign = null!;
        await api.SeedAsync(async db =>
        {
            campaign = await new CampaignBuilder(t.WorkspaceId).WithStep(0, ai: true).WithStep(3).WithStep(4, ai: true).SaveAsync(db);
            await new EnrollmentBuilder(campaign, a).SaveAsync(db);
            await new EnrollmentBuilder(campaign, b).SaveAsync(db);
        });

        var preview = await ApiAssert.OkJsonAsync(await t.Client.GetAsync($"{Url}/{campaign.Id}/activation-preview"));
        Assert.Equal(["aiBudgetRemainingUsd", "aiSteps", "enrolledActive", "estimatedAiCalls", "estimatedAiCostUsd"], ApiAssert.PropertyNames(preview));

        var pricing = api.Services.GetRequiredService<AiPricing>();
        var expected = Math.Round(4 * pricing.EstimateCostUsd(ActivationPreviewUseCase.AssumedPromptTokens, ActivationPreviewUseCase.AssumedCompletionTokens), 4);
        Assert.Equal(2, preview["enrolledActive"]!.GetValue<int>());
        Assert.Equal(2, preview["aiSteps"]!.GetValue<int>());
        Assert.Equal(4, preview["estimatedAiCalls"]!.GetValue<int>());
        Assert.Equal(expected, preview["estimatedAiCostUsd"]!.GetValue<decimal>());
    }

    [Fact]
    [EndpointTest("GET /api/v1/campaigns/sender")]
    public async Task Sender_is_config_only_with_four_fields()
    {
        var t = await api.NewTenantAsync();
        var sender = await ApiAssert.OkJsonAsync(await t.Client.GetAsync($"{Url}/sender"));
        Assert.Equal(["domainVerified", "fromAddress", "fromName", "inboundDomain"], ApiAssert.PropertyNames(sender));
        Assert.Equal("reply.zenlead.test", sender["inboundDomain"]!.GetValue<string>());
    }

    [Fact]
    [EndpointTest("POST /api/v1/campaigns/{id}/preview")]
    public async Task Preview_renders_tokens_and_reports_missing_ones()
    {
        var t = await api.NewTenantAsync();
        var id = await CreateAsync(t);
        var step = await AddStepAsync(t, id, NewStep(subject: "Hello {{firstName|there}}", body: "About {{company}}"));
        var lead = await LeadAsync(t.WorkspaceId);

        var preview = await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync($"{Url}/{id}/preview", new { leadId = lead.Id, stepId = step }));
        Assert.Equal(["body", "missingTokens", "subject"], ApiAssert.PropertyNames(preview));
        Assert.Equal("Hello Jane", preview["subject"]!.GetValue<string>());
        Assert.Equal(["company"], preview["missingTokens"]!.AsArray().Select(x => x!.GetValue<string>()));
    }

    [Fact]
    [EndpointTest("GET /api/v1/campaigns/{id}")]
    [EndpointTest("PUT /api/v1/campaigns/{id}")]
    [EndpointTest("POST /api/v1/campaigns/{id}/steps")]
    [EndpointTest("PUT /api/v1/campaigns/{id}/steps/{stepId}")]
    [EndpointTest("DELETE /api/v1/campaigns/{id}/steps/{stepId}")]
    [EndpointTest("POST /api/v1/campaigns/{id}/steps/reorder")]
    [EndpointTest("POST /api/v1/campaigns/{id}/enroll")]
    [EndpointTest("GET /api/v1/campaigns/{id}/enrollments")]
    [EndpointTest("POST /api/v1/campaigns/{id}/activate")]
    [EndpointTest("POST /api/v1/campaigns/{id}/pause")]
    [EndpointTest("GET /api/v1/campaigns/{id}/activation-preview")]
    [EndpointTest("POST /api/v1/campaigns/{id}/preview")]
    public async Task Workspace_B_gets_a_404_problem_on_every_route_of_workspace_As_campaign()
    {
        var a = await api.NewTenantAsync();
        var b = await api.NewTenantAsync();
        var id = await CreateAsync(a);
        var step = await AddStepAsync(a, id, NewStep());
        var lead = await LeadAsync(a.WorkspaceId);

        var calls = new (string Name, Func<Task<HttpResponseMessage>> Send)[]
        {
            ("get", () => b.Client.GetAsync($"{Url}/{id}")),
            ("put", () => b.Client.PutAsJsonAsync($"{Url}/{id}", NewCampaign())),
            ("add step", () => b.Client.PostAsJsonAsync($"{Url}/{id}/steps", NewStep())),
            ("edit step", () => b.Client.PutAsJsonAsync($"{Url}/{id}/steps/{step}", NewStep())),
            ("delete step", () => b.Client.DeleteAsync($"{Url}/{id}/steps/{step}")),
            ("reorder", () => b.Client.PostAsJsonAsync($"{Url}/{id}/steps/reorder", new { orderedStepIds = new[] { step } })),
            ("enroll", () => b.Client.PostAsJsonAsync($"{Url}/{id}/enroll", new { leadIds = new[] { lead.Id } })),
            ("enrollments", () => b.Client.GetAsync($"{Url}/{id}/enrollments")),
            ("activate", () => b.Client.PostAsync($"{Url}/{id}/activate", null)),
            ("pause", () => b.Client.PostAsync($"{Url}/{id}/pause", null)),
            ("activation-preview", () => b.Client.GetAsync($"{Url}/{id}/activation-preview")),
            ("preview", () => b.Client.PostAsJsonAsync($"{Url}/{id}/preview", new { leadId = lead.Id, stepId = step }))
        };
        foreach (var (_, send) in calls) await ApiAssert.ProblemAsync(await send(), HttpStatusCode.NotFound);

        Assert.Empty((await ApiAssert.OkJsonAsync(await b.Client.GetAsync(Url))).AsArray());
        var mine = await ApiAssert.OkJsonAsync(await a.Client.GetAsync($"{Url}/{id}"));
        Assert.Equal("Draft", mine["status"]!.GetValue<string>());
        Assert.Single(mine["steps"]!.AsArray());
    }
}
