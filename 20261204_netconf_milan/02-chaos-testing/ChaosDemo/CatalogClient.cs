using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Simmy;
using Polly.Simmy.Fault;
using Polly.Simmy.Latency;
using Polly.Simmy.Outcomes;

namespace ChaosDemo;

public static class CatalogClient
{
    public const string Name = "catalog";

    /// <summary>
    /// Il client del catalogo. Chi chiama decide il primary handler:
    /// il programma ne mette uno sempre sano, i test uno finto.
    /// </summary>
    public static IHttpClientBuilder AddCatalogClient(
        this IServiceCollection services,
        Action<HttpStandardResilienceOptions>? tune = null)
    {
        services.AddOptions<ChaosSettings>();
        services.TryAddSingleton<ChaosCounters>();

        var client = services.AddHttpClient(Name, client => client.BaseAddress = new Uri("http://catalog.local"));

        // 1. LA RESILIENZA: la pipeline standard, con tempi corti per la demo.
        client.AddStandardResilienceHandler(options =>
        {
            options.Retry.Delay = TimeSpan.FromMilliseconds(100);
            options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(500);
            tune?.Invoke(options);
        });

        // 2. IL CHAOS: aggiunto DOPO, quindi più interno. Sta tra la resilienza e il servizio,
        //    proprio dove nella realtà nascono i guasti.
        client.AddResilienceHandler("chaos", (pipeline, context) =>
        {
            var settings = context.ServiceProvider.GetRequiredService<IOptionsMonitor<ChaosSettings>>();
            var counters = context.ServiceProvider.GetRequiredService<ChaosCounters>();

            // Interruttore e percentuali si rileggono a ogni chiamata:
            // il chaos si accende e si spegne senza riavviare l'applicazione.
            ValueTask<bool> Enabled(EnabledGeneratorArguments _) => new(settings.CurrentValue.Enabled);

            pipeline
                // Ritardo: la chiamata parte, ma dopo un'attesa
                .AddChaosLatency(new ChaosLatencyStrategyOptions
                {
                    EnabledGenerator = Enabled,
                    InjectionRateGenerator = _ => new(settings.CurrentValue.LatencyRate),
                    // Lo contiamo qui, quando il ritardo viene deciso: OnLatencyInjected scatta solo
                    // a ritardo concluso, e il timeout per tentativo di solito lo taglia prima.
                    LatencyGenerator = _ => { counters.CountLatency(); return new(settings.CurrentValue.Latency); }
                })
                // Eccezione: come una connessione che cade
                .AddChaosFault(new ChaosFaultStrategyOptions
                {
                    EnabledGenerator = Enabled,
                    InjectionRateGenerator = _ => new(settings.CurrentValue.FaultRate),
                    FaultGenerator = new FaultGenerator().AddException(() => new HttpRequestException("chaos: connessione caduta")),
                    OnFaultInjected = _ => { counters.CountFault(); return default; }
                })
                // Risposta finta: un 500 che il servizio non ha mai dato
                .AddChaosOutcome(new ChaosOutcomeStrategyOptions<HttpResponseMessage>
                {
                    EnabledGenerator = Enabled,
                    InjectionRateGenerator = _ => new(settings.CurrentValue.OutcomeRate),
                    OutcomeGenerator = new OutcomeGenerator<HttpResponseMessage>()
                        .AddResult(() => new HttpResponseMessage(HttpStatusCode.InternalServerError)),
                    OnOutcomeInjected = _ => { counters.CountOutcome(); return default; }
                });
        });

        return client;
    }
}
