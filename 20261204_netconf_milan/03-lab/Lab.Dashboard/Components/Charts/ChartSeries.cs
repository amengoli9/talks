using System.Globalization;
using Lab.Dashboard.Engine;

namespace Lab.Dashboard.Components.Charts;

/// <summary>Una serie di un grafico: nome, colore (variabile CSS) e come leggerne il valore da un secondo.</summary>
public sealed record ChartSeries(string Label, string Color, Func<SecondPoint, double> Value);

/// <summary>Geometria e formattazione comuni ai grafici SVG del lab.</summary>
internal static class ChartMath
{
    public const int Width = 640, Height = 230;
    public const int Left = 52, Right = 10, Top = 10, Bottom = 24;
    public const int PlotWidth = Width - Left - Right;
    public const int PlotHeight = Height - Top - Bottom;

    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");

    /// <summary>Arrotonda il massimo dell'asse a un numero "pulito": 1, 2 o 5 per una potenza di dieci.</summary>
    public static double NiceMax(double max)
    {
        if (max <= 0) return 10;

        var power = Math.Pow(10, Math.Floor(Math.Log10(max)));
        var scaled = max / power;
        return (scaled <= 1 ? 1 : scaled <= 2 ? 2 : scaled <= 5 ? 5 : 10) * power;
    }

    public static double Y(double value, double max) => Top + PlotHeight - Math.Min(value, max) / max * PlotHeight;

    /// <summary>Coordinate SVG: sempre con il punto decimale, qualunque sia la lingua del server.</summary>
    public static string Px(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>Numeri da leggere: in italiano, con il punto delle migliaia.</summary>
    public static string Number(double value) => value.ToString("N0", Italian);

    public static string Ago(int index, int count) => index == count - 1 ? "ultimo secondo" : $"{count - 1 - index} s fa";
}
