// 04 - Resilienza SENZA HttpClient
// Microsoft.Extensions.Resilience protegge qualsiasi codice: una query, una coda, un file.

using Demo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Polly;
using Polly.Registry;
using Polly.Retry;

var builder = Host.CreateApplicationBuilder(args);
builder.AddDemoTelemetry("04-non-http");

// La pipeline ha un nome ("magazzino") e vive nel container delle dipendenze.
builder.Services.AddResiliencePipeline("magazzino", pipeline =>
{
    pipeline.AddRetry(new RetryStrategyOptions
    {
        ShouldHandle = new PredicateBuilder().Handle<TimeoutException>(),   // ritento solo questo errore
        MaxRetryAttempts = 3,
        Delay = TimeSpan.FromMilliseconds(200)
    });

    pipeline.AddTimeout(TimeSpan.FromSeconds(2));
});

using var host = builder.Build();
await host.StartAsync();

// La chiedo per nome e ci eseguo dentro il mio codice.
var pipeline = host.Services.GetRequiredService<ResiliencePipelineProvider<string>>().GetPipeline("magazzino");
var database = new FakeDatabase();

Console.WriteLine("\nQuante piadine ci sono in magazzino?");

using (Telemetry.Source.StartActivity("conta-piadine"))
{
    var piadine = await pipeline.ExecuteAsync(async cancellation => await database.CountPiadineAsync(cancellation));

    Console.WriteLine($"Risposta: {piadine} piadine");
}

await host.StopAsync();

// Un "database" che va in timeout le prime 2 volte.
class FakeDatabase
{
    private int _calls;

    public async Task<int> CountPiadineAsync(CancellationToken cancellation)
    {
        await Task.Delay(100, cancellation);
        if (++_calls <= 2) throw new TimeoutException("il database non risponde");
        return 42;
    }
}
