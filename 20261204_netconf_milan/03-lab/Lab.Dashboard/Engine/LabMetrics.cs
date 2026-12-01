using System.Diagnostics.Metrics;
using Microsoft.Extensions.Diagnostics.Metrics;
// Esiste anche un TagName per i log: qui vogliamo quello delle metriche.
using TagNameAttribute = Microsoft.Extensions.Diagnostics.Metrics.TagNameAttribute;

namespace Lab.Dashboard.Engine;

/// <summary>
/// La metrica custom del laboratorio, scritta con il generatore di codice di
/// Microsoft.Extensions.Telemetry.Abstractions. Due novità di .NET 11:
///  - Description direttamente sull'attributo (sperimentale, EXTEXP0003);
///  - tag fortemente tipizzati anche bool e numerici, non più solo stringhe.
/// </summary>
internal static partial class LabMetrics
{
    public const string MeterName = "Lab";

    [Counter<long>(typeof(RequestTags),
        Name = "lab.requests",
        Unit = "{request}",
        Description = "Richieste degli utenti del laboratorio, per pipeline, guasto ed esito")]
    public static partial LabRequests CreateLabRequests(Meter meter);
}

internal struct RequestTags
{
    [TagName("lab.pipeline")]
    public string Pipeline { get; set; }

    [TagName("lab.fault")]
    public string Fault { get; set; }

    [TagName("lab.success")]
    public bool Success { get; set; }      // bool: prima di .NET 11 andava convertito in stringa

    [TagName("lab.attempts")]
    public int Attempts { get; set; }      // int: quante chiamate reali è costata la richiesta
}
