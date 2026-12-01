# Microsoft.Extensions.Resilience — materiale demo

.NET Conf Milano, 4 dicembre 2026. Tutto è in .NET 11 e gira in locale, senza rete esterna.

| Cartella | Cosa contiene | Come si avvia |
|---|---|---|
| [`04-html/`](04-html/index.html) | Pagine animate sulla pipeline standard | doppio clic su `index.html` |
| [`01-pipelines/`](01-pipelines/) | `FlakyApi` + 6 esempi, uno per tipo di pipeline | profili di lancio, oppure `dotnet run` |
| [`03-lab/`](03-lab/) | Laboratorio: dashboard Blazor + backend fragile | profilo di lancio, oppure due `dotnet run` |
| [`02-chaos-testing/`](02-chaos-testing/) | Chaos engineering e test delle pipeline | `dotnet run`, `dotnet test` |

## Prerequisiti

- .NET SDK 11.0.100 o successivo.
- Facoltativo: Docker, per la dashboard Aspire che riceve la telemetria OTLP.

```powershell
docker run --rm -it -p 18888:18888 -p 4317:18889 -e DOTNET_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true mcr.microsoft.com/dotnet/aspire-dashboard:latest
```

La dashboard è su http://localhost:18888. Tutti i progetti esportano verso `http://localhost:4317`
(si cambia con la variabile `OTEL_EXPORTER_OTLP_ENDPOINT`). **Senza dashboard le demo funzionano lo
stesso**: l'export fallisce in silenzio e la chiusura dei programmi resta rapida.

## Vincoli rispettati

- Nessun `PackageReference` a pacchetti Polly: arriva solo come dipendenza transitiva (versione 8.4.2)
  di `Microsoft.Extensions.Http.Resilience` 11.0.1. Gli `using Polly...` sono inevitabili.
- API sperimentali di .NET 11, soppresse con `<NoWarn>` solo dove servono:
  `EXTEXP0001` (retry budget) in `06.RetryBudget` e `Lab.Dashboard`; `EXTEXP0003` (`Description`
  sugli attributi delle metriche) in `Lab.Dashboard`.

## 1. Le pagine HTML (`04-html`)

Un file per pagina, senza dipendenze esterne. Seguono il tema chiaro o scuro del sistema.

- **Anatomia**: i cinque strati della pipeline standard. Clic su uno strato, oppure `←` `→`, `1`–`5`, `Esc`.
- **Simulatore**: una richiesta seguita passo per passo in cinque scenari. `←` `→` per i passi,
  `Spazio` per l'avanzamento automatico, `1`–`5` per lo scenario.

I valori mostrati sono i default della 11.0.1, gli stessi che stampa l'esempio `01.Standard`.

## 2. Gli esempi (`01-pipelines`)

Ogni esempio è una console con tre file: `Program.cs` è quello da proiettare; `Telemetry.cs` e
`FlakyApiCheck.cs` sono copie identiche in ogni progetto (la duplicazione è voluta).

Gli esempi chiamano **`FlakyApi`**, un servizio reale su `http://localhost:5080` (e `5081`):

| Endpoint | Comportamento |
|---|---|
| `/ok` | sempre 200 |
| `/flaky/{id}?failures=2` | fallisce le prime N chiamate per quell'`id`, poi risponde |
| `/slow?ms=3000` | risponde dopo il ritardo indicato |
| `/down` | sempre 503 |
| `/hedge` | lento (3 s) sulla porta 5080, immediato sulla 5081 |

**Da Visual Studio**: `ResiliencePipelines.slnx` ha un profilo di lancio per esempio (`FlakyApi` + esempio).

**Da riga di comando**, due terminali:

```powershell
dotnet run --project 01-pipelines/FlakyApi
```

```powershell
dotnet run --project 01-pipelines/01.Standard
```

| Esempio | Idea | Cosa far notare |
|---|---|---|
| `01.Standard` | `AddStandardResilienceHandler()` | Una riga. Il servizio fallisce 2 volte, la chiamata riesce. I 5 strati con i default veri; l'attesa è il backoff (circa 2 s, poi circa 4 s: c'è il jitter) |
| `02.StandardCustomized` | `.Configure(options => ...)` | Tre scene: 4 retry rapidi; una POST che non viene ritentata; un servizio lento tagliato a 1 s per tentativo |
| `03.CustomPipeline` | `AddResilienceHandler` | Fallback → retry → timeout scelti a mano. Il servizio è giù, l'utente riceve la risposta di riserva |
| `04.NonHttp` | `AddResiliencePipeline` | Niente `HttpClient`: la pipeline protegge una finta query. Non usa `FlakyApi` |
| `05.Hedging` | `AddStandardHedgingHandler` | Risposta in 0,5 s invece di 3: sulla console dell'API si vede la chiamata alla 5080 annullata |
| `06.RetryBudget` | `AddRetryWithBudget` | 200 richieste a un servizio giù: **800 chiamate senza budget, circa 220 con il budget** |

Su ogni console compare una riga per evento di resilienza (`[Standard-Retry] tentativo 1 -> 500`).
Sono gli stessi eventi che alimentano log e metriche; i log completi vanno via OTLP.

Nella dashboard Aspire:
- **Traces**: ogni chiamata logica è un trace, con uno span HTTP per tentativo.
- **Metrics**, meter `Polly`: `resilience.polly.strategy.events` con `event.name` (`OnRetry`,
  `OnTimeout`, `OnHedging`, `OnFallback`, `OnRetryBudgetExhausted`...) e la dimensione `error.type`
  aggiunta da `AddResilienceEnricher()`.

## 3. Il laboratorio (`03-lab`)

**Da Visual Studio**: profilo "Laboratorio: backend + dashboard" di `ResilienceLab.slnx`.

**Da riga di comando**, due terminali, poi http://localhost:5091:

```powershell
dotnet run --project 03-lab/Lab.Backend
```

```powershell
dotnet run --project 03-lab/Lab.Dashboard
```

Due leve: la **pipeline** (nessuna, solo retry, solo retry + budget, standard, standard + budget) e
il **guasto** del backend (sano, errori transitori, lento, giù, sovraccarico). I tempi delle pipeline
sono accorciati rispetto ai default per vedere gli effetti in pochi secondi: retry ×3 da 200 ms,
timeout per tentativo 1 s, totale 5 s, circuit breaker al 50% di errori su 20 richieste in 5 s.

Scaletta consigliata (parti da 80 richieste al secondo, premi "Avvia il traffico"):

| # | Guasto | Pipeline | Cosa succede |
|---|---|---|---|
| 1 | Errori transitori | Nessuna → Solo retry | Le richieste fallite spariscono; le chiamate per richiesta salgono a circa ×1,4 |
| 2 | Lento | Nessuna → Standard | Senza timeout l'utente aspetta quanto il servizio; con la standard il circuito si apre e si fallisce subito |
| 3 | Giù | Solo retry → Solo retry + budget → Standard | ×4 chiamate al backend; il budget le riporta a ×1,1; con la standard il circuito si apre e le azzera |
| 4 | Sovraccarico | Solo retry, poi "Picco di traffico" | Finito il picco **il backend resta giù**: lo tengono giù i retry. Passa a "Solo retry + budget" e si riprende in pochi secondi |

Tra uno scenario e l'altro riporta il guasto su **Sano** per qualche secondo. Il circuit breaker
della pipeline standard conserva il suo stato anche quando usi un'altra pipeline: se lo lasci aperto
allo scenario 2, allo scenario 3 lo ritrovi già aperto e la platea non lo vede scattare. Con il backend
sano e la pipeline standard selezionata si richiude da solo in circa 5 secondi (ed è un bel momento
da mostrare: semiaperto, poi chiuso). "Azzera i grafici" pulisce solo lo storico.

Nello scenario 1 prova anche "Solo retry + budget" al 30% di errori: il budget lascia ritentare solo
il 10% delle richieste, quindi una parte degli errori torna all'utente. Il budget è una protezione
per il servizio, non per l'utente.

Taratura dello scenario 4: capacità del backend 100 richieste al secondo, una richiesta rifiutata
costa metà di una servita, il picco triplica il traffico per 10 secondi. Con questi valori il guasto
è "appiccicoso" solo sopra le 50 richieste al secondo: tieni lo slider a 80.

Il lab è anche l'esempio completo di telemetria:
- `RequestMetadata` su ogni richiesta → dimensioni `request.name` e `request.dependency.name`
  sulle metriche di resilienza (oltre a `error.type`).
- `LabMetrics.cs`: la metrica custom `lab.requests`, source-generated, con `Description`
  sull'attributo e tag tipizzati `bool` e `int` (novità .NET 11).
- I trace sono campionati al 10%: a centinaia di richieste al secondo riempirebbero la dashboard.

## 4. Chaos e test (`02-chaos-testing`)

```powershell
dotnet run --project 02-chaos-testing/ChaosDemo
```

```powershell
dotnet run --project 02-chaos-testing/ChaosDemo -- --Chaos:Enabled=true
```

```powershell
dotnet test 02-chaos-testing/ChaosAndTesting.slnx
```

`CatalogClient.cs` registra la pipeline standard e, più interno, un secondo handler con le strategie
di chaos (ritardo, eccezione, risposta 500 finta). Il servizio a valle è sempre sano: i guasti li
mette solo il chaos. Con il chaos acceso quasi sempre riescono 50 richieste su 50; circa una volta
su otto ne fallisce una, ed è esattamente quello che il chaos serve a scoprire.

I 5 test usano la stessa registrazione del programma e sostituiscono solo il servizio a valle.
Niente `Polly.Testing` (sarebbe un riferimento diretto a Polly): si verifica il comportamento.

## Cose da sapere

- **Avviso `NU1900` in compilazione**: viene dal feed NuGet aziendale configurato sulla macchina,
  non raggiungibile fuori dalla rete aziendale. Non dipende da questi progetti.
- **`OnLatencyInjected` non conta i ritardi tagliati**: in Polly 8.4.2 il callback scatta a ritardo
  concluso, e il timeout per tentativo lo interrompe prima. `CatalogClient.cs` conta i ritardi
  quando vengono decisi.
- **Un circuito aperto non viene ritentato**: `BrokenCircuitException` non è tra gli errori
  transitori del retry standard, quindi arriva subito a chi chiama.
- Negli esempi di `01-pipelines` le metriche hanno `error.type` ma non `request.name`: per quelle
  serve `RequestMetadata`, mostrato nel lab.
