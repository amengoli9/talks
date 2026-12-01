// FlakyApi: il servizio "fragile" che gli esempi chiamano.
// Ogni endpoint simula un problema diverso. Ascolta su due porte (5080 e 5081)
// così l'esempio di hedging ha davvero due indirizzi a cui rivolgersi.

using System.Collections.Concurrent;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://localhost:5080", "http://localhost:5081");
builder.Logging.SetMinimumLevel(LogLevel.Warning); // a console vogliamo solo le nostre righe

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("flaky-api"))
    .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation())
    .WithLogging()
    .UseOtlpExporter(); // OTEL_EXPORTER_OTLP_ENDPOINT, default http://localhost:4317

// Se la dashboard Aspire non è accesa non restiamo ad aspettarla alla chiusura.
builder.Services.ConfigureAll<OtlpExporterOptions>(options => options.TimeoutMilliseconds = 500);

var app = builder.Build();

string[] getOrPost = ["GET", "POST"];
var callsById = new ConcurrentDictionary<string, int>();
var downCalls = 0;

// Una riga a console per ogni chiamata ricevuta: è il punto di vista del servizio.
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (OperationCanceledException)
    {
        Print(context, ConsoleColor.Yellow, "annullata dal client");
        return;
    }

    if (context.Request.Path == "/down") return; // riepilogata una volta al secondo, vedi sotto

    var status = context.Response.StatusCode;
    Print(context, status < 400 ? ConsoleColor.Green : ConsoleColor.Red, status.ToString());
});

// Sempre sano.
app.MapMethods("/ok", getOrPost, () => "tutto bene");

// Per ogni id fallisce le prime N chiamate, poi risponde: un errore transitorio.
app.MapMethods("/flaky/{id}", getOrPost, (HttpContext context, string id, int failures = 2) =>
{
    var call = callsById.AddOrUpdate(id, 1, (_, count) => count + 1);
    context.Items["note"] = $"chiamata {call} per questo id";

    return call <= failures
        ? Results.Text($"errore temporaneo (chiamata {call})", statusCode: 500)
        : Results.Text($"piadina pronta, alla chiamata {call}");
});

// Risponde, ma dopo un po'.
app.MapMethods("/slow", getOrPost, async (CancellationToken cancellation, int ms = 3000) =>
{
    await Task.Delay(ms, cancellation);
    return $"risposta arrivata dopo {ms} ms";
});

// Sempre giù.
app.MapMethods("/down", getOrPost, () =>
{
    Interlocked.Increment(ref downCalls);
    return Results.Text("servizio non disponibile", statusCode: 503);
});

// Lento sulla porta 5080, immediato sulla 5081: serve all'esempio di hedging.
app.MapMethods("/hedge", getOrPost, async (HttpContext context, CancellationToken cancellation) =>
{
    var port = context.Connection.LocalPort;
    if (port == 5080) await Task.Delay(3000, cancellation);
    return $"risposta dalla porta {port}";
});

// /down può ricevere centinaia di chiamate al secondo: le riassumiamo.
_ = Task.Run(async () =>
{
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
    while (await timer.WaitForNextTickAsync())
    {
        var count = Interlocked.Exchange(ref downCalls, 0);
        if (count > 0) WriteLine(ConsoleColor.Red, $"  /down   {count,4} chiamate nell'ultimo secondo -> 503");
    }
});

WriteLine(ConsoleColor.Cyan, "FlakyApi in ascolto su http://localhost:5080 e http://localhost:5081");
WriteLine(ConsoleColor.Cyan, "Endpoint: /ok  /flaky/{id}  /slow?ms=3000  /down  /hedge");
app.Run();

static void Print(HttpContext context, ConsoleColor color, string outcome)
{
    var request = context.Request;
    var note = context.Items.TryGetValue("note", out var value) ? $"  ({value})" : "";
    WriteLine(color, $"  :{context.Connection.LocalPort} {request.Method,-4} {request.Path}{request.QueryString} -> {outcome}{note}");
}

static void WriteLine(ConsoleColor color, string text)
{
    lock (Console.Out)
    {
        Console.ForegroundColor = color;
        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {text}");
        Console.ResetColor();
    }
}
