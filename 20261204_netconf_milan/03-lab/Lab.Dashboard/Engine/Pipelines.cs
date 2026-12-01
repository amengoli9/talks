using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.Telemetry;

namespace Lab.Dashboard.Engine;

/// <summary>La leva "pipeline": le cinque alternative messe a confronto nel laboratorio.</summary>
public enum PipelineKind { None, RetryOnly, RetryWithBudget, Standard, StandardWithBudget }

public static class Pipelines
{
    public const string BackendUrl = "http://localhost:5090";

    /// <summary>
    /// Un HttpClient con nome per ogni pipeline. I tempi sono "da laboratorio" (più corti dei
    /// default) e uguali per tutte, così il confronto è equo e gli effetti si vedono in pochi secondi.
    /// </summary>
    public static void AddLabPipelines(this IServiceCollection services)
    {
        // 1. Nessuna pipeline: HttpClient così com'è.
        var none = Client(services, PipelineKind.None);

        // 2. Solo retry: 3 tentativi in più, backoff esponenziale da 200 ms.
        var retryOnly = Client(services, PipelineKind.RetryOnly);
        retryOnly.AddResilienceHandler("retry", pipeline => pipeline.AddRetry(Retry()));

        // 3. Gli stessi retry, ma con un budget: al massimo il 10% delle richieste (novità .NET 11).
        var retryWithBudget = Client(services, PipelineKind.RetryWithBudget);
        retryWithBudget.AddResilienceHandler("retry-budget", pipeline =>
        {
            var retry = Retry();
            retry.RetryBudget = new HttpRetryBudgetOptions
            {
                RetryRatio = 0.1,
                SamplingDuration = TimeSpan.FromSeconds(10),
                MinimumThroughput = 10
            };
            pipeline.AddRetryWithBudget(retry);
        });

        // 4. La pipeline standard: rate limiter, timeout totale, retry, circuit breaker, timeout per tentativo.
        var standard = Client(services, PipelineKind.Standard);
        standard.AddStandardResilienceHandler().Configure(LabTimings);

        // 5. La pipeline standard con il retry budget.
        var standardWithBudget = Client(services, PipelineKind.StandardWithBudget);
        standardWithBudget.AddStandardResilienceHandler().UseBudgetedRetries().Configure(LabTimings);

        // Sotto ogni pipeline, il contatore delle chiamate che partono davvero verso il backend.
        services.AddTransient<AttemptCounter>();
        foreach (var client in new[] { none, retryOnly, retryWithBudget, standard, standardWithBudget })
            client.AddHttpMessageHandler<AttemptCounter>();

        // Gli eventi di resilienza (circuito aperto, budget esaurito...) finiscono nelle statistiche del lab.
        services.AddOptions<TelemetryOptions>().Configure<LabStats>(
            (options, stats) => options.TelemetryListeners.Add(new LabEvents(stats)));
    }

    public static string Label(PipelineKind kind) => kind switch
    {
        PipelineKind.None => "Nessuna",
        PipelineKind.RetryOnly => "Solo retry",
        PipelineKind.RetryWithBudget => "Solo retry + budget",
        PipelineKind.Standard => "Standard",
        PipelineKind.StandardWithBudget => "Standard + budget",
        _ => kind.ToString()
    };

    public static string Describe(PipelineKind kind) => kind switch
    {
        PipelineKind.None => "HttpClient senza protezioni: ogni errore del servizio arriva dritto all'utente.",
        PipelineKind.RetryOnly => "3 tentativi in più per ogni richiesta fallita (attese di circa 200, 400, 800 ms). Nessun limite, nessun timeout.",
        PipelineKind.RetryWithBudget => "Gli stessi 3 retry, ma in totale non possono superare il 10% delle richieste degli ultimi 10 secondi.",
        PipelineKind.Standard => "Rate limiter → timeout totale 5 s → retry ×3 → circuit breaker (50% di errori in 5 s, aperto per 5 s) → timeout per tentativo 1 s.",
        PipelineKind.StandardWithBudget => "La pipeline standard, con i retry limitati al 10% delle richieste.",
        _ => ""
    };

    private static IHttpClientBuilder Client(IServiceCollection services, PipelineKind kind) =>
        services.AddHttpClient(kind.ToString(), client => client.BaseAddress = new Uri(BackendUrl));

    private static HttpRetryStrategyOptions Retry() => new()
    {
        MaxRetryAttempts = 3,
        Delay = TimeSpan.FromMilliseconds(200),
        BackoffType = DelayBackoffType.Exponential,
        UseJitter = true
    };

    private static void LabTimings(HttpStandardResilienceOptions options)
    {
        options.Retry.MaxRetryAttempts = 3;
        options.Retry.Delay = TimeSpan.FromMilliseconds(200);

        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(1);
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(5);

        options.CircuitBreaker.FailureRatio = 0.5;
        options.CircuitBreaker.MinimumThroughput = 20;
        options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(5);
        options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(5);
    }
}

/// <summary>Quante chiamate ha fatto davvero una singola richiesta dell'utente.</summary>
public sealed class RequestInfo
{
    private static readonly AsyncLocal<RequestInfo?> Ambient = new();

    public int Attempts;

    public static RequestInfo? Current
    {
        get => Ambient.Value;
        set => Ambient.Value = value;
    }
}

/// <summary>Sta SOTTO la pipeline di resilienza: vede passare ogni singolo tentativo.</summary>
public sealed class AttemptCounter(LabStats stats) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        stats.RecordAttempt();
        if (RequestInfo.Current is { } info) Interlocked.Increment(ref info.Attempts);

        return base.SendAsync(request, cancellation);
    }
}

/// <summary>Riceve gli eventi delle pipeline: gli stessi che alimentano log e metriche di resilienza.</summary>
public sealed class LabEvents(LabStats stats) : TelemetryListener
{
    public override void Write<TResult, TArgs>(in TelemetryEventArguments<TResult, TArgs> args)
    {
        var pipeline = args.Source.PipelineName ?? "";

        switch (args.Event.EventName)
        {
            case "OnCircuitOpened": stats.RecordCircuit(pipeline, CircuitState.Open); break;
            case "OnCircuitHalfOpened": stats.RecordCircuit(pipeline, CircuitState.HalfOpen); break;
            case "OnCircuitClosed": stats.RecordCircuit(pipeline, CircuitState.Closed); break;
            case "OnRetryBudgetExhausted": stats.RecordBudgetExhausted(); break;
        }
    }
}
