using System.Net;
using System.Net.Http.Headers;
using System.Text;
using ZenLead.Api.Controllers.V1.Webhooks;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;
using ZenLead.Tests.Support;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>
/// Shape-level contract for the two SendGrid webhooks (F25, F28): what each answers, never what it does with the payload. Secret and
/// signature logic, replay and size limits are T04/T05 (and SendGridInboundControllerTests / SendGridEventsControllerTests).
/// Webhooks are not tenant-scoped by token: the workspace comes from the signed or secret-guarded payload, so there is no B-vs-A case here.
/// </summary>
public class WebhooksContractTests(EventWebhookApiFactory api) : IClassFixture<EventWebhookApiFactory>
{
    private const string InboundUrl = "/api/v1/webhooks/sendgrid/inbound";
    private const string EventsUrl = "/api/v1/webhooks/sendgrid/events";

    private static MultipartFormDataContent Form(Dictionary<string, string> fields)
    {
        var content = new MultipartFormDataContent();
        foreach (var (key, value) in fields) content.Add(new StringContent(value, Encoding.UTF8), key);
        return content;
    }

    private HttpRequestMessage Events(byte[] body, bool sign = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, EventsUrl) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        if (!sign) return request;
        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        request.Headers.TryAddWithoutValidation(SendGridEventsController.TimestampHeader, ts);
        request.Headers.TryAddWithoutValidation(SendGridEventsController.SignatureHeader, api.Signer.Sign(ts, body));
        return request;
    }

    [Fact]
    [EndpointTest("POST /api/v1/webhooks/sendgrid/inbound")]
    public async Task Inbound_answers_401_problem_without_the_secret_400_for_a_non_form_post_and_an_empty_200_otherwise()
    {
        var anonymous = api.ClientFor(null);
        var fields = InboundFixtures.Load("gmail-reply", Guid.NewGuid());

        await ApiAssert.ProblemAsync(await anonymous.PostAsync(InboundUrl, Form(fields)), HttpStatusCode.Unauthorized);
        await ApiAssert.ProblemAsync(await anonymous.PostAsync($"{InboundUrl}?secret={ApiFactory.InboundSecret}",
            new StringContent("{}", Encoding.UTF8, "application/json")), HttpStatusCode.BadRequest);

        // unmatched mail is acknowledged (and quarantined) so SendGrid never retries it
        var ok = await anonymous.PostAsync($"{InboundUrl}?secret={ApiFactory.InboundSecret}", Form(fields));
        await ApiAssert.EmptyAsync(ok, HttpStatusCode.OK);
    }

    [Fact]
    [EndpointTest("POST /api/v1/webhooks/sendgrid/events")]
    public async Task Events_answer_401_problem_unsigned_400_problem_for_a_signed_non_array_and_an_empty_200_for_a_batch()
    {
        var anonymous = api.ClientFor(null);
        var batch = EventFixtures.Body(EventFixtures.Event("delivered", Guid.NewGuid(), Guid.NewGuid(), DateTime.UtcNow.AddMinutes(-1)));

        await ApiAssert.ProblemAsync(await anonymous.SendAsync(Events(batch, sign: false)), HttpStatusCode.Unauthorized);
        await ApiAssert.ProblemAsync(await anonymous.SendAsync(Events("""{"not":"an array"}"""u8.ToArray())), HttpStatusCode.BadRequest);
        await ApiAssert.EmptyAsync(await anonymous.SendAsync(Events(batch)), HttpStatusCode.OK);
    }
}
