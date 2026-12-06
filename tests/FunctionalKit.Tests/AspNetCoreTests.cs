using System.Net;
using FunctionalKit.AspNetCore;
using FunctionalKit.Core;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace FunctionalKit.Tests;

public class AspNetCoreTests
{
    private static async Task<WebApplication> StartAppAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<CallCounter>();
        builder.Services.AddSingleton<OrderInbox>();
        builder.AddFunctionalKit();
        builder.Services.AddFunctionalKitAspNetCore();

        var app = builder.Build();
        app.UseFunctionalKit();
        app.MapGet("/ping/{name}", (string name, IMessenger messenger) => messenger.QueryAsync(new ValidatedPing(name == "-" ? "" : name)));
        app.MapGet("/maybe/{id:int}", (int id) => (id == 1 ? Optional<string>.Of("one") : Optional<string>.Empty()).ToHttpResult());
        app.MapGet("/result/{ok:bool}", (bool ok) => (ok ? Result<int>.Success(1) : Result<int>.Failure("bad input")).ToHttpResult());
        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task Validation_errors_become_400_problem_details()
    {
        await using var app = await StartAppAsync();
        var client = app.GetTestClient();

        var response = await client.GetAsync("/ping/-");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Name is required", await response.Content.ReadAsStringAsync());
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Optional_and_result_map_to_status_codes()
    {
        await using var app = await StartAppAsync();
        var client = app.GetTestClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/maybe/1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/maybe/2")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/result/true")).StatusCode);

        var failed = await client.GetAsync("/result/false");
        Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        Assert.Contains("bad input", await failed.Content.ReadAsStringAsync());
    }
}
