using System.Net;
using System.Net.Http.Json;
using ZenLead.Domain.Entities;
using ZenLead.Domain.Enums;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;
using ZenLead.Tests.Support.Builders;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>HTTP contract for <c>/api/v1/inbox</c> (F27): list/detail shapes, read state, reply, reclassify, unread count, tenancy.</summary>
public class InboxContractTests(ContractApiFactory api) : IClassFixture<ContractApiFactory>
{
    private async Task<(Lead Lead, InboxThread Thread)> ThreadAsync(Guid workspaceId, string reply = "Sounds interesting, tell me more.")
    {
        var lead = new LeadBuilder(workspaceId).Named("Jane Doe").WithStatus(LeadStatus.Replied).Build();
        InboxThread thread = null!;
        await api.SeedAsync(async db =>
        {
            db.Leads.Add(lead);
            thread = await new InboxThreadBuilder(lead).WithReply(reply, label: ReplyClassification.Interested, confidence: 0.95m).SaveAsync(db);
        });
        return (lead, thread);
    }

    [Fact]
    [EndpointTest("GET /api/v1/inbox/threads")]
    public async Task List_is_a_page_of_threads_and_validates_its_query()
    {
        var t = await api.NewTenantAsync();
        await ThreadAsync(t.WorkspaceId);

        var page = await ApiAssert.OkJsonAsync(await t.Client.GetAsync("/api/v1/inbox/threads?unread=true&classification=Interested"));
        Assert.Equal(["items", "page", "pageSize", "total"], ApiAssert.PropertyNames(page));
        var item = Assert.Single(page["items"]!.AsArray())!;
        Assert.Equal(
            ["campaignId", "campaignName", "classification", "companyName", "id", "isRead", "lastMessageAt", "leadEmail", "leadId", "leadName",
             "messageCount", "needsReview", "snippet", "subject"],
            ApiAssert.PropertyNames(item));
        Assert.Equal("Interested", item["classification"]!.GetValue<string>());

        await ApiAssert.ProblemAsync(await t.Client.GetAsync("/api/v1/inbox/threads?pageSize=101"), HttpStatusCode.BadRequest, "PageSize");
        await ApiAssert.ProblemAsync(await t.Client.GetAsync("/api/v1/inbox/threads?page=0"), HttpStatusCode.BadRequest, "Page");
        await ApiAssert.ProblemAsync(await t.Client.GetAsync("/api/v1/inbox/threads?classification=Nope"), HttpStatusCode.BadRequest);
    }

    [Fact]
    [EndpointTest("GET /api/v1/inbox/threads/{id}")]
    [EndpointTest("GET /api/v1/inbox/unread-count")]
    [EndpointTest("POST /api/v1/inbox/threads/{id}/read")]
    public async Task Get_returns_the_conversation_and_marks_it_read_and_read_state_can_be_set_back()
    {
        var t = await api.NewTenantAsync();
        var (_, thread) = await ThreadAsync(t.WorkspaceId);

        var count = await ApiAssert.OkJsonAsync(await t.Client.GetAsync("/api/v1/inbox/unread-count"));
        Assert.Equal(["count"], ApiAssert.PropertyNames(count));
        Assert.Equal(1, count["count"]!.GetValue<int>());

        var detail = await ApiAssert.OkJsonAsync(await t.Client.GetAsync($"/api/v1/inbox/threads/{thread.Id}"));
        Assert.Equal(
            ["campaignId", "campaignName", "cannotReplyReason", "canReply", "classification", "companyName", "id", "leadEmail", "leadId", "leadName",
             "leadStatus", "leadTitle", "messages", "subject"],
            ApiAssert.PropertyNames(detail));
        Assert.Equal(2, detail["messages"]!.AsArray().Count);
        Assert.Equal(
            ["classification", "classificationConfidence", "classifiedBy", "deliveryError", "deliveryStatus", "direction", "fromAddress", "fromName",
             "fullTextBody", "id", "isAutoReply", "needsReview", "occurredAt", "senderMismatch", "subject", "textBody"],
            ApiAssert.PropertyNames(detail["messages"]![0]!));
        Assert.Equal(0, (await ApiAssert.OkJsonAsync(await t.Client.GetAsync("/api/v1/inbox/unread-count")))["count"]!.GetValue<int>());

        await ApiAssert.EmptyAsync(await t.Client.PostAsJsonAsync($"/api/v1/inbox/threads/{thread.Id}/read", new { isRead = false }), HttpStatusCode.NoContent);
        Assert.Equal(1, (await ApiAssert.OkJsonAsync(await t.Client.GetAsync("/api/v1/inbox/unread-count")))["count"]!.GetValue<int>());
    }

    [Fact]
    [EndpointTest("POST /api/v1/inbox/threads/{id}/reply")]
    public async Task Reply_is_201_with_the_message_then_200_for_the_same_request_id_and_validates_the_body()
    {
        var t = await api.NewTenantAsync();
        var (_, thread) = await ThreadAsync(t.WorkspaceId);
        var requestId = Guid.NewGuid();

        var sent = await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync($"/api/v1/inbox/threads/{thread.Id}/reply",
            new { clientRequestId = requestId, body = "Happy to. Does Tuesday work?" }), HttpStatusCode.Created);
        Assert.Equal("Outbound", sent["direction"]!.GetValue<string>());
        var again = await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync($"/api/v1/inbox/threads/{thread.Id}/reply",
            new { clientRequestId = requestId, body = "Happy to. Does Tuesday work?" }));
        Assert.Equal(sent["id"]!.GetValue<Guid>(), again["id"]!.GetValue<Guid>());

        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync($"/api/v1/inbox/threads/{thread.Id}/reply",
            new { clientRequestId = Guid.Empty, body = " " }), HttpStatusCode.BadRequest, "ClientRequestId", "Body");
    }

    [Fact]
    [EndpointTest("POST /api/v1/inbox/threads/{id}/classification")]
    public async Task Reclassify_returns_the_list_item_and_only_accepts_the_four_human_labels()
    {
        var t = await api.NewTenantAsync();
        var (_, thread) = await ThreadAsync(t.WorkspaceId);

        var item = await ApiAssert.OkJsonAsync(await t.Client.PostAsJsonAsync($"/api/v1/inbox/threads/{thread.Id}/classification",
            new { classification = "NotInterested" }));
        Assert.Equal("NotInterested", item["classification"]!.GetValue<string>());
        Assert.False(item["needsReview"]!.GetValue<bool>());

        foreach (var label in new[] { "Unclassified", "Bounce" })
            await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync($"/api/v1/inbox/threads/{thread.Id}/classification", new { classification = label }),
                HttpStatusCode.BadRequest, "Classification");
        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync($"/api/v1/inbox/threads/{thread.Id}/classification", new { classification = "Spam" }),
            HttpStatusCode.BadRequest);   // not an enum member: rejected by model binding
    }

    [Fact]
    [EndpointTest("GET /api/v1/inbox/threads/{id}")]
    [EndpointTest("POST /api/v1/inbox/threads/{id}/read")]
    [EndpointTest("POST /api/v1/inbox/threads/{id}/reply")]
    [EndpointTest("POST /api/v1/inbox/threads/{id}/classification")]
    [EndpointTest("GET /api/v1/inbox/threads")]
    [EndpointTest("GET /api/v1/inbox/unread-count")]
    public async Task Workspace_B_gets_404_on_workspace_As_thread_sends_nothing_and_never_counts_it()
    {
        var a = await api.NewTenantAsync();
        var b = await api.NewTenantAsync();
        var (_, thread) = await ThreadAsync(a.WorkspaceId);
        var sentBefore = api.Email.Sent.Count;

        await ApiAssert.ProblemAsync(await b.Client.GetAsync($"/api/v1/inbox/threads/{thread.Id}"), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await b.Client.PostAsJsonAsync($"/api/v1/inbox/threads/{thread.Id}/read", new { isRead = true }), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await b.Client.PostAsJsonAsync($"/api/v1/inbox/threads/{thread.Id}/reply",
            new { clientRequestId = Guid.NewGuid(), body = "Not my thread" }), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await b.Client.PostAsJsonAsync($"/api/v1/inbox/threads/{thread.Id}/classification",
            new { classification = "Unsubscribe" }), HttpStatusCode.NotFound);

        Assert.Equal(sentBefore, api.Email.Sent.Count);
        Assert.Empty((await ApiAssert.OkJsonAsync(await b.Client.GetAsync("/api/v1/inbox/threads")))["items"]!.AsArray());
        Assert.Equal(0, (await ApiAssert.OkJsonAsync(await b.Client.GetAsync("/api/v1/inbox/unread-count")))["count"]!.GetValue<int>());

        // still unread and Interested for its owner
        var mine = Assert.Single((await ApiAssert.OkJsonAsync(await a.Client.GetAsync("/api/v1/inbox/threads")))["items"]!.AsArray())!;
        Assert.False(mine["isRead"]!.GetValue<bool>());
        Assert.Equal("Interested", mine["classification"]!.GetValue<string>());
    }
}
