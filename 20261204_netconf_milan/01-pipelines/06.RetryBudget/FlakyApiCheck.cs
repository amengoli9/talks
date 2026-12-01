// Controllo di cortesia: identico in tutti gli esempi.
// Se FlakyApi non è avviata lo diciamo subito, invece di lasciar ritentare la pipeline.

namespace Demo;

public static class FlakyApiCheck
{
    public const string BaseUrl = "http://localhost:5080";

    public static async Task EnsureRunningAsync()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };

        // Cinque secondi di pazienza: con i profili di lancio API ed esempio partono insieme.
        var waiting = System.Diagnostics.Stopwatch.StartNew();
        while (waiting.Elapsed < TimeSpan.FromSeconds(5))
        {
            try
            {
                (await client.GetAsync($"{BaseUrl}/ok")).EnsureSuccessStatusCode();
                return;
            }
            catch (Exception)
            {
                await Task.Delay(250);
            }
        }

        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"FlakyApi non risponde su {BaseUrl}: avviala prima (dotnet run --project FlakyApi).");
        Console.ResetColor();
        Environment.Exit(1);
    }
}
