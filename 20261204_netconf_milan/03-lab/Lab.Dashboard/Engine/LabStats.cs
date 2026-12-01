namespace Lab.Dashboard.Engine;

public enum RequestOutcome
{
    Ok,         // l'utente ha avuto la sua risposta
    Failed,     // errore o timeout
    Rejected    // la pipeline ha detto di no senza chiamare il backend (circuito aperto, rate limiter)
}

public enum CircuitState { Closed, Open, HalfOpen }

/// <summary>Un secondo di laboratorio, visto dall'utente e dal backend.</summary>
public sealed record SecondPoint(
    long Second,
    int Started,            // richieste dell'utente partite
    int Ok,
    int Failed,
    int Rejected,
    int Attempts,           // chiamate reali partite verso il backend (retry compresi)
    int BudgetExhausted,    // retry negati dal retry budget
    double P50,
    double P95,
    int BackendServed,
    int BackendRejected);

/// <summary>I numeri del laboratorio: un secchio per ogni secondo, ultimi 60 secondi.</summary>
public sealed class LabStats
{
    public const int WindowSeconds = 60;

    private sealed class Bucket
    {
        public int Started, Ok, Failed, Rejected, Attempts, BudgetExhausted, BackendServed, BackendRejected;
        public readonly List<double> Latencies = [];
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<long, Bucket> _buckets = [];
    private readonly Dictionary<string, CircuitState> _circuits = [];

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public void RecordStarted() => Update(bucket => bucket.Started++);
    public void RecordAttempt() => Update(bucket => bucket.Attempts++);
    public void RecordBudgetExhausted() => Update(bucket => bucket.BudgetExhausted++);

    /// <summary>Cosa ha fatto il backend in un secondo preciso (lo dice lui, a secondo concluso).</summary>
    public void RecordBackend(long second, int served, int rejected) => Update(bucket =>
    {
        bucket.BackendServed += served;
        bucket.BackendRejected += rejected;
    }, second);

    /// <param name="latencyMs">null se la richiesta non è mai partita: non ha un'attesa da misurare.</param>
    public void RecordResult(RequestOutcome outcome, double? latencyMs) => Update(bucket =>
    {
        switch (outcome)
        {
            case RequestOutcome.Ok: bucket.Ok++; break;
            case RequestOutcome.Failed: bucket.Failed++; break;
            case RequestOutcome.Rejected: bucket.Rejected++; break;
        }
        if (latencyMs is { } latency) bucket.Latencies.Add(latency);
    });

    public void RecordCircuit(string pipelineName, CircuitState state)
    {
        lock (_gate) _circuits[pipelineName] = state;
    }

    /// <summary>Stato del circuit breaker della pipeline scelta; null se quella pipeline non ne ha uno.</summary>
    public CircuitState? GetCircuit(PipelineKind kind)
    {
        if (kind is not (PipelineKind.Standard or PipelineKind.StandardWithBudget)) return null;

        lock (_gate)
        {
            // Il nome della pipeline standard è "<nome del client>-standard".
            return _circuits.GetValueOrDefault($"{kind}-standard", CircuitState.Closed);
        }
    }

    /// <summary>Gli ultimi 60 secondi completi, dal più vecchio al più recente.</summary>
    public IReadOnlyList<SecondPoint> Snapshot()
    {
        lock (_gate)
        {
            // Un secondo entra nel grafico 300 ms dopo essere finito:
            // il tempo perché arrivino anche i numeri del backend.
            var now = DateTimeOffset.UtcNow.AddMilliseconds(-300).ToUnixTimeSeconds();
            var points = new List<SecondPoint>(WindowSeconds);

            for (var second = now - WindowSeconds; second < now; second++)
            {
                if (!_buckets.TryGetValue(second, out var b))
                {
                    points.Add(new SecondPoint(second, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
                    continue;
                }

                var sorted = b.Latencies.Order().ToArray();
                points.Add(new SecondPoint(second, b.Started, b.Ok, b.Failed, b.Rejected, b.Attempts, b.BudgetExhausted,
                    Percentile(sorted, 0.50), Percentile(sorted, 0.95), b.BackendServed, b.BackendRejected));
            }

            return points;
        }
    }

    public void Reset()
    {
        lock (_gate) _buckets.Clear();
    }

    private void Update(Action<Bucket> change, long? second = null)
    {
        lock (_gate)
        {
            var now = Now;
            var key = second ?? now;
            if (!_buckets.TryGetValue(key, out var bucket))
            {
                _buckets[key] = bucket = new Bucket();

                // Buttiamo via i secondi usciti dalla finestra.
                foreach (var old in _buckets.Keys.Where(item => item < now - WindowSeconds - 5).ToArray())
                    _buckets.Remove(old);
            }

            change(bucket);
        }
    }

    private static double Percentile(double[] sorted, double percentile) =>
        sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * percentile))];
}
