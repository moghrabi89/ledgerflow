using System.Diagnostics;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService(options => options.ServiceName = "LedgerFlow.Api");

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        context.ProblemDetails.Extensions["traceId"] =
            Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier;
        context.ProblemDetails.Extensions.TryAdd(
            "code",
            $"HTTP_{context.ProblemDetails.Status ?? context.HttpContext.Response.StatusCode}");
    };
});

builder.Services.AddOpenApi("v1", options =>
{
    options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_2;
});

var securityOptions = SecurityRuntimeOptions.FromConfiguration(builder.Configuration);
builder.Services.AddSingleton(securityOptions);
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton<IPasswordHashService, AspNetPasswordHashService>();
builder.Services.AddSingleton<OpaqueSessionStore>();
builder.Services.AddSingleton<IUserIdentityStore>(_ =>
    new EfSecurityIdentityStore(builder.Configuration.GetConnectionString("LedgerFlow")));

builder.Services
    .AddAuthentication(OpaqueBearerAuthenticationDefaults.Scheme)
    .AddScheme<AuthenticationSchemeOptions, OpaqueBearerAuthenticationHandler>(
        OpaqueBearerAuthenticationDefaults.Scheme,
        _ => { });

var fallbackPolicy = new AuthorizationPolicyBuilder()
    .RequireAuthenticatedUser()
    .Build();

builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(fallbackPolicy);
builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health/live", () => Results.Ok(new HealthResponse("Live")))
    .AllowAnonymous()
    .WithName("LiveHealth")
    .Produces<HealthResponse>(StatusCodes.Status200OK);

app.MapGet("/health/ready", () => Results.Ok(new HealthResponse("Ready")))
    .AllowAnonymous()
    .WithName("ReadyHealth")
    .Produces<HealthResponse>(StatusCodes.Status200OK);

app.MapGet("/api/v1/system/version", () =>
    {
        var assemblyVersion = typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.1.0.0";
        return Results.Ok(new SystemVersionResponse(
            "LedgerFlow",
            "1.0",
            assemblyVersion,
            "0.1.0"));
    })
    .WithName("SystemVersion")
    .Produces<SystemVersionResponse>(StatusCodes.Status200OK)
    .ProducesProblem(StatusCodes.Status401Unauthorized);

app.MapAuthenticationEndpoints();
app.MapOpenApi().AllowAnonymous();

app.Run();

public partial class Program
{
}
