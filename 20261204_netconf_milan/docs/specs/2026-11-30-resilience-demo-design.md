# Materiale demo per il talk su Microsoft.Extensions.Resilience (.NET Conf Milano, 4 dicembre 2026)

## Intento

Sessione di 60 minuti su `Microsoft.Extensions.Resilience` / `Microsoft.Extensions.Http.Resilience`.
La platea deve capire **al volo** come sono fatte le pipeline di resilienza, perché servono e cosa
succede se non ci sono. Ogni pezzo di codice deve potersi spiegare in pochi minuti.

Quattro consegne, tutte dentro `20261204_netconf_milan/`:

| # | Cartella | Cosa |
|---|----------|------|
| 1 | `01-pipelines/` | Solution `.slnx` con il servizio `FlakyApi` e 6 console app, una per tipo di pipeline |
| 2 | `02-chaos-testing/` | Solution `.slnx` con chaos engineering e test delle pipeline |
| 3 | `03-lab/` | Solution `.slnx` con il laboratorio: dashboard Blazor + backend fragile |
| 4 | `04-html/` | Pagine HTML animate che spiegano la pipeline standard |

Più un `README.md` di cartella con: come avviare ogni parte, come avviare la dashboard Aspire per
OTLP, e la scaletta consigliata delle demo.

## Obiettivi, non-obiettivi, anti-obiettivi

**Obiettivi**
- Ogni esempio mostra **una sola idea** e sta in una schermata (`Program.cs` corto, leggibile dall'alto in basso).
- Tutto gira **in locale, senza rete esterna**, e in modo **deterministico** sul palco (tranne il lab, che è volutamente "vivo").
- Il lab fa *vedere* la differenza tra avere e non avere una pipeline, con due leve: pipeline e tipo di guasto.
- Telemetria OpenTelemetry con exporter OTLP ovunque.

**Non-obiettivi**
- Codice riusabile o di produzione. La duplicazione tra progetti è voluta: ogni progetto si legge da solo.
- Copertura esaustiva delle opzioni di ogni strategia.
- Autenticazione, persistenza, container, CI.

**Anti-obiettivi** (fallimento anche se "funziona")
- Un esempio che richiede di aprire più di due file per essere capito.
- Astrazioni condivise tra i progetti di `01-pipelines` (niente libreria comune, niente `Directory.Build.props` che nasconde cose).
- Un `PackageReference` diretto a un pacchetto Polly.
- Demo che dipendono dalla rete o dal caso per riuscire (tranne dove il caso *è* il messaggio: chaos e lab).

## Vincoli

- **Target `net11.0`** per tutti i progetti. SDK installato: 11.0.100.
- **Polly solo transitivo**: nessun `PackageReference` a `Polly`, `Polly.Core`, `Polly.Extensions`,
  `Polly.RateLimiting`, `Polly.Testing`. Sono ammessi (e inevitabili) gli `using Polly;`,
  `using Polly.Simmy;`, `using Polly.CircuitBreaker;` ecc., perché i tipi arrivano transitivamente
  da `Microsoft.Extensions.Resilience`.
- Pacchetti: `Microsoft.Extensions.Http.Resilience` e `Microsoft.Extensions.Resilience` **11.0.1**.
- **OpenTelemetry + exporter OTLP** in ogni progetto eseguibile. Endpoint da
  `OTEL_EXPORTER_OTLP_ENDPOINT`, default `http://localhost:4317` (dashboard Aspire standalone).
  Se la dashboard non è avviata le demo devono funzionare lo stesso.
- **Metrics enrichment**, due cose:
  1. `AddResilienceEnricher()` sulle metriche Polly: dimensioni `error.type`, `request.name`,
     `request.dependency.name` (queste ultime via `RequestMetadata`).
  2. Le novità 11.0 sulle metriche custom: `Description` sugli attributi delle metriche
     source-generated (sperimentale, `EXTEXP0003`) e tag `bool`/numerici fortemente tipizzati.
- **Retry budget** (novità 11.0, sperimentale `EXTEXP0001`): `UseBudgetedRetries()` /
  `AddRetryWithBudget(...)`, opzioni `HttpRetryBudgetOptions { RetryRatio, SamplingDuration, MinimumThroughput }`
  (default 0.1 / 10 s / 10). L'esaurimento emette l'evento `OnRetryBudgetExhausted` sulla metrica
  `resilience.polly.strategy.events`.
- Le diagnostiche sperimentali si sopprimono con `<NoWarn>` nel `.csproj` del solo progetto che le usa,
  con un commento che dice perché.
- **Lingua**: commenti, output a console, testi di HTML e dashboard in **italiano**; identificatori in inglese.
- Formato solution: **`.slnx`**. Test: **xUnit** (come nei talk precedenti del repo).

## Approcci considerati

### Come simulare il servizio che fallisce negli esempi (`01-pipelines`)

1. **Handler finto nello stesso file.** Un `HttpMessageHandler` di una decina di righe come primary
   handler. Offline, deterministico, un solo processo. Costo: nessuno span HTTP nei trace
   (l'handler finto sostituisce `SocketsHttpHandler`). Scartato per gli esempi; resta nei test.
2. **API "fragile" condivisa, `FlakyApi` (scelto dall'autore del talk).** HTTP reale: nella dashboard
   ogni tentativo è uno span, e il `Program.cs` degli esempi resta il codice che si scrive davvero.
   Costo: due processi per esempio (risolto con i profili `.slnLaunch`) e stato lato server.
3. **Ogni console ospita il proprio Kestrel.** Trace completi in un processo, ma raddoppia il codice
   di ogni esempio. Scartato.

### Forma del lab

1. **Blazor Server + backend separato (scelto).** Due processi, un profilo `.slnLaunch`. Il backend
   separato rende credibile il sovraccarico e dà trace distribuiti puliti client → server.
2. **Un'unica app Blazor con gli endpoint del backend dentro.** Un solo `dotnet run`, ma generatore
   di carico e backend si contendono il thread pool e lo scenario "sovraccarico" ne esce falsato.
3. **Simulazione pura in JavaScript.** Bella da vedere ma non usa la libreria vera. Scartato.

La forma "dashboard nel browser, Blazor" è una decisione dell'autore del talk. Il resto sono scelte
di chi ha scritto questo documento.

## 1. `01-pipelines/ResiliencePipelines.slnx`

Un servizio condiviso più sei console app.

**`FlakyApi`** (minimal API, porta fissa): il servizio reale che gli esempi chiamano. Endpoint che
simulano i problemi:

| Endpoint | Comportamento |
|----------|---------------|
| `/ok` | Risponde sempre 200 |
| `/flaky/{id}` | Per ogni `id` fallisce le prime 2 chiamate con 500, poi risponde 200. Il client usa un `id` nuovo per ogni richiesta logica, così il risultato è deterministico anche se l'API resta accesa tra una demo e l'altra |
| `/slow` | Risponde dopo alcuni secondi (durata da query string) |
| `/down` | Risponde sempre 503 |

Gli endpoint accettano anche POST dove serve all'esempio 02. Per l'hedging l'API ascolta su una
seconda porta, così i due "endpoint" sono davvero due indirizzi. L'API scrive a console una riga
per ogni chiamata ricevuta: è il secondo punto di vista da mostrare accanto al client. Ha
OpenTelemetry con tracing ASP.NET Core ed exporter OTLP.

**Le sei console app** (`Microsoft.NET.Sdk`, `Host.CreateApplicationBuilder`). Ogni progetto ha due file:

- `Program.cs`: la pipeline e la demo. È il file che si proietta.
- `Telemetry.cs`: estensione `AddDemoTelemetry(serviceName)` con OpenTelemetry (tracing `HttpClient`,
  metriche `HttpClient` e meter `Polly`, log, exporter OTLP), `AddResilienceEnricher()` e un
  `ActivitySource` per lo span padre. **Duplicato identico** in ogni progetto, così `Program.cs`
  resta concentrato sulla pipeline con una sola riga di telemetria.

Ogni chiamata logica è avvolta in uno span padre, così nella dashboard i tentativi compaiono
raggruppati in un unico trace. Ogni `Program.cs` stampa a console l'esito finale e la durata.

Un file `.slnLaunch` offre un profilo per esempio (`FlakyApi` + esempio N). Se `FlakyApi` non è
raggiungibile, l'esempio lo dice subito con un messaggio chiaro invece di ritentare a lungo.

| Progetto | Idea | Cosa si vede |
|----------|------|--------------|
| `01.Standard` | `AddStandardResilienceHandler()` senza opzioni | Il servizio fallisce 2 volte e poi risponde: una sola riga di codice e la chiamata riesce. Stampa dei 5 strati della pipeline standard |
| `02.StandardCustomized` | `.Configure(o => ...)` sulle opzioni standard | Numero di retry, backoff, soglie del circuit breaker, timeout per tentativo e totale cambiati; `DisableForUnsafeHttpMethods()` mostrato su una POST che non viene ritentata |
| `03.CustomPipeline` | `AddResilienceHandler("nome", b => ...)` | Pipeline composta a mano: timeout + retry + fallback. Il servizio resta giù e l'utente riceve la risposta di fallback |
| `04.NonHttp` | `AddResiliencePipeline("chiave", ...)` + `ResiliencePipelineProvider<string>` | Stessa idea attorno a codice qualsiasi (finta query a DB che lancia eccezioni): la resilienza non è solo `HttpClient` |
| `05.Hedging` | `AddStandardHedgingHandler()` | Primo endpoint lento: parte una richiesta parallela verso il secondo e vince la più veloce |
| `06.RetryBudget` | `AddRetry` contro `AddRetryWithBudget`, poi `UseBudgetedRetries()` | Raffica di richieste verso un servizio giù, due volte: senza budget i tentativi si moltiplicano, con il budget si fermano attorno al 10% e compare `OnRetryBudgetExhausted`. Stampa del conteggio tentativi nei due casi |

Nota su `06.RetryBudget` (scelta di chi ha scritto il documento): il confronto usa due pipeline
custom con **solo retry**, una con `AddRetry` e una con `AddRetryWithBudget`. Nella pipeline
standard il circuit breaker si aprirebbe da solo e limiterebbe i tentativi anche senza budget,
confondendo il messaggio. In fondo al file, in una riga, si mostra come si attiva lo stesso budget
sulla pipeline standard: `AddStandardResilienceHandler().UseBudgetedRetries()`.

Per restare veloci sul palco gli esempi usano ritardi di retry brevi dove serve (si dichiara in un
commento che i default reali sono più lunghi). `01.Standard` tiene i default veri, perché è quello
che spiega la pipeline standard.

## 2. `02-chaos-testing/ChaosAndTesting.slnx`

Segue l'impostazione dell'articolo "Resilience and chaos engineering" del .NET Blog.

- **`ChaosDemo`** (console). Un `HttpClient` con pipeline standard e, in fondo alla pipeline, le
  strategie di chaos di `Polly.Simmy`: latenza, fault (eccezione) e outcome (risposta 500 finta),
  ognuna con la sua `InjectionRate`. Il chaos si accende e si spegne da configurazione
  (`Chaos:Enabled`, sovrascrivibile da riga di comando). Il servizio a valle è un handler finto
  sempre sano, nello stesso processo: i guasti li mette solo il chaos e la demo non ha bisogno di
  altri processi. La console manda una serie di richieste e stampa
  un riepilogo: guasti iniettati, tentativi, richieste riuscite dal punto di vista dell'utente.
  La registrazione del client sta in un metodo di estensione, così i test usano la stessa pipeline.
- **`ChaosDemo.Tests`** (xUnit). Niente `Polly.Testing`: i test costruiscono un `ServiceCollection`,
  sostituiscono il primary handler con uno finto che conta le chiamate e verificano il comportamento:
  1. errore transitorio → il retry lo assorbe (N chiamate, risposta 200);
  2. servizio lento → scatta il timeout per tentativo;
  3. troppi fallimenti → il circuit breaker si apre e le chiamate falliscono subito senza toccare l'handler;
  4. chaos con `InjectionRate = 1` → la pipeline regge o degrada come previsto (test di chaos deterministico).

  Per il tempo si usa `FakeTimeProvider` (`Microsoft.Extensions.TimeProvider.Testing`) se la pipeline
  costruita via DI lo rispetta; altrimenti ritardi reali ridotti a pochi millisecondi. La scelta è di
  chi implementa, dopo verifica.

## 3. `03-lab/ResilienceLab.slnx`

Due progetti web e un profilo `.slnLaunch` che li avvia insieme.

**`Lab.Backend`** (minimal API): il servizio fragile. Un endpoint di lavoro e un endpoint di
controllo per impostare il tipo di guasto. Guasti disponibili (leva 2):

| Guasto | Comportamento |
|--------|---------------|
| Sano | Risponde 200 in pochi ms |
| Errori transitori | Una percentuale regolabile di risposte 500 |
| Lento | Latenza regolabile aggiunta a ogni risposta |
| Giù | Fallisce sempre |
| Sovraccarico | Capacità limitata: oltre la soglia rifiuta con 503. Serve a mostrare la tempesta di retry |

Modello del sovraccarico (scelta di chi ha scritto il documento): anche una richiesta rifiutata
consuma una parte della capacità del backend, come nei sistemi reali. Così il guasto è
**metastabile**: un picco di traffico manda il backend oltre soglia e, con i retry senza budget,
il backend **resta giù anche quando il traffico torna normale**, finché non si cambia pipeline.
La dashboard ha un pulsante "Picco di traffico" che moltiplica le richieste per alcuni secondi e
poi torna al valore dello slider.

**`Lab.Dashboard`** (Blazor, interattività server). Contiene:

- Il **generatore di carico**: N richieste al secondo a ciclo aperto (non aspetta le risposte),
  regolabili da slider.
- Le **pipeline** tra cui scegliere (leva 1), ognuna un `HttpClient` con nome:
  `Nessuna`, `Solo retry`, `Solo retry + budget`, `Standard`, `Standard + budget`.
  Le due coppie con e senza budget permettono un confronto pulito: nella coppia "solo retry" si
  vede l'effetto del budget da solo, nella coppia "standard" si vede come convive con il circuit breaker.
- Un handler contatore sotto la pipeline, che conta i **tentativi reali** che partono verso il backend.
- La **pagina**: le due leve, lo slider delle richieste al secondo, e i grafici aggiornati circa una
  volta al secondo, disegnati in SVG da Razor (nessuna libreria JS):
  - esito per l'utente al secondo: riuscite / fallite / rifiutate dalla pipeline;
  - latenza percepita (mediana e p95);
  - **moltiplicatore di carico**: tentativi reali verso il backend diviso richieste dell'utente;
  - stato del circuit breaker e contatore dei retry negati dal budget.
- Testi brevi accanto ai grafici che dicono cosa guardare nello scenario corrente.

Scenari che il lab deve rendere evidenti (sono il criterio di riuscita):

1. *Errori transitori, nessuna pipeline* → l'utente vede gli errori. *Con retry* → spariscono.
2. *Lento, nessuna pipeline* → le latenze esplodono. *Standard* → il timeout taglia.
3. *Giù, solo retry* → il backend riceve un multiplo del carico. *Standard* → il circuito si apre e il carico crolla.
4. *Sovraccarico + picco di traffico, solo retry* → finito il picco il backend resta giù, tenuto
   giù dai retry. *Solo retry + budget* → l'amplificazione resta limitata e il backend si riprende da solo.

**Telemetria del lab**: tracing e metriche ASP.NET Core e `HttpClient`, meter `Polly` arricchito con
`AddResilienceEnricher()` e `RequestMetadata`, exporter OTLP. Una metrica custom del lab
(richieste per esito) scritta con le novità 11.0: metrica source-generated con `Description` sugli
attributi e tag tipizzati (`bool` per l'esito, numerico per i tentativi, stringa per pipeline e guasto).

## 4. `04-html/`

Pagine HTML autonome (un file ciascuna, CSS e JS inline, nessuna risorsa esterna), in italiano,
pensate per il proiettore: testo grande, alto contrasto, tema chiaro e scuro.

- **`01-anatomia.html`**: la pipeline standard come strati concentrici attraversati dalla richiesta,
  nell'ordine reale: rate limiter → timeout totale → retry → circuit breaker → timeout per tentativo.
  Cliccando uno strato: cosa fa, valori di default, perché sta in quella posizione.
- **`02-simulatore.html`**: si sceglie uno scenario (tutto ok, errore transitorio, servizio lento,
  servizio giù, troppe richieste) e si guarda la richiesta animata attraversare gli strati, con una
  linea del tempo dei tentativi. Avanzamento passo-passo oppure automatico.
- **`index.html`**: indice con i link alle due pagine.

I valori di default mostrati vanno verificati sulla versione 11.0.1 prima di scriverli.

## Lasciato a chi implementa

- Nomi esatti di classi, porte, endpoint; palette e dettagli grafici di HTML e dashboard.
- Taratura dei numeri del lab (capacità del backend, soglie, finestre) perché i quattro scenari
  risultino evidenti a 20–200 richieste al secondo.
- Versioni dei pacchetti OpenTelemetry (le ultime stabili compatibili con `net11.0`).
- `FakeTimeProvider` oppure ritardi brevi nei test, dopo verifica.
- Se un'API sperimentale 11.0 si rivela diversa da quanto descritto qui, vale l'API reale del
  pacchetto 11.0.1; lo scostamento va segnalato nel README.

## Già verificato sul pacchetto 11.0.1 (cache NuGet locale)

- Esistono `HttpRetryBudgetOptions` (`RetryRatio`, `SamplingDuration`, `MinimumThroughput`),
  `AddRetryWithBudget(ResiliencePipelineBuilder<HttpResponseMessage>, HttpRetryStrategyOptions)`,
  `UseBudgetedRetries()` sia sul builder standard sia su `HttpRetryStrategyOptions`,
  `HttpRetryStrategyOptions.RetryBudget`, `OnRetryBudgetExhaustedArguments.AttemptNumber`.
- `CounterAttribute`, `HistogramAttribute`, `GaugeAttribute` (anche generici) hanno la proprietà
  `Description`; il generatore `Microsoft.Gen.Metrics` è dentro `Microsoft.Extensions.Telemetry.Abstractions`.
- Il Polly transitivo è **8.4.2** (`Polly.Extensions`, `Polly.RateLimiting`): il chaos di
  `Polly.Simmy` è già presente in quella versione.

## Ordine di costruzione

`01-pipelines` → `03-lab` → `02-chaos-testing` → `04-html`. Se il tempo stringe si taglia dal fondo.

## Verifica

- `dotnet build` pulito delle tre solution; `dotnet test` verde su `02-chaos-testing`.
- Ogni console di `01-pipelines` e `ChaosDemo` eseguita almeno una volta, con e senza collector OTLP.
- Lab avviato e i quattro scenari osservati nel browser.
- Pagine HTML aperte nel browser in tema chiaro e scuro.
- Ricerca nei `.csproj`: nessun `PackageReference` che inizi per `Polly`.
