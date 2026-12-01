using System.Diagnostics;

namespace Lab.Backend;

public enum FaultMode { Healthy, TransientErrors, Slow, Down, Overloaded }

/// <summary>Il guasto in corso. Lo imposta la dashboard con PUT /control.</summary>
public record FaultSettings(
    FaultMode Mode = FaultMode.Healthy,
    double ErrorRate = 0.3,          // TransientErrors: frazione di risposte 500
    int LatencyMs = 2000,            // Slow: ritardo di ogni risposta
    int CapacityPerSecond = 100);    // Overloaded: richieste al secondo che il servizio regge

public record BackendStats(long Received, long Served, long Rejected);

/// <summary>Stato condiviso del backend: guasto in corso, capacità residua, contatori.</summary>
public sealed class FaultState
{
    // Rifiutare una richiesta non è gratis: costa metà di una richiesta servita.
    // È questo che rende il sovraccarico "appiccicoso": se arrivano abbastanza retry,
    // il servizio spende tutta la capacità a dire di no e non si riprende più.
    private const double RejectionCost = 0.5;

    private readonly Lock _gate = new();
    private FaultSettings _settings = new();
    private double _tokens = 100;
    private long _lastRefill = Stopwatch.GetTimestamp();
    private int _received, _served, _rejected;
    private long _totalReceived, _totalServed, _totalRejected;

    public FaultSettings Settings
    {
        get { lock (_gate) return _settings; }
        set
        {
            lock (_gate)
            {
                _settings = value;
                _tokens = value.CapacityPerSecond;   // si riparte con il secchiello pieno
                _lastRefill = Stopwatch.GetTimestamp();
            }
        }
    }

    /// <summary>Contatori dall'avvio: chi li legge fa la differenza tra due letture.</summary>
    public BackendStats Totals { get { lock (_gate) return new BackendStats(_totalReceived, _totalServed, _totalRejected); } }

    /// <summary>Modalità Overloaded: c'è capacità per servire questa richiesta?</summary>
    public bool TryTakeCapacity()
    {
        lock (_gate)
        {
            var capacity = _settings.CapacityPerSecond;
            var now = Stopwatch.GetTimestamp();
            _tokens = Math.Min(capacity, _tokens + Stopwatch.GetElapsedTime(_lastRefill, now).TotalSeconds * capacity);
            _lastRefill = now;

            if (_tokens >= 1)
            {
                _tokens -= 1;
                return true;
            }

            _tokens = Math.Max(-capacity, _tokens - RejectionCost);
            return false;
        }
    }

    public void Count(bool served)
    {
        lock (_gate)
        {
            _received++;
            _totalReceived++;
            if (served) { _served++; _totalServed++; } else { _rejected++; _totalRejected++; }
        }
    }

    /// <summary>Chiude il secondo corrente e ne restituisce i contatori (per la riga a console).</summary>
    public BackendStats CloseSecond()
    {
        lock (_gate)
        {
            var second = new BackendStats(_received, _served, _rejected);
            _received = _served = _rejected = 0;
            return second;
        }
    }
}
