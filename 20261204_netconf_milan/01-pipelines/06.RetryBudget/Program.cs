// 06 - RETRY BUDGET (novità .NET 11, API sperimentale)
// I retry aiutano con un errore ogni tanto. Ma se il servizio è giù, ogni richiesta
// diventa 4 chiamate: moltiplichiamo il carico proprio su chi è già in difficoltà.
// Il budget dice: "i retry possono essere al massimo il 10% delle richieste".

using Demo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Polly;

var builder = Host.CreateApplicationBuilder(args);
builder.AddDemoTelemetry("06-retry-budget");
Telemetry.ShowEventsOnConsole = false;   // qui i tentativi sono centinaia: li contiamo invece di stamparli

int attemptsWithoutBudget = 0, attemptsWithBudget = 0;

// A. Solo retry, senza budget
var withoutBudget = builder.Services
    .AddHttpClient("senza-budget", client => client.BaseAddress = new Uri("http://localhost:5080"));

withoutBudget.AddResilienceHandler("solo-retry", pipeline =>
{
    pipeline.AddRetry(new HttpRetryStrategyOptions
    {
        MaxRetryAttempts = 3,
        Delay = TimeSpan.FromMilliseconds(50)
    });
});

// B. Gli stessi retry, ma con un budget
var withBudget = builder.Services
    .AddHttpClient("con-budget", client => client.BaseAddress = new Uri("http://localhost:5080"));

withBudget.AddResilienceHandler("retry-con-budget", pipeline =>
{
    pipeline.AddRetryWithBudget(new HttpRetryStrategyOptions
    {
        MaxRetryAttempts = 3,
        Delay = TimeSpan.FromMilliseconds(50),
        RetryBudget = new HttpRetryBudgetOptions
        {
            RetryRatio = 0.1,                               // retry <= 10% delle richieste...
            SamplingDuration = TimeSpan.FromSeconds(10),    // ...misurate sugli ultimi 10 secondi
            MinimumThroughput = 10                          // sotto le 10 richieste il budget non si applica
        }
    });
});

// Sotto ogni pipeline, un contatore delle chiamate che partono davvero verso il servizio.
withoutBudget.AddHttpMessageHandler(() => new AttemptCounter(() => Interlocked.Increment(ref attemptsWithoutBudget)));
withBudget.AddHttpMessageHandler(() => new AttemptCounter(() => Interlocked.Increment(ref attemptsWithBudget)));

// C. E sulla pipeline standard? Una riga.
builder.Services
    .AddHttpClient("standard-con-budget", client => client.BaseAddress = new Uri("http://localhost:5080"))
    .AddStandardResilienceHandler()
    .UseBudgetedRetries();

using var host = builder.Build();
await host.StartAsync();
await FlakyApiCheck.EnsureRunningAsync();

var factory = host.Services.GetRequiredService<IHttpClientFactory>();

Console.WriteLine("\nIl servizio è giù. Mando 200 richieste, 20 alla volta.\n");

await Burst("senza-budget");
Report("A. Solo retry        ", attemptsWithoutBudget);

await Burst("con-budget");
Report("B. Retry con budget  ", attemptsWithBudget);

Console.WriteLine("\nI retry negati sono l'evento OnRetryBudgetExhausted della metrica resilience.polly.strategy.events.");

await host.StopAsync();

async Task Burst(string clientName)
{
    using var activity = Telemetry.Source.StartActivity($"raffica-{clientName}");
    var client = factory.CreateClient(clientName);

    await Parallel.ForEachAsync(Enumerable.Range(0, 200), new ParallelOptions { MaxDegreeOfParallelism = 20 },
        async (_, cancellation) => await client.GetAsync("/down", cancellation));
}

static void Report(string name, int attempts) =>
    Console.WriteLine($"{name} 200 richieste -> {attempts,4} chiamate reali al servizio (x{attempts / 200.0:0.0})");

class AttemptCounter(Action onAttempt) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        onAttempt();
        return base.SendAsync(request, cancellation);
    }
}
