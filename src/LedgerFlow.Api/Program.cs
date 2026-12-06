using System.Diagnostics;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Contracts;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService(options => options.ServiceName = "LedgerFlow.Api");

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        context.ProblemDetails.Extensions["traceId"] =
            Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier;
        context.ProblemDetails.Extensions["code"] =
            $"HTTP_{context.ProblemDetails.Status ?? context.HttpContext.Response.StatusCode}";
    };
});

builder.Services.AddOpenApi("v1", options =>
{
    options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_2;
});

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapGet("/health/live", () => Results.Ok(new HealthResponse("Live")))
    .WithName("LiveHealth")
    .Produces<HealthResponse>(StatusCodes.Status200OK);

app.MapGet("/health/ready", () => Results.Ok(new HealthResponse("Ready")))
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
    .Produces<SystemVersionResponse>(StatusCodes.Status200OK);

app.MapOpenApi();

app.Run();

public partial class Program
{
}
