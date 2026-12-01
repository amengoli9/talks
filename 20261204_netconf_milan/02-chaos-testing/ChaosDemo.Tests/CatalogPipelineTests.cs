using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace ChaosDemo.Tests;

/// <summary>
/// Test della pipeline di resilienza del catalogo.
/// Usano la STESSA registrazione del programma (AddCatalogClient): cambia solo il servizio a valle.
/// </summary>
public class CatalogPipelineTests
{
    [Fact]
    public async Task Retry_assorbe_due_errori_transitori()
    {
        var service = StubHandler.Returning(HttpStatusCode.InternalServerError, HttpStatusCode.InternalServerError, HttpStatusCode.OK);
        var client = CreateClient(service, tune: FastRetries);

        var response = await client.GetAsync("/products");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, service.Calls);
    }

    [Fact]
    public async Task Timeout_per_tentativo_taglia_il_servizio_lento()
    {
        var service = StubHandler.Slow(TimeSpan.FromSeconds(5));
        var client = CreateClient(service, tune: options =>
        {
            FastRetries(options);
            options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(100);
        });

        await Assert.ThrowsAsync<TimeoutRejectedException>(() => client.GetAsync("/products"));

        Assert.Equal(4, service.Calls);   // il primo tentativo + 3 retry, ognuno tagliato a 100 ms
    }

    [Fact]
    public async Task Circuit_breaker_aperto_non_chiama_piu_il_servizio()
    {
        var service = StubHandler.Returning(HttpStatusCode.InternalServerError);
        var client = CreateClient(service, tune: options =>
        {
            FastRetries(options);
            options.CircuitBreaker.MinimumThroughput = 2;
            options.CircuitBreaker.FailureRatio = 0.5;
        });

        // Bastano pochi errori per far scattare il circuito.
        await Assert.ThrowsAsync<BrokenCircuitException>(() => client.GetAsync("/products"));
        var callsWhenOpened = service.Calls;

        // Da qui in poi le richieste falliscono subito, senza disturbare il servizio.
        await Assert.ThrowsAsync<BrokenCircuitException>(() => client.GetAsync("/products"));
        Assert.Equal(callsWhenOpened, service.Calls);
    }

    [Fact]
    public async Task Chaos_spento_non_inietta_nulla()
    {
        var service = StubHandler.Returning(HttpStatusCode.OK);
        var client = CreateClient(service, chaos =>
        {
            chaos.Enabled = false;
            chaos.LatencyRate = chaos.FaultRate = chaos.OutcomeRate = 1;
        });

        var response = await client.GetAsync("/products");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, service.Calls);
    }

    [Fact]
    public async Task Chaos_al_cento_per_cento_non_raggiunge_il_servizio()
    {
        var service = StubHandler.Returning(HttpStatusCode.OK);
        var client = CreateClient(service, chaos =>
        {
            chaos.Enabled = true;
            chaos.OutcomeRate = 1;          // ogni chiamata riceve una risposta 500 finta
            chaos.LatencyRate = chaos.FaultRate = 0;
        }, FastRetries);

        var response = await client.GetAsync("/products");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);   // i retry non bastano: l'utente vede l'errore
        Assert.Equal(0, service.Calls);                                          // e il servizio vero non è mai stato chiamato
    }

    // Retry quasi immediati: i test non devono aspettare i tempi di produzione.
    private static void FastRetries(HttpStandardResilienceOptions options)
    {
        options.Retry.Delay = TimeSpan.FromMilliseconds(10);
        options.Retry.BackoffType = DelayBackoffType.Constant;
        options.Retry.UseJitter = false;
    }

    private static HttpClient CreateClient(
        StubHandler service,
        Action<ChaosSettings>? chaos = null,
        Action<HttpStandardResilienceOptions>? tune = null)
    {
        var services = new ServiceCollection();

        services
            .AddCatalogClient(tune)
            .ConfigurePrimaryHttpMessageHandler(() => service);

        if (chaos is not null) services.Configure(chaos);

        return services.BuildServiceProvider()
            .GetRequiredService<IHttpClientFactory>()
            .CreateClient(CatalogClient.Name);
    }
}
