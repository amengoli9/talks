using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Lab.Dashboard.Engine;

public static class Telemetry
{
    public static readonly ActivitySource Source = new("Lab");

    public static void AddLabTelemetry(this WebApplicationBuilder builder)
    {
        // Metrics enrichment: aggiunge alle metriche di resilienza le dimensioni
        // error.type, request.name e request.dependency.name.
        builder.Services.AddResilienceEnricher();

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("lab-dashboard"))
            .WithTracing(tracing => tracing
                .AddSource(Source.Name)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                // Il lab fa centinaia di richieste al secondo: teniamo un trace su dieci.
                .SetSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(0.1))))
            .WithMetrics(metrics => metrics
                .AddMeter("Polly")                    // le metriche delle pipeline di resilienza
                .AddMeter(LabMetrics.MeterName)       // la metrica custom del lab
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation())
            .WithLogging()
            .UseOtlpExporter();                       // OTEL_EXPORTER_OTLP_ENDPOINT, default http://localhost:4317

        builder.Services.Configure<PeriodicExportingMetricReaderOptions>(
            options => options.ExportIntervalMilliseconds = 1000);
        builder.Services.ConfigureAll<OtlpExporterOptions>(options => options.TimeoutMilliseconds = 500);

        // A console teniamo solo gli errori veri: gli eventi di resilienza si vedono in dashboard.
        builder.Logging.AddFilter<Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider>(null, LogLevel.Warning);
        builder.Logging.AddFilter<Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider>("Polly", LogLevel.None);
    }
}
