// 05 - HEDGING
// Se la prima risposta tarda, non aspetto: mando la stessa richiesta a un altro
// indirizzo e tengo la prima risposta che arriva.

using System.Diagnostics;
using Demo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;

var builder = Host.CreateApplicationBuilder(args);
builder.AddDemoTelemetry("05-hedging");

builder.Services
    .AddHttpClient("flaky", client => client.BaseAddress = new Uri("http://localhost:5080"))
    .AddStandardHedgingHandler(routing => routing.ConfigureOrderedGroups(options =>
    {
        // Due indirizzi dello stesso servizio, in ordine di preferenza
        options.Groups.Add(new UriEndpointGroup { Endpoints = [new WeightedUriEndpoint { Uri = new Uri("http://localhost:5080") }] });
        options.Groups.Add(new UriEndpointGroup { Endpoints = [new WeightedUriEndpoint { Uri = new Uri("http://localhost:5081") }] });
    }))
    .Configure(options =>
    {
        // Dopo mezzo secondo senza risposta parte la richiesta "di riserva" (default: 2 s)
        options.Hedging.Delay = TimeSpan.FromMilliseconds(500);
    });

using var host = builder.Build();
await host.StartAsync();
await FlakyApiCheck.EnsureRunningAsync();

// /hedge è lento (3 s) sulla porta 5080 e immediato sulla 5081.
var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("flaky");
var stopwatch = Stopwatch.StartNew();

using (Telemetry.Source.StartActivity("ordina-piadina"))
{
    var response = await client.GetAsync("/hedge");

    Console.WriteLine();
    Console.WriteLine($"Risposta: {(int)response.StatusCode} - {await response.Content.ReadAsStringAsync()}");
    Console.WriteLine($"Tempo totale: {stopwatch.Elapsed.TotalSeconds:0.0} s (senza hedging sarebbero stati 3 s)");
}

await host.StopAsync();
