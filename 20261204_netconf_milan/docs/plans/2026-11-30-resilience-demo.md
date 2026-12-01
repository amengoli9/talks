# Materiale demo Microsoft.Extensions.Resilience — Piano di implementazione

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** costruire le quattro consegne demo del talk (.NET Conf Milano, 4 dicembre 2026): esempi di pipeline, chaos e test, laboratorio Blazor, pagine HTML.

**Architecture:** quattro cartelle indipendenti sotto `20261204_netconf_milan/`, ognuna costruibile e verificabile da sola. Gli esempi chiamano un servizio reale (`FlakyApi`) per avere trace con uno span per tentativo. Il lab è una dashboard Blazor Server che genera carico verso un backend separato con guasti comandabili.

**Tech Stack:** .NET 11 (`net11.0`), `Microsoft.Extensions.Http.Resilience` / `Microsoft.Extensions.Resilience` 11.0.1, OpenTelemetry con exporter OTLP, Blazor Server, xUnit, HTML/CSS/JS senza dipendenze.

**Spec:** `20261204_netconf_milan/docs/specs/2026-11-30-resilience-demo-design.md`

## Global Constraints

- `TargetFramework` = `net11.0`, `Nullable` e `ImplicitUsings` attivi in ogni progetto.
- Nessun `PackageReference` che inizi per `Polly`. Gli `using Polly...` sono ammessi.
- `Microsoft.Extensions.Http.Resilience` e `Microsoft.Extensions.Resilience` versione `11.0.1`.
- OTLP: endpoint da `OTEL_EXPORTER_OTLP_ENDPOINT`, default `http://localhost:4317`, gRPC. Senza collector le demo funzionano e terminano senza attese.
- `AddResilienceEnricher()` in ogni eseguibile che ha una pipeline.
- Diagnostiche sperimentali (`EXTEXP0001`, `EXTEXP0003`) soppresse con `<NoWarn>` solo nel `.csproj` che le usa, con commento.
- Italiano per commenti, output e testi; inglese per gli identificatori.
- Solution in formato `.slnx`. Test con xUnit.
- Niente codice condiviso tra i progetti di `01-pipelines`: `Telemetry.cs` e `FlakyApiCheck.cs` sono copie identiche.
- Porte: `FlakyApi` 5080 e 5081; `Lab.Backend` 5090; `Lab.Dashboard` 5091.
- Nessun commit: si committa solo su richiesta dell'autore.
- Versioni dei pacchetti OpenTelemetry e di test: ultime stabili compatibili con `net11.0`, uguali in tutti i progetti.

## Review Focus

1. **`FlakyApi` o `Lab.Backend` non avviati**: l'esempio deve dirlo subito con un messaggio in italiano e uscire, non ritentare per decine di secondi. → Task 1 (`FlakyApiCheck`), Task 6 (banner nella dashboard).
2. **Collector OTLP assente**: nessuna eccezione a console e chiusura del processo entro un paio di secondi. → Task 1, verificato in ogni task.
3. **Demo rilanciata con l'API ancora accesa**: stesso risultato della prima volta. → Task 1 (`id` nuovo per richiesta), Task 4 (`06` ripetibile).
4. **Lab con slider al massimo e backend lento o giù**: le richieste in volo non crescono senza limite e la pagina resta reattiva. → Task 6 (tetto alle richieste in volo).
5. **Cambio di leva o di scenario a metà**: pipeline, guasto e scenario HTML cambiano subito senza stato residuo (grafici coerenti, animazione azzerata). → Task 7, Task 10.

---

## Parte A — `01-pipelines`

### Task 1: `FlakyApi`, solution, `01.Standard`

**Files:**
- Create: `01-pipelines/ResiliencePipelines.slnx`
- Create: `01-pipelines/FlakyApi/FlakyApi.csproj`, `Program.cs`, `Properties/launchSettings.json`
- Create: `01-pipelines/01.Standard/01.Standard.csproj`, `Program.cs`, `Telemetry.cs`, `FlakyApiCheck.cs`

**Interfaces (Produces):**
- `FlakyApi` su `http://localhost:5080` e `http://localhost:5081`, ogni endpoint in GET e POST:
  - `/ok` → 200
  - `/flaky/{id}?failures=2` → 500 per le prime `failures` chiamate con quell'`id`, poi 200
  - `/slow?ms=3000` → 200 dopo `ms` millisecondi, rispettando la cancellazione
  - `/down` → 503
  - `/hedge` → lento (3 s) sulla porta 5080, immediato sulla 5081; il corpo dice quale porta ha risposto
  - Una riga a console per chiamata: metodo, percorso, porta, stato, numero di chiamata per `id`.
  - OpenTelemetry: tracing ASP.NET Core, log, OTLP; `service.name` = `flaky-api`.
- `Telemetry.cs` (namespace `Demo`):
  - `public static readonly ActivitySource Source` con nome `Demo.Resilience`
  - `public static void AddDemoTelemetry(this HostApplicationBuilder builder, string serviceName)`: tracing (`HttpClient` + `Source`), metriche (`HttpClient` + meter `Polly`, export ogni secondo), log via OTLP, `AddResilienceEnricher()`. Log a console ridotti a `Warning` per non coprire l'output della demo, tranne la categoria `Polly` a `Information`.
- `FlakyApiCheck.cs`: `public static Task EnsureRunningAsync()`: GET `/ok` senza resilienza con timeout 2 s; se fallisce stampa "FlakyApi non risponde su http://localhost:5080: avviala prima" ed esce con codice 1.
- Schema di ogni `Program.cs` degli esempi: builder → `AddDemoTelemetry` → registrazione client e pipeline → `using var host = builder.Build()` → `FlakyApiCheck` → chiamate avvolte in `Telemetry.Source.StartActivity(...)` → stampa esito e durata.

- [ ] **Step 1:** creare solution e `FlakyApi` con gli endpoint sopra.
- [ ] **Step 2:** verificare a mano: `dotnet run --project 01-pipelines/FlakyApi`, poi tre GET su `/flaky/a` → 500, 500, 200; `/hedge` su 5081 immediato. La console dell'API mostra una riga per chiamata.
- [ ] **Step 3:** creare `01.Standard`: client con nome `flaky`, `AddStandardResilienceHandler()` senza opzioni, una GET su `/flaky/{Guid.NewGuid()}`. Prima della chiamata stampare i 5 strati con i valori letti dalle opzioni registrate (`HttpStandardResilienceOptions`), non scritti a mano.
- [ ] **Step 4:** eseguire con API accesa. Atteso: stampa dei 5 strati, risposta 200 dopo 3 tentativi (circa 6 s per il backoff di default), codice di uscita 0. Annotare i valori di default stampati: servono al Task 10.
- [ ] **Step 5:** eseguire con API spenta. Atteso: messaggio di `FlakyApiCheck`, uscita in meno di 3 s.
- [ ] **Step 6:** eseguire due volte di seguito con l'API sempre accesa: stesso risultato. Senza collector OTLP: nessuna eccezione, uscita pulita.

### Task 2: `02.StandardCustomized` e `03.CustomPipeline`

**Files:**
- Create: `01-pipelines/02.StandardCustomized/` e `01-pipelines/03.CustomPipeline/` (ognuno: `.csproj`, `Program.cs`, copie di `Telemetry.cs` e `FlakyApiCheck.cs`)
- Modify: `01-pipelines/ResiliencePipelines.slnx`

**Interfaces (Consumes):** endpoint di `FlakyApi`, `Telemetry`, `FlakyApiCheck` del Task 1.

- [ ] **Step 1:** `02.StandardCustomized`: `AddStandardResilienceHandler().Configure(o => ...)` con retry 5 tentativi, ritardo 200 ms lineare, `DisableForUnsafeHttpMethods()`; timeout per tentativo 1 s; timeout totale 10 s; circuit breaker con `MinimumThroughput` 5, `FailureRatio` 0.5, `SamplingDuration` 5 s, `BreakDuration` 5 s. Tre scene numerate a console:
  1. GET `/flaky/{id}?failures=4` → riesce al quinto tentativo in circa 2 s;
  2. POST `/flaky/{id}` → 500 al primo colpo, nessun retry;
  3. GET `/slow?ms=3000` → ogni tentativo tagliato a 1 s, eccezione finale catturata e spiegata.
- [ ] **Step 2:** eseguire; atteso l'esito delle tre scene come sopra. Se la validazione delle opzioni rifiuta i valori (vincoli tra `SamplingDuration` e timeout per tentativo), correggere i valori mantenendo le tre scene.
- [ ] **Step 3:** `03.CustomPipeline`: `AddResilienceHandler("su-misura", b => ...)` con, dall'esterno all'interno, fallback → retry (2 tentativi, 300 ms) → timeout 1 s. GET `/down`. Il fallback restituisce una 200 con corpo "risposta dalla cache: menù di ieri".
- [ ] **Step 4:** eseguire; atteso: 3 chiamate viste dall'API, poi il corpo di fallback stampato dal client.

### Task 3: `04.NonHttp` e `05.Hedging`

**Files:**
- Create: `01-pipelines/04.NonHttp/` (`.csproj` con `Microsoft.Extensions.Resilience`, `Program.cs`, `Telemetry.cs`)
- Create: `01-pipelines/05.Hedging/` (`.csproj`, `Program.cs`, `Telemetry.cs`, `FlakyApiCheck.cs`)
- Modify: `01-pipelines/ResiliencePipelines.slnx`

- [ ] **Step 1:** `04.NonHttp`: `AddResiliencePipeline("magazzino", b => ...)` con retry (3 tentativi, 200 ms, solo `TimeoutException`, `OnRetry` che stampa il tentativo) e timeout 2 s. Una classe `FakeDatabase` nello stesso file lancia `TimeoutException` alle prime 2 chiamate. Esecuzione via `ResiliencePipelineProvider<string>.GetPipeline("magazzino").ExecuteAsync(...)`. Non usa `FlakyApi`.
- [ ] **Step 2:** eseguire; atteso: due righe di retry e poi il risultato.
- [ ] **Step 3:** `05.Hedging`: `AddStandardHedgingHandler` con due gruppi ordinati di endpoint (`http://localhost:5080`, `http://localhost:5081`) e ritardo di hedging 500 ms. GET `/hedge`.
- [ ] **Step 4:** eseguire; atteso: risposta in circa 0,5 s con corpo che indica la porta 5081, e sulla console dell'API le due chiamate (5080 ancora in corso, 5081 completata).

### Task 4: `06.RetryBudget` e profili di lancio

**Files:**
- Create: `01-pipelines/06.RetryBudget/` (`.csproj` con `<NoWarn>EXTEXP0001</NoWarn>`, `Program.cs`, `Telemetry.cs`, `FlakyApiCheck.cs`)
- Create: `01-pipelines/ResiliencePipelines.slnLaunch`
- Modify: `01-pipelines/ResiliencePipelines.slnx`

- [ ] **Step 1:** due client con nome: `senza-budget` (`AddResilienceHandler` con `AddRetry`, 3 tentativi, 50 ms) e `con-budget` (`AddRetryWithBudget` con gli stessi valori e `RetryBudget = new HttpRetryBudgetOptions { RetryRatio = 0.1, SamplingDuration = 10 s, MinimumThroughput = 10 }`). Un `DelegatingHandler` contatore registrato dopo la pipeline conta i tentativi reali.
- [ ] **Step 2:** la demo manda 200 richieste a `/down` (20 in parallelo) con ciascun client e stampa: richieste, tentativi reali, moltiplicatore. In fondo al file, come commento con codice, la riga `AddStandardResilienceHandler().UseBudgetedRetries()`.
- [ ] **Step 3:** eseguire; atteso: senza budget 800 tentativi (×4,0); con budget tra 200 e 260 tentativi (circa ×1,1) e avvisi `OnRetryBudgetExhausted` nei log. Eseguire due volte: stesso ordine di grandezza.
- [ ] **Step 4:** `.slnLaunch` con un profilo per esempio (`FlakyApi` + esempio; `04.NonHttp` da solo). Aggiungere `FlakyApi` in silenzio per `/down` se le 1000 righe di log coprono tutto: per `/down` l'API stampa un riepilogo al secondo.
- [ ] **Step 5:** `dotnet build 01-pipelines/ResiliencePipelines.slnx` → 0 errori, 0 avvisi.

---

## Parte B — `03-lab`

### Task 5: `Lab.Backend`

**Files:**
- Create: `03-lab/ResilienceLab.slnx`
- Create: `03-lab/Lab.Backend/Lab.Backend.csproj`, `Program.cs`, `FaultState.cs`, `Properties/launchSettings.json`

**Interfaces (Produces):**
- `enum FaultMode { Healthy, TransientErrors, Slow, Down, Overloaded }`
- `record FaultSettings(FaultMode Mode, double ErrorRate, int LatencyMs, int CapacityPerSecond)`; default `Healthy, 0.3, 2000, 100`
- `GET /work` → si comporta secondo `FaultSettings`:
  - `Healthy`: 200 dopo circa 20 ms
  - `TransientErrors`: 500 con probabilità `ErrorRate`
  - `Slow`: 200 dopo `LatencyMs`
  - `Down`: 503 subito
  - `Overloaded`: secchiello di gettoni che si ricarica di `CapacityPerSecond` al secondo; una richiesta servita costa 1 gettone, una rifiutata (503) costa 0,5; il saldo può scendere fino a `-CapacityPerSecond`
- `GET /control` → `FaultSettings` correnti; `PUT /control` → li sostituisce e azzera il secchiello
- `GET /stats` → `{ received, served, rejected }` dell'ultimo secondo completo
- `service.name` = `lab-backend`; tracing e metriche ASP.NET Core, OTLP.

- [ ] **Step 1:** implementare `FaultState` (impostazioni, secchiello, contatori al secondo) e gli endpoint.
- [ ] **Step 2:** verificare a mano ogni `FaultMode` con qualche richiesta: stati e tempi come da tabella; `GET /stats` coerente.

### Task 6: `Lab.Dashboard` — motore

**Files:**
- Create: `03-lab/Lab.Dashboard/Lab.Dashboard.csproj` (Blazor, `<NoWarn>EXTEXP0001;EXTEXP0003</NoWarn>`), `Program.cs`, `Properties/launchSettings.json`
- Create: `03-lab/Lab.Dashboard/Engine/Pipelines.cs`, `LoadGenerator.cs`, `LabStats.cs`, `BackendControl.cs`, `LabMetrics.cs`, `Telemetry.cs`

**Interfaces (Produces):**
- `enum PipelineKind { None, RetryOnly, RetryWithBudget, Standard, StandardWithBudget }`
- `Pipelines.AddLabPipelines(this IServiceCollection services)`: un `HttpClient` con nome per ogni `PipelineKind`, base `http://localhost:5090`. Tempi "da laboratorio" uguali per tutte, così il confronto è equo e gli effetti si vedono in pochi secondi: retry 3 tentativi, 200 ms esponenziale con jitter; timeout per tentativo 1 s; timeout totale 5 s; circuit breaker `FailureRatio` 0.5, `MinimumThroughput` 20, `SamplingDuration` 5 s, `BreakDuration` 5 s; budget `RetryRatio` 0.1, `SamplingDuration` 10 s, `MinimumThroughput` 10. Sotto ogni pipeline un handler contatore dei tentativi reali.
- `Pipelines.Describe(PipelineKind)` → testo breve in italiano con gli strati e i tempi, da mostrare in pagina.
- `LabStats` (singleton): secchi al secondo per gli ultimi 60 s con `Ok`, `Failed`, `Rejected` (rifiuti della pipeline: circuito aperto, rate limiter), `Attempts`, `BudgetExhausted`, latenze → `P50`, `P95`; `CircuitState` corrente; `BackendServed`, `BackendRejected` letti da `/stats`. Metodo `Snapshot()` che restituisce una copia immutabile per la pagina. `Reset()` azzera tutto.
- `LoadGenerator` (`BackgroundService`): `int RequestsPerSecond` (1–300, default 50), `PipelineKind Pipeline`, `void TriggerSpike()` (×3 per 10 s), `bool Running`. Ciclo aperto: non aspetta le risposte. Tetto di 3000 richieste in volo: oltre, la richiesta è contata come `Failed` senza partire.
- `BackendControl`: client senza resilienza per `PUT /control` e `GET /stats`; espone `bool BackendReachable`.
- Eventi di resilienza (circuito aperto, chiuso, semiaperto; `OnRetryBudgetExhausted`) raccolti con un solo meccanismo e scritti in `LabStats`.
- `LabMetrics`: metrica source-generated `lab.requests` (`Counter<long>`, unità `{request}`, con `Description`) e tag tipizzati `lab.pipeline` (string), `lab.fault` (string), `lab.success` (bool), `lab.attempts` (int).
- `Telemetry.AddLabTelemetry(this WebApplicationBuilder builder)`: tracing e metriche ASP.NET Core e `HttpClient`, meter `Polly` e meter del lab, `AddResilienceEnricher()`, OTLP; `service.name` = `lab-dashboard`. Ogni richiesta del generatore imposta `RequestMetadata` (`RequestName` = `GET /work`, `DependencyName` = `lab-backend`).

- [ ] **Step 1:** implementare `Pipelines`, `LabStats`, `LoadGenerator`, `BackendControl`.
- [ ] **Step 2:** verifica senza UI con un endpoint diagnostico temporaneo `GET /debug/snapshot` che restituisce `LabStats.Snapshot()` in JSON: con backend `Healthy` e 50 richieste al secondo, `Ok` ≈ 50 e `Attempts` ≈ 50.
- [ ] **Step 3:** verificare i quattro scenari della spec leggendo lo snapshot (guasto via `PUT /control` del backend):
  1. `TransientErrors` 0.3: `None` → `Failed` ≈ 30%; `RetryOnly` → `Failed` vicino a 0;
  2. `Slow` 2000 ms: `None` → `P95` ≈ 2 s; `Standard` → latenze tagliate attorno al timeout e circuito che si apre;
  3. `Down`: `RetryOnly` → `Attempts` ≈ 4× le richieste; `Standard` → circuito aperto e `Attempts` che crolla;
  4. `Overloaded` + `TriggerSpike()`: `RetryOnly` → finito il picco `BackendServed` resta vicino a 0; `RetryWithBudget` → `BackendServed` torna al valore delle richieste entro pochi secondi.
  Se lo scenario 4 non riesce, tarare capacità, costo del rifiuto e moltiplicatore del picco finché riesce, e riportare i valori finali nel README.
- [ ] **Step 4:** tetto alle richieste in volo: 300 richieste al secondo con `Slow` 2000 ms e `None` per 30 s; il processo resta reattivo e la memoria non cresce senza limite.
- [ ] **Step 5:** aggiungere `LabMetrics` e `Telemetry`; `dotnet build` senza avvisi.

### Task 7: `Lab.Dashboard` — pagina

**Files:**
- Create: `03-lab/Lab.Dashboard/Components/App.razor`, `Routes.razor`, `_Imports.razor`, `Pages/Home.razor`
- Create: `03-lab/Lab.Dashboard/Components/Charts/StackedBars.razor`, `LineChart.razor`
- Create: `03-lab/Lab.Dashboard/wwwroot/app.css`
- Create: `03-lab/ResilienceLab.slnLaunch`
- Modify: `03-lab/Lab.Dashboard/Program.cs` (rimuovere `/debug/snapshot`)

**Interfaces (Consumes):** `LabStats.Snapshot()`, `LoadGenerator`, `BackendControl`, `Pipelines.Describe`, `PipelineKind`, `FaultMode`.

- [ ] **Step 1:** pagina unica, in italiano, leggibile da proiettore:
  - in alto le due leve come gruppi di pulsanti: **Pipeline** (5 voci) e **Guasto** (5 voci); sotto il guasto, lo slider pertinente (percentuale di errori, latenza, capacità);
  - slider **Richieste al secondo**, pulsanti **Avvia/Ferma**, **Picco di traffico**, **Azzera**;
  - quattro riquadri numerici grandi: successo per l'utente (%), latenza p95, moltiplicatore di carico (tentativi / richieste), stato del circuito;
  - grafici degli ultimi 60 s in SVG: esito per l'utente (barre impilate: riuscite, fallite, rifiutate), latenza (p50 e p95), carico sul backend (richieste dell'utente contro tentativi reali, più servite/rifiutate dal backend);
  - riquadro "Cosa guardare" con una frase per la combinazione pipeline + guasto corrente, e la descrizione della pipeline scelta;
  - banner rosso se `BackendReachable` è falso: "Lab.Backend non risponde su http://localhost:5090".
- [ ] **Step 2:** aggiornamento della pagina una volta al secondo; cambio di pipeline o guasto applicato subito, senza azzerare lo storico (si deve vedere il prima e il dopo).
- [ ] **Step 3:** `.slnLaunch` con un profilo che avvia `Lab.Backend` e `Lab.Dashboard`.
- [ ] **Step 4:** verifica nel browser: i quattro scenari del Task 6 sono riconoscibili a colpo d'occhio dai grafici; due schede aperte mostrano gli stessi numeri; con backend spento compare il banner.
- [ ] **Step 5:** `dotnet build 03-lab/ResilienceLab.slnx` → 0 errori, 0 avvisi.

---

## Parte C — `02-chaos-testing`

### Task 8: `ChaosDemo`

**Files:**
- Create: `02-chaos-testing/ChaosAndTesting.slnx`
- Create: `02-chaos-testing/ChaosDemo/ChaosDemo.csproj`, `Program.cs`, `CatalogClient.cs`, `ChaosSettings.cs`, `Telemetry.cs`, `appsettings.json`

**Interfaces (Produces):**
- `class ChaosSettings { bool Enabled; double FaultRate = 0.1; double OutcomeRate = 0.2; double LatencyRate = 0.2; TimeSpan Latency = 2 s; }`, sezione di configurazione `Chaos`
- `class ChaosCounters { int Faults; int Outcomes; int Latencies; }` (singleton, incrementato dai callback di iniezione)
- `static IHttpClientBuilder AddCatalogClient(this IServiceCollection services, Action<HttpStandardResilienceOptions>? tune = null)`: client con nome `catalog`, base `http://catalog.local`, con `AddStandardResilienceHandler()` (retry 3 tentativi, 100 ms; timeout per tentativo 1 s; `tune` applicato dopo) e, più interno, `AddResilienceHandler("chaos", ...)` con latenza, fault (`HttpRequestException`) e outcome (500), ognuno con `InjectionRate` e `EnabledGenerator` letti da `ChaosSettings` a ogni esecuzione. Non registra il primary handler: lo fa chi chiama.

- [ ] **Step 1:** implementare `ChaosSettings`, `ChaosCounters`, `AddCatalogClient`.
- [ ] **Step 2:** `Program.cs`: primary handler `HealthyHandler` sempre 200; 50 richieste in sequenza; riepilogo: guasti iniettati per tipo, richieste riuscite per l'utente, durata. Messaggio iniziale che dice se il chaos è acceso e come accenderlo.
- [ ] **Step 3:** eseguire `dotnet run --project 02-chaos-testing/ChaosDemo` → chaos spento, 50 su 50, nessun guasto. Eseguire con `-- --Chaos:Enabled=true` → guasti iniettati > 0 e richieste riuscite ≥ 48.

### Task 9: `ChaosDemo.Tests`

**Files:**
- Create: `02-chaos-testing/ChaosDemo.Tests/ChaosDemo.Tests.csproj`, `CatalogPipelineTests.cs`, `StubHandler.cs`
- Modify: `02-chaos-testing/ChaosAndTesting.slnx`

**Interfaces (Consumes):** `AddCatalogClient`, `ChaosSettings` del Task 8.

- [ ] **Step 1:** `StubHandler(Func<int, CancellationToken, Task<HttpResponseMessage>> respond)` con proprietà `Calls`; helper `CreateClient(StubHandler, Action<ChaosSettings>? chaos = null, Action<HttpStandardResilienceOptions>? tune = null)`.
- [ ] **Step 2:** scrivere i test (devono fallire o non compilare prima dell'helper, poi passare):

| Test | Preparazione | Asserzioni |
|------|--------------|------------|
| `Retry_assorbe_due_errori_transitori` | stub: 500, 500, poi 200 | stato 200; `Calls == 3` |
| `Timeout_per_tentativo_taglia_il_servizio_lento` | stub: attesa 5 s; `tune`: timeout per tentativo 100 ms, ritardo retry 10 ms | lancia `TimeoutRejectedException`; `Calls == 4`; durata del test < 2 s |
| `Circuit_breaker_aperto_non_chiama_piu_il_servizio` | stub: sempre 500; `tune`: `MinimumThroughput` 2, `FailureRatio` 0.5, retry con ritardo 10 ms | dopo alcune richieste una lancia `BrokenCircuitException`; la richiesta successiva la lancia ancora e `Calls` non aumenta |
| `Chaos_spento_non_inietta_nulla` | chaos `Enabled = false`, tutte le percentuali a 1 | stato 200; `Calls == 1` |
| `Chaos_al_cento_per_cento_non_raggiunge_il_servizio` | chaos `Enabled = true`, `OutcomeRate = 1`, altre a 0; `tune`: ritardo retry 10 ms | stato 500; `Calls == 0` |

- [ ] **Step 3:** `dotnet test 02-chaos-testing/ChaosAndTesting.slnx` → 5 passati, durata totale sotto i 15 s. Usare `FakeTimeProvider` solo se la pipeline costruita via DI lo rispetta; altrimenti i ritardi brevi sopra.

---

## Parte D — `04-html`

### Task 10: pagine HTML

**Files:**
- Create: `04-html/index.html`, `04-html/01-anatomia.html`, `04-html/02-simulatore.html`

Ogni file è autonomo: CSS e JS inline, nessuna risorsa esterna, tema chiaro e scuro, testo grande da proiettore, italiano. I valori di default sono quelli stampati da `01.Standard` nel Task 1.

- [ ] **Step 1:** `01-anatomia.html`: i 5 strati concentrici nell'ordine reale (rate limiter → timeout totale → retry → circuit breaker → timeout per tentativo) con il servizio al centro. Clic o frecce su uno strato: cosa fa, default, perché è in quella posizione. In fondo la riga di codice `AddStandardResilienceHandler()`.
- [ ] **Step 2:** `02-simulatore.html`: scenari `Tutto ok`, `Errore transitorio`, `Servizio lento`, `Servizio giù`, `Troppe richieste`. Per ognuno la richiesta animata attraversa gli strati; lo strato che interviene si accende e dice cosa fa; in basso la linea del tempo dei tentativi con attese e timeout in scala. Comandi: passo avanti, passo indietro, automatico, ricomincia; anche da tastiera (frecce e spazio).
- [ ] **Step 3:** `index.html`: titolo del talk e link alle due pagine.
- [ ] **Step 4:** verifica nel browser, tema chiaro e scuro: ogni scenario arriva in fondo; cambiare scenario a metà azzera animazione e linea del tempo; nessun errore in console; nessuna richiesta di rete.

---

### Task 11: README e verifica finale

**Files:**
- Create: `20261204_netconf_milan/README.md`
- Create: `20261204_netconf_milan/.gitignore` (`bin/`, `obj/`, `.vs/`)

- [ ] **Step 1:** README in italiano: prerequisiti, comando per la dashboard Aspire standalone (porte 18888 e 4317), come avviare ogni parte (riga di comando e profili di lancio), scaletta consigliata delle demo con cosa far notare, valori di taratura del lab, eventuali scostamenti delle API reali rispetto alla spec.
- [ ] **Step 2:** `dotnet build` delle tre solution → 0 errori, 0 avvisi; `dotnet test` → 5 passati.
- [ ] **Step 3:** ricerca di `PackageReference Include="Polly` in tutti i `.csproj` → nessun risultato. Ricerca di `net11.0` → presente in ogni `.csproj`.
- [ ] **Step 4:** rileggere la sezione "Verifica" della spec e spuntare ogni voce con la prova raccolta.
