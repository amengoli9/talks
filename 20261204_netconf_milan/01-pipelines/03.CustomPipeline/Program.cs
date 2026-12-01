// 03 - Una pipeline SU MISURA
// Con AddResilienceHandler scegliamo noi quali strati mettere, e in che ordine.

using System.Diagnostics;
using System.Net;
using Demo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.Fallback;

var builder = Host.CreateApplicationBuilder(args);
builder.AddDemoTelemetry("03-custom-pipeline");

builder.Services
    .AddHttpClient("flaky", client => client.BaseAddress = new Uri("http://localhost:5080"))
    .AddResilienceHandler("su-misura", pipeline =>
    {
        // L'ordine conta: il primo che aggiungo è lo strato più ESTERNO.

        // 1. Fallback: se tutto il resto fallisce, rispondo con qualcosa di utile
        pipeline.AddFallback(new FallbackStrategyOptions<HttpResponseMessage>
        {
            ShouldHandle = args => ValueTask.FromResult(HttpClientResiliencePredicates.IsTransient(args.Outcome)),
            FallbackAction = _ => Outcome.FromResultAsValueTask(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("risposta dalla cache: menù di ieri")
            })
        });

        // 2. Retry: 2 tentativi in più
        pipeline.AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = 2,
            Delay = TimeSpan.FromMilliseconds(300)
        });

        // 3. Timeout: lo strato più interno, vale per ogni singolo tentativo
        pipeline.AddTimeout(TimeSpan.FromSeconds(1));
    });

using var host = builder.Build();
await host.StartAsync();
await FlakyApiCheck.EnsureRunningAsync();

// Il servizio è giù e ci resta: 3 tentativi falliti, poi interviene il fallback.
var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("flaky");
var stopwatch = Stopwatch.StartNew();

using (Telemetry.Source.StartActivity("leggi-menu"))
{
    var response = await client.GetAsync("/down");

    Console.WriteLine();
    Console.WriteLine($"Risposta: {(int)response.StatusCode} - {await response.Content.ReadAsStringAsync()}");
    Console.WriteLine($"Tempo totale: {stopwatch.Elapsed.TotalSeconds:0.0} s");
}

await host.StopAsync();
