using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using ZenLead.Application.Abstractions;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>
/// HTTP contract for <c>/api/v1/auth/*</c> (P1, F20, F21): body shapes, error formats and the no-enumeration rules. The token-security
/// flows (single use, replay, timing) are T04's; the full approve/reset journeys are in MembershipEndpointTests and PasswordResetEndpointTests.
/// </summary>
public class AuthContractTests(ContractApiFactory api) : IClassFixture<ContractApiFactory>
{
    private HttpClient Anonymous => api.ClientFor(null);
    private static string NewEmail(string prefix = "user") => $"{prefix}-{Guid.NewGuid():N}@contract.test";

    private async Task<(Guid WorkspaceId, string Email, string Password)> ActiveUserAsync()
    {
        var email = NewEmail();
        var password = ApiFactory.NewPassword();
        var (workspaceId, _, _) = await api.CreateWorkspaceAndUserAsync($"Auth {Guid.NewGuid():N}", email, password);
        return (workspaceId, email, password);
    }

    private OutboundEmail LastMailTo(string address) => api.Email.Sent.Last(m => m.To.Address == address);
    private static string TokenIn(OutboundEmail mail) => mail.TextBody.Split("token=")[1].Trim();

    [Fact]
    [EndpointTest("POST /api/v1/auth/login")]
    public async Task Login_returns_exactly_an_access_and_a_refresh_token()
    {
        var user = await ActiveUserAsync();
        var body = await ApiAssert.OkJsonAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/login", new { user.Email, user.Password }));

        // verified shape: the refresh token travels in the body (the SPA keeps it in localStorage); there is no expiresIn (F-05),
        // the client reads "exp" from the JWT
        Assert.Equal(["accessToken", "refreshToken"], ApiAssert.PropertyNames(body));
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(body["accessToken"]!.GetValue<string>());
        Assert.True(jwt.ValidTo > DateTime.UtcNow);
        Assert.Contains(jwt.Claims, c => c.Type == "workspace_id" && c.Value == user.WorkspaceId.ToString());
        Assert.False(string.IsNullOrWhiteSpace(body["refreshToken"]!.GetValue<string>()));
    }

    [Fact]
    [EndpointTest("POST /api/v1/auth/login")]
    public async Task Login_errors_malformed_is_400_problem_and_wrong_or_unknown_credentials_are_the_same_401()
    {
        var user = await ActiveUserAsync();
        await ApiAssert.ProblemAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/login", new { email = "nope", password = "" }),
            HttpStatusCode.BadRequest, "Email", "Password");

        var wrong = await Anonymous.PostAsJsonAsync("/api/v1/auth/login", new { user.Email, password = "Wrong-password-1!" });
        var unknown = await Anonymous.PostAsJsonAsync("/api/v1/auth/login", new { email = NewEmail("ghost"), password = "Wrong-password-1!" });
        var wrongBody = await ApiAssert.ProblemAsync(wrong, HttpStatusCode.Unauthorized);
        var unknownBody = await ApiAssert.ProblemAsync(unknown, HttpStatusCode.Unauthorized);
        wrongBody.AsObject().Remove("traceId");
        unknownBody.AsObject().Remove("traceId");
        Assert.Equal(wrongBody.ToJsonString(), unknownBody.ToJsonString());
    }

    [Fact]
    [EndpointTest("POST /api/v1/auth/register")]
    public async Task Register_is_the_same_202_and_body_for_a_new_and_an_existing_address()
    {
        var user = await ActiveUserAsync();
        var existing = await Anonymous.PostAsJsonAsync("/api/v1/auth/register",
            new { email = user.Email, password = ApiFactory.NewPassword(), displayName = "Again", user.WorkspaceId });
        var fresh = await Anonymous.PostAsJsonAsync("/api/v1/auth/register",
            new { email = NewEmail("new"), password = ApiFactory.NewPassword(), displayName = "New", user.WorkspaceId });

        var a = await ApiAssert.OkJsonAsync(existing, HttpStatusCode.Accepted);
        var b = await ApiAssert.OkJsonAsync(fresh, HttpStatusCode.Accepted);
        Assert.Equal(["message"], ApiAssert.PropertyNames(a));
        Assert.Equal(a.ToJsonString(), b.ToJsonString());
    }

    [Fact]
    [EndpointTest("POST /api/v1/auth/register")]
    public async Task Register_validation_and_unknown_workspace_are_400_problems_with_field_errors()
    {
        await ApiAssert.ProblemAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/register",
            new { email = "bad", password = "", displayName = "", workspaceId = Guid.Empty }), HttpStatusCode.BadRequest, "Email", "Password");

        await ApiAssert.ProblemAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/register",
            new { email = NewEmail(), password = ApiFactory.NewPassword(), displayName = "Colin", workspaceId = Guid.NewGuid() }),
            HttpStatusCode.BadRequest, "WorkspaceId");
    }

    [Fact]
    [EndpointTest("POST /api/v1/auth/refresh")]
    public async Task Refresh_rotates_the_pair_and_the_used_token_is_then_401()
    {
        var user = await ActiveUserAsync();
        var login = await ApiAssert.OkJsonAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/login", new { user.Email, user.Password }));
        var first = login["refreshToken"]!.GetValue<string>();

        var rotated = await ApiAssert.OkJsonAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = first }));
        Assert.Equal(["accessToken", "refreshToken"], ApiAssert.PropertyNames(rotated));
        Assert.NotEqual(first, rotated["refreshToken"]!.GetValue<string>());

        await ApiAssert.ProblemAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = first }), HttpStatusCode.Unauthorized);
        await ApiAssert.ProblemAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = "" }), HttpStatusCode.Unauthorized);
        await ApiAssert.ProblemAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = "garbage" }), HttpStatusCode.Unauthorized);
    }

    [Fact]
    [EndpointTest("GET /api/v1/auth/approvals/{token}")]
    [EndpointTest("POST /api/v1/auth/approvals/{token}/approve")]
    public async Task Approval_info_shape_then_approve_204_then_used_and_409()
    {
        var owner = await ActiveUserAsync();
        var requester = NewEmail("colleague");
        await ApiAssert.StatusAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/register",
            new { email = requester, password = ApiFactory.NewPassword(), displayName = "Colin", owner.WorkspaceId }), HttpStatusCode.Accepted);
        var token = TokenIn(LastMailTo(owner.Email));

        var info = await ApiAssert.OkJsonAsync(await Anonymous.GetAsync($"/api/v1/auth/approvals/{token}"));
        Assert.Equal(["requesterEmail", "requesterName", "status", "workspaceName"], ApiAssert.PropertyNames(info));
        Assert.Equal("pending", info["status"]!.GetValue<string>());
        Assert.Equal(requester, info["requesterEmail"]!.GetValue<string>());

        await ApiAssert.EmptyAsync(await Anonymous.PostAsync($"/api/v1/auth/approvals/{token}/approve", null), HttpStatusCode.NoContent);

        var used = await ApiAssert.OkJsonAsync(await Anonymous.GetAsync($"/api/v1/auth/approvals/{token}"));
        Assert.Equal("used", used["status"]!.GetValue<string>());
        Assert.Null(used["requesterEmail"]);   // requester details only while pending
        await ApiAssert.MessageErrorAsync(await Anonymous.PostAsync($"/api/v1/auth/approvals/{token}/approve", null), HttpStatusCode.Conflict, "already_used");
    }

    [Fact]
    [EndpointTest("GET /api/v1/auth/approvals/{token}")]
    [EndpointTest("POST /api/v1/auth/approvals/{token}/approve")]
    [EndpointTest("POST /api/v1/auth/approvals/{token}/reject")]
    public async Task Unknown_approval_tokens_are_404_on_every_approval_route()
    {
        var token = Convert.ToBase64String(Guid.NewGuid().ToByteArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        await ApiAssert.ProblemAsync(await Anonymous.GetAsync($"/api/v1/auth/approvals/{token}"), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await Anonymous.PostAsync($"/api/v1/auth/approvals/{token}/approve", null), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await Anonymous.PostAsync($"/api/v1/auth/approvals/{token}/reject", null), HttpStatusCode.NotFound);
    }

    [Fact]
    [EndpointTest("POST /api/v1/auth/approvals/{token}/reject")]
    public async Task Reject_is_204_and_the_user_then_gets_403_not_approved()
    {
        var owner = await ActiveUserAsync();
        var requester = NewEmail("rejected");
        var password = ApiFactory.NewPassword();
        await Anonymous.PostAsJsonAsync("/api/v1/auth/register", new { email = requester, password, displayName = "Rex", owner.WorkspaceId });
        var token = TokenIn(LastMailTo(owner.Email));

        await ApiAssert.EmptyAsync(await Anonymous.PostAsync($"/api/v1/auth/approvals/{token}/reject", null), HttpStatusCode.NoContent);
        await ApiAssert.MessageErrorAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/login", new { email = requester, password }),
            HttpStatusCode.Forbidden, "not_approved");
    }

    [Fact]
    [EndpointTest("POST /api/v1/auth/forgot-password")]
    public async Task Forgot_is_the_same_200_body_for_known_and_unknown_and_400_only_for_malformed()
    {
        var user = await ActiveUserAsync();
        var known = await ApiAssert.OkJsonAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/forgot-password", new { user.Email }));
        var unknown = await ApiAssert.OkJsonAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = NewEmail("ghost") }));
        Assert.Equal(["message"], ApiAssert.PropertyNames(known));
        Assert.Equal(known.ToJsonString(), unknown.ToJsonString());

        await ApiAssert.ProblemAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = "not-an-email" }),
            HttpStatusCode.BadRequest, "Email");
    }

    [Fact]
    [EndpointTest("POST /api/v1/auth/reset-password")]
    public async Task Reset_bad_token_is_400_invalid_token_weak_password_is_a_problem_and_success_is_204()
    {
        var user = await ActiveUserAsync();
        await ApiAssert.MessageErrorAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { token = "not-a-real-token", newPassword = ApiFactory.NewPassword() }), HttpStatusCode.BadRequest, "invalid_token");
        await ApiAssert.MessageErrorAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { token = "", newPassword = ApiFactory.NewPassword() }), HttpStatusCode.BadRequest, "invalid_token");

        await Anonymous.PostAsJsonAsync("/api/v1/auth/forgot-password", new { user.Email });
        var token = TokenIn(api.Email.Sent.Last(m => m.To.Address == user.Email && m.Subject == "Reset your ZenLead password"));

        await ApiAssert.ProblemAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/reset-password", new { token, newPassword = "short" }),
            HttpStatusCode.BadRequest, "NewPassword");
        await ApiAssert.EmptyAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/reset-password",
            new { token, newPassword = ApiFactory.NewPassword() }), HttpStatusCode.NoContent);
    }

    [Fact]
    [EndpointTest("POST /api/v1/auth/change-password")]
    public async Task Change_password_returns_a_new_pair_wrong_current_is_400_and_no_token_is_an_empty_401()
    {
        var user = await ActiveUserAsync();
        var login = await ApiAssert.OkJsonAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/login", new { user.Email, user.Password }));
        var client = api.ClientFor(login["accessToken"]!.GetValue<string>());

        await ApiAssert.MessageErrorAsync(await client.PostAsJsonAsync("/api/v1/auth/change-password",
            new { currentPassword = "Wrong-password-1!", newPassword = ApiFactory.NewPassword() }), HttpStatusCode.BadRequest, "wrong_password");
        await ApiAssert.ProblemAsync(await client.PostAsJsonAsync("/api/v1/auth/change-password",
            new { currentPassword = user.Password, newPassword = "" }), HttpStatusCode.BadRequest, "NewPassword");

        var changed = await ApiAssert.OkJsonAsync(await client.PostAsJsonAsync("/api/v1/auth/change-password",
            new { currentPassword = user.Password, newPassword = ApiFactory.NewPassword() }));
        Assert.Equal(["accessToken", "refreshToken"], ApiAssert.PropertyNames(changed));

        // the auth middleware's own 401 has no body at all (F-01)
        await ApiAssert.EmptyAsync(await Anonymous.PostAsJsonAsync("/api/v1/auth/change-password",
            new { currentPassword = "x", newPassword = "y" }), HttpStatusCode.Unauthorized);
    }

    [Fact]
    [EndpointTest("POST /api/v1/auth/change-password")]
    public async Task Super_admin_can_change_their_password()
    {
        var email = NewEmail("platform");
        var password = ApiFactory.NewPassword();
        var (userId, token) = await api.CreateSuperAdminAsync(email);
        using (var scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<IIdentityService>().SetPasswordAsync(userId, password);

        await ApiAssert.OkJsonAsync(await api.ClientFor(token).PostAsJsonAsync("/api/v1/auth/change-password",
            new { currentPassword = password, newPassword = ApiFactory.NewPassword() }));
    }
}
