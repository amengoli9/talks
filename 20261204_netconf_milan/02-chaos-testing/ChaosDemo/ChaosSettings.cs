namespace ChaosDemo;

/// <summary>Quanto chaos iniettare. Si legge dalla sezione "Chaos" della configurazione.</summary>
public sealed class ChaosSettings
{
    /// <summary>L'interruttore generale: spento, il chaos non tocca nessuna chiamata.</summary>
    public bool Enabled { get; set; }

    /// <summary>Frazione di chiamate rallentate.</summary>
    public double LatencyRate { get; set; } = 0.10;

    /// <summary>Di quanto vengono rallentate.</summary>
    public TimeSpan Latency { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Frazione di chiamate che lanciano un'eccezione (connessione caduta).</summary>
    public double FaultRate { get; set; } = 0.05;

    /// <summary>Frazione di chiamate che ricevono una risposta 500 finta.</summary>
    public double OutcomeRate { get; set; } = 0.10;
}

/// <summary>Quanti guasti ha iniettato il chaos.</summary>
public sealed class ChaosCounters
{
    private int _latencies, _faults, _outcomes;

    public int Latencies => _latencies;
    public int Faults => _faults;
    public int Outcomes => _outcomes;

    public void CountLatency() => Interlocked.Increment(ref _latencies);
    public void CountFault() => Interlocked.Increment(ref _faults);
    public void CountOutcome() => Interlocked.Increment(ref _outcomes);
}
