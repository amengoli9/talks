// 02 - La pipeline standard, PERSONALIZZATA
// Stessi 5 strati, ma i valori li decidiamo noi con Configure().

using System.Diagnostics;
using Demo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Polly;

var builder = Host.CreateApplicationBuilder(args);
builder.AddDemoTelemetry("02-standard-customized");

builder.Services
    .AddHttpClient("flaky", client => client.BaseAddress = new Uri("http://localhost:5080"))
    .AddStandardResilienceHandler()
    .Configure(options =>
    {
        // Retry: un tentativo in più, attese corte e lineari (0,2 s - 0,4 s - 0,6 s ...)
        options.Retry.MaxRetryAttempts = 4;
        options.Retry.Delay = TimeSpan.FromMilliseconds(200);
        options.Retry.BackoffType = DelayBackoffType.Linear;
        options.Retry.DisableForUnsafeHttpMethods();      // POST, PUT, DELETE... non si ritentano

        // Timeout: un tentativo non può durare più di 1 s, la richiesta intera non più di 10 s
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(1);
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(10);

        // Circuit breaker: finestra più corta di quella di default (30 s)
        options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(5);
        options.CircuitBreaker.MinimumThroughput = 20;
        options.CircuitBreaker.FailureRatio = 0.5;
    });

using var host = builder.Build();
await host.StartAsync();
await FlakyApiCheck.EnsureRunningAsync();

var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("flaky");

await Scena("1. GET su un servizio che fallisce 4 volte: 4 retry bastano",
    () => client.GetAsync($"/flaky/{Guid.NewGuid():N}?failures=4"));

await Scena("2. POST sullo stesso servizio: non è sicuro ritentarla, quindi niente retry",
    () => client.PostAsync($"/flaky/{Guid.NewGuid():N}", content: null));

await Scena("3. GET su un servizio lento (3 s): ogni tentativo viene tagliato a 1 s",
    () => client.GetAsync("/slow?ms=3000"));

await host.StopAsync();

static async Task Scena(string title, Func<Task<HttpResponseMessage>> call)
{
    Console.ForegroundColor = ConsoleColor.Cyan;
    Console.WriteLine($"\n{title}");
    Console.ResetColor();

    using var activity = Telemetry.Source.StartActivity(title);
    var stopwatch = Stopwatch.StartNew();
    try
    {
        var response = await call();
        Console.WriteLine($"   Risposta: {(int)response.StatusCode} dopo {stopwatch.Elapsed.TotalSeconds:0.0} s");
    }
    catch (Exception exception)
    {
        Console.WriteLine($"   Eccezione: {exception.GetType().Name} dopo {stopwatch.Elapsed.TotalSeconds:0.0} s");
    }
}
