using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OsitoPolar.Shared.Health;
using Xunit;

namespace IAM.Tests;

public class HealthEndpointTests
{
    private static List<RouteEndpoint> HealthEndpoints()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddOsitoHealth();
        var app = builder.Build();
        app.MapOsitoHealth();
        return ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().ToList();
    }

    [Fact]
    public void Live_and_ready_are_mapped_and_anonymous()
    {
        var eps = HealthEndpoints();
        Assert.Contains(eps, e => e.RoutePattern.RawText == "/health/live");
        Assert.Contains(eps, e => e.RoutePattern.RawText == "/health/ready");
        Assert.All(eps, e => Assert.NotNull(e.Metadata.GetMetadata<IAllowAnonymous>()));
    }
}
