// Lab.Backend: il servizio "fragile" del laboratorio.
// La dashboard gli dice che guasto simulare (PUT /control) e lo bombarda su GET /work.

using System.Text.Json.Serialization;
using Lab.Backend;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://localhost:5090");
builder.Logging.SetMinimumLevel(LogLevel.Warning);

builder.Services.AddSingleton<FaultState>();
builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("lab-backend"))
    .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation())
    .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation())
    .WithLogging()
    .UseOtlpExporter(); // OTEL_EXPORTER_OTLP_ENDPOINT, default http://localhost:4317

// Se la dashboard Aspire non è accesa non restiamo ad aspettarla alla chiusura.
builder.Services.ConfigureAll<OtlpExporterOptions>(options => options.TimeoutMilliseconds = 500);

var app = builder.Build();
var state = app.Services.GetRequiredService<FaultState>();

// Un client che annulla la chiamata (timeout della pipeline) non è un errore del backend.
app.Use(async (context, next) =>
{
    try { await next(); }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
});

app.MapGet("/work", async (CancellationToken cancellation) =>
{
    var settings = state.Settings;

    var ok = settings.Mode switch
    {
        FaultMode.Healthy => true,
        FaultMode.TransientErrors => Random.Shared.NextDouble() >= settings.ErrorRate,
        FaultMode.Slow => true,
        FaultMode.Down => false,
        FaultMode.Overloaded => state.TryTakeCapacity(),
        _ => true
    };
    state.Count(served: ok);

    if (!ok)
        return Results.StatusCode(settings.Mode == FaultMode.TransientErrors ? 500 : 503);

    // Il "lavoro": 20 ms di norma, molto di più se il servizio è lento.
    await Task.Delay(settings.Mode == FaultMode.Slow ? settings.LatencyMs : 20, cancellation);
    return Results.Text("fatto");
});

app.MapGet("/control", () => state.Settings);
app.MapPut("/control", (FaultSettings settings) =>
{
    state.Settings = settings;
    Write(ConsoleColor.Cyan, $"Guasto impostato: {Describe(settings)}");
    return settings;
});

app.MapGet("/stats", () => state.Totals);   // contatori dall'avvio

// Una riga al secondo: quante richieste sono arrivate e che fine hanno fatto.
_ = Task.Run(async () =>
{
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
    while (await timer.WaitForNextTickAsync())
    {
        var second = state.CloseSecond();
        if (second.Received == 0) continue;

        Write(second.Rejected == 0 ? ConsoleColor.Green : second.Served == 0 ? ConsoleColor.Red : ConsoleColor.Yellow,
            $"ricevute {second.Received,4} | servite {second.Served,4} | rifiutate {second.Rejected,4}");
    }
});

Write(ConsoleColor.Cyan, "Lab.Backend in ascolto su http://localhost:5090");
app.Run();

static string Describe(FaultSettings settings) => settings.Mode switch
{
    FaultMode.Healthy => "sano",
    FaultMode.TransientErrors => $"errori transitori ({settings.ErrorRate:P0})",
    FaultMode.Slow => $"lento ({settings.LatencyMs} ms)",
    FaultMode.Down => "giù",
    FaultMode.Overloaded => $"sovraccarico (capacità {settings.CapacityPerSecond} richieste/s)",
    _ => settings.Mode.ToString()
};

static void Write(ConsoleColor color, string text)
{
    lock (Console.Out)
    {
        Console.ForegroundColor = color;
        Console.WriteLine($"{DateTime.Now:HH:mm:ss} {text}");
        Console.ResetColor();
    }
}
