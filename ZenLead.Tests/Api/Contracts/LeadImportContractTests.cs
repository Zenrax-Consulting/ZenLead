using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using ZenLead.Domain.Entities;
using ZenLead.Domain.Enums;
using ZenLead.Tests.Api.Inventory;
using ZenLead.Tests.Api.Support;

namespace ZenLead.Tests.Api.Contracts;

/// <summary>
/// HTTP contract for <c>/api/v1/leads/import</c> (F15): upload validation, start, status and the errors CSV. Hangfire is off in the
/// test host, so a started batch stays <c>Pending</c>; processing is covered by the job tests (T05).
/// </summary>
public class LeadImportContractTests(ContractApiFactory api) : IClassFixture<ContractApiFactory>
{
    private const string Url = "/api/v1/leads/import";
    private const string Csv = "First,Last,Email,Title,Company\nJane,Doe,jane@acme.test,CTO,Acme\nJohn,Roe,john@acme.test,CEO,Acme\n";

    private static MultipartFormDataContent Upload(byte[] bytes, string fileName = "leads.csv", string contentType = "text/csv")
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "file", fileName } };
    }

    private static object Mapping(string? email = "Email")
        => new { firstName = "First", lastName = "Last", email, title = "Title", companyName = "Company" };

    private static async Task<Guid> UploadOkAsync(Tenant t)
        => (await ApiAssert.OkJsonAsync(await t.Client.PostAsync(Url, Upload(Encoding.UTF8.GetBytes(Csv)))))["batchId"]!.GetValue<Guid>();

    [Fact]
    [EndpointTest("POST /api/v1/leads/import")]
    public async Task Upload_returns_the_preview_shape_and_a_guessed_mapping()
    {
        var t = await api.NewTenantAsync();
        var body = await ApiAssert.OkJsonAsync(await t.Client.PostAsync(Url, Upload(Encoding.UTF8.GetBytes(Csv))));
        Assert.Equal(["batchId", "headers", "rowCount", "sampleRows", "suggestedMapping"], ApiAssert.PropertyNames(body));
        Assert.Equal(2, body["rowCount"]!.GetValue<int>());
        Assert.Equal("Email", body["suggestedMapping"]!["email"]!.GetValue<string>());
        Assert.Contains(api.Blobs.Blobs.Keys, k => k.Contains(t.WorkspaceId.ToString()));   // stored under the caller's workspace
    }

    [Fact]
    [EndpointTest("POST /api/v1/leads/import")]
    public async Task Upload_rejections_wrong_content_type_no_file_wrong_extension_too_large_and_unparseable()
    {
        var t = await api.NewTenantAsync();

        // JSON instead of multipart: [FromForm] binding refuses it before the action runs, with the framework's bare 415 (F-01)
        await ApiAssert.EmptyAsync(await t.Client.PostAsJsonAsync(Url, new { file = Csv }), HttpStatusCode.UnsupportedMediaType);

        await ApiAssert.ProblemAsync(await t.Client.PostAsync(Url, new MultipartFormDataContent { { new StringContent("x"), "other" } }),
            HttpStatusCode.BadRequest);
        await ApiAssert.ProblemAsync(await t.Client.PostAsync(Url, Upload(Encoding.UTF8.GetBytes(Csv), "leads.xlsx")), HttpStatusCode.BadRequest);
        await ApiAssert.ProblemAsync(await t.Client.PostAsync(Url, Upload(Encoding.UTF8.GetBytes(Csv), "leads.csv.exe")), HttpStatusCode.BadRequest);

        // over 10 MB but inside the request limit (10 MB + 1 MB multipart allowance): the action's own 413 problem
        var big = new byte[10 * 1024 * 1024 + 1];
        Array.Fill(big, (byte)'a');
        await ApiAssert.ProblemAsync(await t.Client.PostAsync(Url, Upload(big)), HttpStatusCode.RequestEntityTooLarge);

        await ApiAssert.ProblemAsync(await t.Client.PostAsync(Url, Upload([0xFF, 0xFE, 0x00, 0x00, 0x01])), HttpStatusCode.BadRequest);
    }

    [Fact]
    [EndpointTest("POST /api/v1/leads/import/{batchId}/start")]
    [EndpointTest("GET /api/v1/leads/import/{batchId}/status")]
    public async Task Start_is_202_twice_is_409_and_a_missing_email_mapping_is_a_400_problem()
    {
        var t = await api.NewTenantAsync();
        var batch = await UploadOkAsync(t);

        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync($"{Url}/{batch}/start", Mapping(email: null)),
            HttpStatusCode.BadRequest, traceId: false, "mapping");   // F-06
        await ApiAssert.StatusAsync(await t.Client.PostAsJsonAsync($"{Url}/{batch}/start", Mapping()), HttpStatusCode.Accepted);
        await ApiAssert.ProblemAsync(await t.Client.PostAsJsonAsync($"{Url}/{batch}/start", Mapping()), HttpStatusCode.Conflict);

        var status = await ApiAssert.OkJsonAsync(await t.Client.GetAsync($"{Url}/{batch}/status"));
        Assert.Equal(
            ["errorCount", "failureReason", "fileName", "id", "importedCount", "percent", "processedRowCount", "rowCount", "skippedDuplicateCount",
             "skippedSuppressedCount", "status"],
            ApiAssert.PropertyNames(status));
        Assert.Equal("leads.csv", status["fileName"]!.GetValue<string>());
        Assert.Equal(2, status["rowCount"]!.GetValue<int>());
    }

    [Fact]
    [EndpointTest("GET /api/v1/leads/import/{batchId}/errors")]
    public async Task Errors_is_a_csv_download_with_a_content_disposition_filename()
    {
        var t = await api.NewTenantAsync();
        var batchId = Guid.NewGuid();
        await api.SeedAsync(async db =>
        {
            db.CsvImportBatches.Add(new CsvImportBatch
            {
                Id = batchId, WorkspaceId = t.WorkspaceId, CreatedBy = t.UserId, FileName = "leads.csv", BlobPath = "x", RowCount = 3,
                ProcessedRowCount = 3, ErrorCount = 1, Status = CsvImportStatus.Completed, CreatedAt = DateTime.UtcNow,
                ErrorLogJson = """[{"row":2,"email":"=cmd()","reason":"Invalid email address."}]"""
            });
            await db.SaveChangesAsync();
        });

        var response = await t.Client.GetAsync($"{Url}/{batchId}/errors");
        await ApiAssert.StatusAsync(response, HttpStatusCode.OK);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal($"import-{batchId:N}-issues.csv", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("Invalid email address.", text);
    }

    [Fact]
    [EndpointTest("POST /api/v1/leads/import/{batchId}/start")]
    [EndpointTest("GET /api/v1/leads/import/{batchId}/status")]
    [EndpointTest("GET /api/v1/leads/import/{batchId}/errors")]
    public async Task Workspace_B_gets_a_404_problem_on_workspace_As_batch()
    {
        var a = await api.NewTenantAsync();
        var b = await api.NewTenantAsync();
        var batch = await UploadOkAsync(a);

        await ApiAssert.ProblemAsync(await b.Client.PostAsJsonAsync($"{Url}/{batch}/start", Mapping()), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await b.Client.GetAsync($"{Url}/{batch}/status"), HttpStatusCode.NotFound);
        await ApiAssert.ProblemAsync(await b.Client.GetAsync($"{Url}/{batch}/errors"), HttpStatusCode.NotFound);

        // A's batch was not started by B's attempt
        var status = await ApiAssert.OkJsonAsync(await a.Client.GetAsync($"{Url}/{batch}/status"));
        Assert.Equal("Uploaded", status["status"]!.GetValue<string>());
    }
}
