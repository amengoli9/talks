// Telemetria della demo: identica in tutti gli esempi.
// OpenTelemetry con exporter OTLP + arricchimento delle metriche di resilienza.

using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Polly.Telemetry;

namespace Demo;

public static class Telemetry
{
    // Lo span "padre" di ogni chiamata logica: raggruppa i tentativi in un unico trace.
    public static readonly ActivitySource Source = new("Demo.Resilience");

    // Mettilo a false quando gli eventi sono centinaia e a console darebbero solo fastidio.
    public static bool ShowEventsOnConsole { get; set; } = true;

    public static void AddDemoTelemetry(this HostApplicationBuilder builder, string serviceName)
    {
        // Metrics enrichment: aggiunge alle metriche di resilienza le dimensioni
        // error.type, request.name e request.dependency.name.
        builder.Services.AddResilienceEnricher();

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing => tracing
                .AddSource(Source.Name)
                .AddHttpClientInstrumentation())      // uno span per ogni tentativo HTTP
            .WithMetrics(metrics => metrics
                .AddMeter("Polly")                    // le metriche delle pipeline di resilienza
                .AddHttpClientInstrumentation())
            .WithLogging()
            .UseOtlpExporter();                       // OTEL_EXPORTER_OTLP_ENDPOINT, default http://localhost:4317

        // Metriche esportate ogni secondo: la demo dura poco.
        builder.Services.Configure<PeriodicExportingMetricReaderOptions>(
            options => options.ExportIntervalMilliseconds = 1000);

        // Se la dashboard non è accesa non restiamo ad aspettarla alla chiusura.
        builder.Services.ConfigureAll<OtlpExporterOptions>(options => options.TimeoutMilliseconds = 500);

        // I log completi vanno via OTLP. A console, al posto delle righe di log,
        // stampiamo una riga corta per ogni evento di resilienza.
        builder.Logging.AddFilter<ConsoleLoggerProvider>(null, LogLevel.Warning);
        builder.Logging.AddFilter<ConsoleLoggerProvider>("Polly", LogLevel.None);
        builder.Services.Configure<TelemetryOptions>(options => options.TelemetryListeners.Add(new ConsoleEvents()));
    }

    // Riceve gli stessi eventi che alimentano log e metriche di resilienza.
    private sealed class ConsoleEvents : TelemetryListener
    {
        public override void Write<TResult, TArgs>(in TelemetryEventArguments<TResult, TArgs> args)
        {
            // Gli eventi senza strategia sono "pipeline iniziata/finita": qui non servono.
            if (!ShowEventsOnConsole || string.IsNullOrEmpty(args.Source.StrategyName)) return;

            var outcome = args.Outcome switch
            {
                { Exception: { } exception } => exception.GetType().Name,
                { Result: HttpResponseMessage response } => ((int)response.StatusCode).ToString(),
                _ => ""
            };

            var text = args.Arguments is ExecutionAttemptArguments attempt
                ? $"tentativo {attempt.AttemptNumber + 1} -> {(outcome == "" ? "ok" : outcome)} ({attempt.Duration.TotalMilliseconds:0} ms)"
                : $"{args.Event.EventName} {outcome}";

            lock (Console.Out)
            {
                Console.ForegroundColor = args.Arguments is ExecutionAttemptArguments ? ConsoleColor.DarkGray : ConsoleColor.Yellow;
                Console.WriteLine($"   [{args.Source.StrategyName}] {text}");
                Console.ResetColor();
            }
        }
    }
}
