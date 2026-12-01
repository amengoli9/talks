// CHAOS ENGINEERING
// Come faccio a sapere che la mia resilienza funziona, prima che il servizio si rompa davvero?
// Lo rompo io, apposta e in modo controllato: il chaos inietta ritardi, eccezioni ed errori.
//
//   dotnet run                             -> chaos spento
//   dotnet run -- --Chaos:Enabled=true     -> chaos acceso

using System.Diagnostics;
using System.Net;
using ChaosDemo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

var builder = Host.CreateApplicationBuilder(args);
builder.AddDemoTelemetry("chaos-demo");
Telemetry.ShowEventsOnConsole = false;   // 50 richieste: stampiamo un simbolo per ognuna e un riepilogo

builder.Services.Configure<ChaosSettings>(builder.Configuration.GetSection("Chaos"));

builder.Services
    .AddCatalogClient()                                                  // pipeline standard + chaos: vedi CatalogClient.cs
    .ConfigurePrimaryHttpMessageHandler(() => new HealthyService());     // il servizio vero sta benissimo

using var host = builder.Build();
await host.StartAsync();

var chaos = host.Services.GetRequiredService<IOptions<ChaosSettings>>().Value;
var counters = host.Services.GetRequiredService<ChaosCounters>();
var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient(CatalogClient.Name);

Console.WriteLine(chaos.Enabled
    ? $"\nChaos ACCESO: {chaos.LatencyRate:P0} di chiamate lente, {chaos.FaultRate:P0} di eccezioni, {chaos.OutcomeRate:P0} di risposte 500."
    : "\nChaos spento. Per accenderlo: dotnet run -- --Chaos:Enabled=true");
Console.WriteLine("Mando 50 richieste al catalogo (. = riuscita, X = fallita):\n");

var succeeded = 0;
var stopwatch = Stopwatch.StartNew();

for (var i = 0; i < 50; i++)
{
    using var activity = Telemetry.Source.StartActivity("leggi-catalogo");
    try
    {
        using var response = await client.GetAsync("/products");
        if (response.IsSuccessStatusCode) succeeded++;
        Console.Write(response.IsSuccessStatusCode ? "." : "X");
    }
    catch (Exception)
    {
        Console.Write("X");
    }
}

Console.WriteLine($"""


    Guasti iniettati dal chaos:   {counters.Latencies} ritardi, {counters.Faults} eccezioni, {counters.Outcomes} risposte 500
    Chiamate arrivate al servizio: {HealthyService.Calls}
    Richieste riuscite per l'utente: {succeeded} su 50, in {stopwatch.Elapsed.TotalSeconds:0.0} s
    """);

await host.StopAsync();

// Il servizio a valle: risponde sempre bene. I guasti li mette solo il chaos.
class HealthyService : HttpMessageHandler
{
    private static int _calls;
    public static int Calls => _calls;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        Interlocked.Increment(ref _calls);
        await Task.Delay(10, cancellation);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[ \"piadina\", \"crescione\" ]") };
    }
}
