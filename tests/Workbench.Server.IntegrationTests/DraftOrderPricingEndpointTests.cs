// Copyright (c) 2026 The White Stag Collection.
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Workbench.Server.IntegrationTests.Infrastructure;
using Workbench.Server.Purchasing;
using Xunit;
using static Workbench.Server.IntegrationTests.AcquisitionEndpointTests;
namespace Workbench.Server.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class DraftOrderPricingEndpointTests(SqlServerFixture sqlServer)
{
    [Theory]
    [InlineData("/api/purchase-order-drafts")]
    [InlineData("/api/v2/purchase-order-drafts")]
    [InlineData("/api/v3/purchase-order-drafts")]
    [InlineData("/api/v4/purchase-order-drafts")]
    public async Task RetiredRoutesRejectWithoutReadingMalformedBodies(string path)
    {
        // GIVEN an obsolete caller sending a non-JSON request without beta revision or login.
        await using var application = new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>();
        using var client = application.CreateClient();
        // WHEN legacy writes reach removed routes THEN the unsupported response does not bind the old body.
        var detail = $"{path}/{Guid.NewGuid()}";
        foreach (var (method, target) in new[] { (HttpMethod.Post, path), (HttpMethod.Put, detail), (HttpMethod.Delete, detail) })
        {
            using var request = new HttpRequestMessage(method, target) { Content = new StringContent("not-json") };
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal("api_contract_unsupported", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }
    }
    private const string Path = "/api/beta/purchase-order-drafts";
    [Fact]
    public async Task CalculationIsPrivateProtectedAndDoesNotPersist()
    {
        // GIVEN an unauthenticated browser and an exact per-unit draft.
        await using var app = await AuthTestApplication.CreateAsync(sqlServer);
        using var client = app.CreateClient();
        var draft = DraftOrderPricingTests.Empty with { Entries = [DraftOrderPricingTests.Line with { Quantity = "12.5", Price = "20" }] };
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(Path + "/calculate", new CalculateDraftOrderRequest(draft))).StatusCode);
        await LoginAsync(client);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Path + "/calculate", new CalculateDraftOrderRequest(draft))).StatusCode);
        // WHEN calculated with authentication and antiforgery THEN the server returns an exact private estimate without creating a draft.
        var response = await SendAsync(client, HttpMethod.Post, Path + "/calculate", new CalculateDraftOrderRequest(draft));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("250.0000", (await response.Content.ReadFromJsonAsync<DraftCalculationResponse>())!.MerchandiseEstimate);
        Assert.Empty((await client.GetFromJsonAsync<DraftOrderPageResponse>(Path))!.Items);
        var invalid = await SendAsync(client, HttpMethod.Post, Path + "/calculate", new CalculateDraftOrderRequest(draft with { Entries = [draft.Entries[0] with { Quantity = "0" }] }));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var problem = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("draft_validation_failed", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("draft.entries[0].quantity", out _));
    }
}
