using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using ZenLead.Application.Abstractions;
using ZenLead.Domain.Entities;
using ZenLead.Domain.Enums;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;
using ZenLead.Tests.Support.Builders;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>
/// HTTP contract for <c>/api/v1/ops</c> (AnyUser: not tenant data, so there is no cross-workspace case) and the public unsubscribe
/// routes (the signed token is the credential; T04 owns token tampering).
/// </summary>
public class OpsAndPublicContractTests(ContractApiFactory api) : IClassFixture<ContractApiFactory>
{
    [Fact]
    [EndpointTest("GET /api/v1/ops/status")]
    [EndpointTest("POST /api/v1/ops/hangfire-session")]
    [EndpointTest("POST /api/v1/ops/test-email")]
    public async Task Ops_user_gets_status_true_a_strict_dashboard_cookie_and_a_test_email_to_their_own_address()
    {
        var ops = await api.NewTenantAsync(ContractApiFactory.OpsEmail);

        var status = await ApiAssert.OkJsonAsync(await ops.Client.GetAsync("/api/v1/ops/status"));
        Assert.Equal(["canOpenDashboard"], ApiAssert.PropertyNames(status));
        Assert.True(status["canOpenDashboard"]!.GetValue<bool>());

        var session = await ops.Client.PostAsync("/api/v1/ops/hangfire-session", null);
        await ApiAssert.EmptyAsync(session, HttpStatusCode.NoContent);
        var cookie = Assert.Single(session.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("zl_ops=", cookie);
        var attributes = cookie.Split(';', StringSplitOptions.TrimEntries).Skip(1).Select(a => a.ToLowerInvariant()).ToList();
        Assert.Contains("httponly", attributes);
        Assert.Contains("secure", attributes);
        Assert.Contains("samesite=strict", attributes);
        Assert.Contains("path=/hangfire", attributes);
        Assert.Contains(attributes, a => a.StartsWith("expires="));

        var sentBefore = api.Email.Sent.Count;
        var mail = await ApiAssert.OkJsonAsync(await ops.Client.PostAsync("/api/v1/ops/test-email", null));
        Assert.Equal(["providerMessageId", "sent"], ApiAssert.PropertyNames(mail));
        Assert.True(mail["sent"]!.GetValue<bool>());
        Assert.Equal(ContractApiFactory.OpsEmail, api.Email.Sent.Skip(sentBefore).Single().To.Address);
    }

    [Fact]
    [EndpointTest("GET /api/v1/ops/status")]
    [EndpointTest("POST /api/v1/ops/hangfire-session")]
    [EndpointTest("POST /api/v1/ops/test-email")]
    public async Task Non_ops_user_and_super_admin_get_status_false_and_an_empty_403_with_no_cookie_or_mail()
    {
        var user = await api.NewTenantAsync();
        var (_, superToken) = await api.CreateSuperAdminAsync();

        foreach (var client in new[] { user.Client, api.ClientFor(superToken) })   // AnyUser: the super admin is let in, then not ops
        {
            Assert.False((await ApiAssert.OkJsonAsync(await client.GetAsync("/api/v1/ops/status")))["canOpenDashboard"]!.GetValue<bool>());
            var session = await client.PostAsync("/api/v1/ops/hangfire-session", null);
            await ApiAssert.EmptyAsync(session, HttpStatusCode.Forbidden);
            Assert.False(session.Headers.Contains("Set-Cookie"));
            var sentBefore = api.Email.Sent.Count;
            await ApiAssert.EmptyAsync(await client.PostAsync("/api/v1/ops/test-email", null), HttpStatusCode.Forbidden);
            Assert.Equal(sentBefore, api.Email.Sent.Count);
        }
        await ApiAssert.EmptyAsync(await api.ClientFor(null).GetAsync("/api/v1/ops/status"), HttpStatusCode.Unauthorized);
    }

    private async Task<(Lead Lead, string Token)> UnsubscribableLeadAsync()
    {
        var t = await api.NewTenantAsync();
        var lead = new LeadBuilder(t.WorkspaceId).WithEmail($"jane.{Guid.NewGuid():N}@acme.test").WithStatus(LeadStatus.Contacted).Build();
        await api.SeedAsync(async db => { db.Leads.Add(lead); await db.SaveChangesAsync(); });
        return (lead, api.Services.GetRequiredService<IUnsubscribeTokens>().Create(t.WorkspaceId, lead.Id));
    }

    [Fact]
    [EndpointTest("GET /api/v1/unsubscribe/{token}")]
    [EndpointTest("POST /api/v1/unsubscribe/{token}")]
    public async Task Unsubscribe_get_shows_a_masked_address_post_is_204_and_repeating_it_is_idempotent()
    {
        var (lead, token) = await UnsubscribableLeadAsync();
        var anonymous = api.ClientFor(null);

        var info = await ApiAssert.OkJsonAsync(await anonymous.GetAsync($"/api/v1/unsubscribe/{token}"));
        Assert.Equal(["alreadyUnsubscribed", "email"], ApiAssert.PropertyNames(info));
        Assert.DoesNotContain(lead.Email.Split('@')[0], info["email"]!.GetValue<string>());
        Assert.False(info["alreadyUnsubscribed"]!.GetValue<bool>());

        await ApiAssert.EmptyAsync(await anonymous.PostAsync($"/api/v1/unsubscribe/{token}", null), HttpStatusCode.NoContent);
        await ApiAssert.EmptyAsync(await anonymous.PostAsync($"/api/v1/unsubscribe/{token}", null), HttpStatusCode.NoContent);
        Assert.True((await ApiAssert.OkJsonAsync(await anonymous.GetAsync($"/api/v1/unsubscribe/{token}")))["alreadyUnsubscribed"]!.GetValue<bool>());
    }

    [Fact]
    [EndpointTest("POST /api/v1/unsubscribe/{token}")]
    public async Task Unsubscribe_accepts_the_rfc_8058_one_click_form_post()
    {
        var (_, token) = await UnsubscribableLeadAsync();
        var form = new StringContent("List-Unsubscribe=One-Click", Encoding.ASCII);
        form.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");
        await ApiAssert.EmptyAsync(await api.ClientFor(null).PostAsync($"/api/v1/unsubscribe/{token}", form), HttpStatusCode.NoContent);
    }

    [Fact]
    [EndpointTest("GET /api/v1/unsubscribe/{token}")]
    [EndpointTest("POST /api/v1/unsubscribe/{token}")]
    public async Task Invalid_unsubscribe_token_is_one_generic_404_message_on_both_verbs()
    {
        // the spec suggested 400; the API answers 404 with one fixed body for every failure (F-08, accepted)
        var anonymous = api.ClientFor(null);
        var get = await ApiAssert.MessageErrorAsync(await anonymous.GetAsync("/api/v1/unsubscribe/not-a-token"), HttpStatusCode.NotFound);
        var post = await ApiAssert.MessageErrorAsync(await anonymous.PostAsync("/api/v1/unsubscribe/not-a-token", null), HttpStatusCode.NotFound);
        Assert.Equal(["message"], ApiAssert.PropertyNames(get));
        Assert.Equal(get.ToJsonString(), post.ToJsonString());
    }
}
