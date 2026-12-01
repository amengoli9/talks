// 01 - La pipeline STANDARD
// Una riga di codice e HttpClient diventa resiliente.

using System.Diagnostics;
using Demo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;

var builder = Host.CreateApplicationBuilder(args);
builder.AddDemoTelemetry("01-standard");

builder.Services
    .AddHttpClient("flaky", client => client.BaseAddress = new Uri("http://localhost:5080"))
    .AddStandardResilienceHandler();          // <-- tutta la resilienza è qui

using var host = builder.Build();
await host.StartAsync();
await FlakyApiCheck.EnsureRunningAsync();

// Cosa c'è dentro? Leggiamo i valori di default dalle opzioni registrate.
var options = host.Services.GetRequiredService<IOptionsMonitor<HttpStandardResilienceOptions>>().Get("flaky-standard");
Console.WriteLine("""

    La pipeline standard, dall'esterno verso l'interno:
    """);
Console.WriteLine($"  1. Rate limiter           max {options.RateLimiter.DefaultRateLimiterOptions.PermitLimit} richieste contemporanee");
Console.WriteLine($"  2. Timeout totale         {options.TotalRequestTimeout.Timeout.TotalSeconds} s per tutta la richiesta, retry compresi");
Console.WriteLine($"  3. Retry                  {options.Retry.MaxRetryAttempts} tentativi in più, backoff {options.Retry.BackoffType}, base {options.Retry.Delay.TotalSeconds} s, jitter: {options.Retry.UseJitter}");
Console.WriteLine($"  4. Circuit breaker        si apre con il {options.CircuitBreaker.FailureRatio:P0} di errori su almeno {options.CircuitBreaker.MinimumThroughput} richieste in {options.CircuitBreaker.SamplingDuration.TotalSeconds} s, resta aperto {options.CircuitBreaker.BreakDuration.TotalSeconds} s");
Console.WriteLine($"  5. Timeout per tentativo  {options.AttemptTimeout.Timeout.TotalSeconds} s per ogni singolo tentativo");
Console.WriteLine();

// Il servizio fallisce le prime 2 chiamate, poi risponde.
var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("flaky");
var stopwatch = Stopwatch.StartNew();

using (Telemetry.Source.StartActivity("ordina-piadina"))
{
    var response = await client.GetAsync($"/flaky/{Guid.NewGuid():N}");

    Console.WriteLine();
    Console.WriteLine($"Risposta: {(int)response.StatusCode} - {await response.Content.ReadAsStringAsync()}");
    Console.WriteLine($"Tempo totale: {stopwatch.Elapsed.TotalSeconds:0.0} s (dentro ci sono le attese del backoff)");
}

await host.StopAsync();
