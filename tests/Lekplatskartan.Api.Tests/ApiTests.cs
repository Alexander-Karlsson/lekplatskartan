using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Lekplatskartan.Api.Tests;

public sealed class ApiTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _app;

    public ApiTests(WebApplicationFactory<Program> app)
    {
        _app = app.WithWebHostBuilder(builder => builder.UseSetting("Database:MigrateOnStartup", "false"));
    }

    [Fact]
    public async Task Liveness_returns_ok_without_database()
    {
        using var client = _app.CreateClient();
        using var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("ok", body.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Info_exposes_project_name_version_and_attribution()
    {
        using var client = _app.CreateClient();
        using var body = JsonDocument.Parse(await client.GetStringAsync("/api/info", TestContext.Current.CancellationToken));

        Assert.Equal("Lekplatskartan", body.RootElement.GetProperty("name").GetString());
        Assert.True(Version.TryParse(body.RootElement.GetProperty("version").GetString(), out _));
        Assert.Equal("© OpenStreetMap contributors", body.RootElement.GetProperty("attribution").GetString());
    }

    [Fact]
    public async Task Development_exposes_openapi_document()
    {
        using var client = _app.CreateClient();
        using var body = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken));

        Assert.True(body.RootElement.GetProperty("paths").TryGetProperty("/health", out _));
    }
}
