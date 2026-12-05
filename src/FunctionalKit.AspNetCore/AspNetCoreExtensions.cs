using FunctionalKit.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace FunctionalKit.Extensions;

/// <summary>
/// Wires FunctionalKit into ASP.NET Core.
/// </summary>
public static class AspNetCoreExtensions
{
    /// <summary>
    /// Adds ProblemDetails and the FunctionalKit exception handler.
    /// </summary>
    public static IServiceCollection AddFunctionalKitAspNetCore(this IServiceCollection services)
    {
        services.AddProblemDetails();
        services.AddExceptionHandler<FunctionalKitExceptionHandler>();
        return services;
    }

    /// <summary>
    /// Turns unhandled exceptions into ProblemDetails responses, mapping FunctionalKit exceptions to the right status code.
    /// Call it early in the pipeline.
    /// </summary>
    public static IApplicationBuilder UseFunctionalKit(this IApplicationBuilder app)
    {
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        return app;
    }
}
