using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace SellEase.Api.Tests;

[Collection(ApiCollection.Name)]
public class HealthEndpointTests(ApiFixture api)
{
    [Fact]
    public async Task Health_is_ok_when_the_database_answers()
    {
        var response = await api.Factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.Equal("ok", body?.Status);
    }

    [Fact]
    public async Task Health_reports_503_when_the_database_is_unreachable()
    {
        // Nothing listens on port 1, so the database can't be reached: uptime monitoring must see a failure.
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2");
        });

        var response = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    private sealed record HealthResponse(string Status, string App);
}
