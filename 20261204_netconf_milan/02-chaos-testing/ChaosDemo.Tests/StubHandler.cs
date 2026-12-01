using System.Net;

namespace ChaosDemo.Tests;

/// <summary>
/// Il servizio finto dei test: prende il posto della rete, risponde come gli diciamo noi
/// e conta quante chiamate gli sono arrivate davvero.
/// </summary>
public sealed class StubHandler(Func<int, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    private int _calls;

    /// <summary>Quante chiamate hanno attraversato tutta la pipeline e raggiunto il servizio.</summary>
    public int Calls => _calls;

    /// <summary>Risponde con questi codici, uno per chiamata; finita la lista ripete l'ultimo.</summary>
    public static StubHandler Returning(params HttpStatusCode[] statuses) =>
        new((call, _) => Task.FromResult(new HttpResponseMessage(statuses[Math.Min(call, statuses.Length) - 1])));

    /// <summary>Un servizio lento: risponde dopo il ritardo indicato, se nessuno annulla prima.</summary>
    public static StubHandler Slow(TimeSpan delay) =>
        new(async (_, cancellation) =>
        {
            await Task.Delay(delay, cancellation);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) =>
        respond(Interlocked.Increment(ref _calls), cancellation);
}
