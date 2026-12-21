using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AurqythGuard.UnitTests;

public sealed class PlatformSupportApiSmokeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public PlatformSupportApiSmokeTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task PlatformSupportTicketList_RequiresPlatformAdminAuthentication()
    {
        var response = await _client.GetAsync("/api/v1/platform/support/tickets");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PlatformSupportTicketDetail_RequiresPlatformAdminAuthentication()
    {
        var response = await _client.GetAsync($"/api/v1/platform/support/tickets/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
    [Fact]
    public async Task InvestigationEvidenceUpload_RequiresSupportInvestigationAuthentication()
    {
        using var form = new MultipartFormDataContent();
        using var file = new ByteArrayContent(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D });
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "evidence.pdf");
        var response = await _client.PostAsync($"/api/v1/support/investigations/{Guid.NewGuid()}/evidence", form);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task InvestigationEvidenceDownload_RequiresSupportInvestigationAuthentication()
    {
        var response = await _client.GetAsync($"/api/v1/support/investigations/{Guid.NewGuid()}/evidence/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

}
