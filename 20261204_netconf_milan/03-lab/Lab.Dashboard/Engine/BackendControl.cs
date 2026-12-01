using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lab.Dashboard.Engine;

// Stessi tipi di Lab.Backend (copiati di proposito: i due progetti non condividono codice).
public enum FaultMode { Healthy, TransientErrors, Slow, Down, Overloaded }

public record FaultSettings(
    FaultMode Mode = FaultMode.Healthy,
    double ErrorRate = 0.3,
    int LatencyMs = 2000,
    int CapacityPerSecond = 100);

public record BackendStats(long Received, long Served, long Rejected);

/// <summary>
/// La leva "guasto": dice al backend cosa simulare e legge quante richieste ha servito.
/// Usa un HttpClient SENZA resilienza: è il canale di controllo, non il traffico della demo.
/// </summary>
public sealed class BackendControl(IHttpClientFactory factory, LabStats stats) : BackgroundService
{
    public const string ClientName = "backend-control";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private BackendStats? _previous;

    public FaultSettings Settings { get; private set; } = new();
    public bool BackendReachable { get; private set; }

    public async Task ApplyAsync(FaultSettings settings)
    {
        Settings = settings;
        try
        {
            using var response = await factory.CreateClient(ClientName).PutAsJsonAsync("/control", settings, Json);
            BackendReachable = response.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            BackendReachable = false;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            // Una lettura al secondo, subito dopo lo scoccare del secondo: così la differenza
            // tra due letture è esattamente ciò che il backend ha fatto nel secondo appena finito.
            var now = DateTimeOffset.UtcNow;
            await Task.Delay(1000 - now.Millisecond + 50, stopping);
            var finishedSecond = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1;

            try
            {
                var totals = await factory.CreateClient(ClientName).GetFromJsonAsync<BackendStats>("/stats", Json, stopping);

                // Se il backend è appena (ri)partito gli rimandiamo il guasto scelto in dashboard.
                if (!BackendReachable || totals!.Received < (_previous?.Received ?? 0))
                {
                    _previous = null;
                    await ApplyAsync(Settings);
                }

                if (_previous is not null)
                    stats.RecordBackend(finishedSecond, (int)(totals!.Served - _previous.Served), (int)(totals.Rejected - _previous.Rejected));

                _previous = totals;
                BackendReachable = true;
            }
            catch (Exception) when (!stopping.IsCancellationRequested)
            {
                BackendReachable = false;
            }
        }
    }
}
