using FileService.Core.Messaging;
using FileService.Web.Configuration;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Serilog;

try
{
    Log.Information("Starting web application");

    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, lc) => lc
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("ServiceName", "FileService"));

    builder.Services.ConfigureApp(builder.Configuration);

    builder.AddWolverine();

    var app = builder.Build();

    await app.ConfigureExtensions();
    app.MapControllers();
    app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
    app.MapHealthChecks("/health/ready");

    await app.RunAsync().ConfigureAwait(false);
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

namespace FileService.Web
{
    public partial class Program;
}