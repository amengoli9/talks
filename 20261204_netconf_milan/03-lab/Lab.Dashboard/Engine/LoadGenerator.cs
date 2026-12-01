using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Http.Diagnostics;
using Polly.CircuitBreaker;
using Polly.RateLimiting;

namespace Lab.Dashboard.Engine;

/// <summary>
/// Gli "utenti" del laboratorio: N richieste al secondo verso il backend, attraverso la pipeline scelta.
/// È a ciclo aperto: non aspetta le risposte, come fanno gli utenti veri.
/// </summary>
public sealed class LoadGenerator(
    IHttpClientFactory factory,
    LabStats stats,
    BackendControl backend,
    IMeterFactory meterFactory) : BackgroundService
{
    public const int MaxRequestsPerSecond = 300;
    public const int SpikeMultiplier = 3;
    private const int MaxInFlight = 3000;
    private static readonly TimeSpan SpikeDuration = TimeSpan.FromSeconds(10);

    private readonly LabRequests _requests = LabMetrics.CreateLabRequests(meterFactory.Create(LabMetrics.MeterName));
    private int _inFlight;
    private long _spikeUntil;

    public bool Running { get; set; }
    public int RequestsPerSecond { get; set; } = 80;
    public PipelineKind Pipeline { get; set; } = PipelineKind.None;

    public int InFlight => Volatile.Read(ref _inFlight);
    public bool SpikeActive => Stopwatch.GetTimestamp() < Volatile.Read(ref _spikeUntil);
    public int EffectiveRequestsPerSecond => SpikeActive ? RequestsPerSecond * SpikeMultiplier : RequestsPerSecond;

    /// <summary>Picco di traffico: il triplo delle richieste per 10 secondi.</summary>
    public void TriggerSpike() =>
        Volatile.Write(ref _spikeUntil, Stopwatch.GetTimestamp() + (long)(SpikeDuration.TotalSeconds * Stopwatch.Frequency));

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
        var last = Stopwatch.GetTimestamp();
        var owed = 0.0;   // richieste "maturate" e non ancora partite

        while (await timer.WaitForNextTickAsync(stopping))
        {
            var now = Stopwatch.GetTimestamp();
            var elapsed = Stopwatch.GetElapsedTime(last, now).TotalSeconds;
            last = now;

            if (!Running)
            {
                owed = 0;
                continue;
            }

            owed = Math.Min(owed + elapsed * EffectiveRequestsPerSecond, MaxRequestsPerSecond * SpikeMultiplier);
            for (; owed >= 1; owed--)
                _ = SendOneAsync(Pipeline, backend.Settings.Mode);
        }
    }

    private async Task SendOneAsync(PipelineKind pipeline, FaultMode fault)
    {
        stats.RecordStarted();

        // Paracadute: se le richieste in volo sono troppe non ne facciamo partire altre.
        if (Interlocked.Increment(ref _inFlight) > MaxInFlight)
        {
            Interlocked.Decrement(ref _inFlight);
            stats.RecordResult(RequestOutcome.Failed, latencyMs: null);
            return;
        }

        var info = RequestInfo.Current = new RequestInfo();
        var started = Stopwatch.GetTimestamp();
        RequestOutcome outcome;

        try
        {
            // Lo span padre raggruppa i tentativi della stessa richiesta in un unico trace.
            using var activity = Telemetry.Source.StartActivity("richiesta utente");
            activity?.SetTag("lab.pipeline", pipeline.ToString());
            activity?.SetTag("lab.fault", fault.ToString());

            using var request = new HttpRequestMessage(HttpMethod.Get, "/work");

            // Metrics enrichment: questi due valori diventano le dimensioni
            // request.name e request.dependency.name delle metriche di resilienza.
            request.SetRequestMetadata(new RequestMetadata { RequestName = "GET /work", DependencyName = "lab-backend" });

            using var response = await factory.CreateClient(pipeline.ToString()).SendAsync(request);
            outcome = response.IsSuccessStatusCode ? RequestOutcome.Ok : RequestOutcome.Failed;
        }
        catch (Exception exception) when (exception is BrokenCircuitException or RateLimiterRejectedException)
        {
            outcome = RequestOutcome.Rejected;
        }
        catch (Exception)
        {
            outcome = RequestOutcome.Failed;
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }

        stats.RecordResult(outcome, Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        // La metrica custom del lab, con i tag tipizzati (bool e int: novità .NET 11).
        _requests.Add(1, new RequestTags
        {
            Pipeline = pipeline.ToString(),
            Fault = fault.ToString(),
            Success = outcome == RequestOutcome.Ok,
            Attempts = info.Attempts
        });
    }
}
