using BabyLogLite.Core;
using BabyLogLite.Sqlite;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSerilog((_, logger) => logger
    .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console());

var telemetry = builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("BabyLogLite.Api"))
    .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation())
    .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation());

if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
    telemetry.UseOtlpExporter();

var databasePath = Path.GetFullPath(
    builder.Configuration["DatabasePath"] ?? "data/babylog-lite.db",
    builder.Environment.ContentRootPath);
Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);

builder.Services.AddSingleton<IFeedingStore>(new SqliteFeedingStore(databasePath));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IFeedingLog, FeedingLog>();

var app = builder.Build();
app.UseSerilogRequestLogging();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/feedings", (IFeedingLog log) => TypedResults.Ok(log.List()));

app.MapPost("/feedings", (RecordFeeding request, IFeedingLog log) =>
{
    var feeding = log.Record(request.Milliliters);
    return feeding is null
        ? Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["milliliters"] = ["Inserisci una quantità maggiore di zero."]
        })
        : Results.Created((string?)null, feeding);
});

app.Run();

record RecordFeeding(int Milliliters);
