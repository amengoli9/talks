# BabyLog Lite

Demo di supply chain in .NET per il talk WPC. L'API registra le poppate in millilitri e le elenca dalla più recente. La versione corrente è la 2.0.0 in .NET 11.

| Progetto | Ruolo |
| --- | --- |
| `BabyLogLite.Core` | Caso d'uso `FeedingLog`, porta in ingresso `IFeedingLog` e porta in uscita `IFeedingStore` |
| `BabyLogLite.Api` | Adapter HTTP e configurazione della dependency injection |
| `BabyLogLite.Sqlite` | Adapter di persistenza che implementa `IFeedingStore` |
| `BabyLogLite.Tests` | Test del caso d'uso con uno store in memoria |

I riferimenti di API e SQLite puntano al core. L'API usa l'adapter SQLite nel composition root.

Tutte le release della demo usano Serilog per i log HTTP su console, OpenTelemetry per tracce e metriche ASP.NET Core ed Entity Framework Core per leggere e scrivere le poppate sul database SQLite esistente. Ogni release usa versioni dei pacchetti compatibili con il proprio target .NET. Per esportare la telemetria, imposta `OTEL_EXPORTER_OTLP_ENDPOINT` all'indirizzo del collector.

## Avvio da questa cartella

Serve l'SDK .NET 11 specificato in `global.json`. Esegui i comandi `dotnet` dalla cartella `BabyLogLite` per selezionare questo SDK. Dalla cartella della sessione puoi compilare con `./scripts/build-babylog-lite.ps1` in PowerShell.

```sh
dotnet restore BabyLogLite.slnx --locked-mode --configfile nuget.config
dotnet test BabyLogLite.slnx --no-restore
dotnet run --project BabyLogLite.Api --no-restore --urls http://localhost:5083
```

Apri [Registro poppate](http://localhost:5083/). Da Visual Studio, avvia il profilo **BabyLogLite.Api** con F5 e apri [BabyLogLite.Api.http](BabyLogLite.Api/BabyLogLite.Api.http). Usa **Send Request** sulle richieste GET, POST valida e POST con quantità zero. Il file usa la porta HTTP 5083 anche quando avvii da terminale. Dopo una POST da Visual Studio, premi **Aggiorna** nella pagina per vedere la poppata nello stesso registro. [File .http in Visual Studio](https://learn.microsoft.com/aspnet/core/test/http-files)

```powershell
Invoke-RestMethod -Method Post http://localhost:5083/feedings -ContentType application/json -Body '{"milliliters":120}'
Invoke-RestMethod http://localhost:5083/feedings
```

`POST /feedings` restituisce `201` con la poppata registrata. Una quantità minore o uguale a zero restituisce `400`. Il database locale è `BabyLogLite.Api/data/babylog-lite.db`.

## Demo dal vivo · Genera e mostra i tre SBOM

Esegui i blocchi nello stesso terminale PowerShell 7, dalla cartella `BabyLogLite`. Servono Docker Desktop in modalità Linux e Node.js per il viewer. Prima della sessione prepara il publish, l'immagine Chiseled della demo e il tool CycloneDX. I comandi usano il bundle CA del workspace quando è disponibile.

```powershell
$project = (Get-Location).Path
$out = (New-Item -ItemType Directory -Force .artifacts/demo-sbom).FullName
$image = 'babylog-lite:2.0.0-demo'
$sdkMounts = @('--mount', "type=bind,source=$project,target=/work")
$prepare = 'dotnet restore BabyLogLite.slnx --locked-mode --configfile nuget.config && dotnet tool restore --configfile nuget.config && dotnet publish BabyLogLite.Api -c Release --no-restore -o .artifacts/publish/demo'
$ca = Get-Item ../.artifacts/containers/host-trust.pem -ErrorAction Ignore
if ($ca) {
    $sdkMounts += @('--mount', "type=bind,source=$($ca.FullName),target=/host-trust.pem,readonly")
    $prepare = 'cat /etc/ssl/certs/ca-certificates.crt /host-trust.pem >/tmp/babylog-certs.pem && export SSL_CERT_FILE=/tmp/babylog-certs.pem && ' + $prepare
}
$sdk = @('run', '--rm') + $sdkMounts + @(
    '-e', 'DOTNET_CLI_HOME=/work/.artifacts/dotnet-cli',
    '-e', 'NUGET_PACKAGES=/work/.artifacts/nuget-linux',
    '-e', 'DOTNET_ROLL_FORWARD=Major',
    '-w', '/work', 'mcr.microsoft.com/dotnet/sdk:11.0'
)
$outputMount = "type=bind,source=$out,target=/sbom"
docker @sdk sh -c $prepare
docker build --build-arg PUBLISH_DIR=.artifacts/publish/demo -t $image .
```

**1. Genera lo SBOM dell'app.** CycloneDX .NET legge il grafo NuGet risolto dal restore. In `app.json` cerca `SQLite` e mostra la versione e il PURL del pacchetto. [CycloneDX .NET](https://github.com/CycloneDX/cyclonedx-dotnet)

```powershell
docker @sdk dotnet tool run dotnet-CycloneDX -- BabyLogLite.Api/BabyLogLite.Api.csproj `
    --disable-package-restore --output .artifacts/demo-sbom --filename app.json `
    --output-format Json --spec-version 1.6 --set-name babylog-lite-app --set-version 2.0.0
```

**2. Genera lo SBOM dell'immagine.** Trivy legge l'immagine locale. Con `--skip-dirs /app` il perimetro è la base, che include Ubuntu e il runtime .NET. [SBOM con Trivy](https://trivy.dev/docs/latest/guide/supply-chain/sbom/)

```powershell
docker run --rm --mount $outputMount `
    --mount type=bind,source=/var/run/docker.sock,target=/var/run/docker.sock `
    aquasec/trivy:0.76.2 image --image-src docker --skip-dirs /app `
    --format cyclonedx --output /sbom/image-chiseled.json $image
```

**3. Unisci e valida.** `--hierarchical` conserva app e immagine come due rami dello stesso documento. La validazione controlla il formato CycloneDX 1.6. [CycloneDX CLI](https://github.com/CycloneDX/cyclonedx-cli)

```powershell
$cyclonedx = @('run', '--rm', '--mount', $outputMount, 'cyclonedx/cyclonedx-cli:0.33.1')
docker @cyclonedx merge --input-files /sbom/app.json /sbom/image-chiseled.json `
    --output-file /sbom/merged-chiseled.json --output-format json --output-version v1_6 `
    --hierarchical --name babylog-lite-chiseled --version 2.0.0
docker @cyclonedx validate --input-file /sbom/merged-chiseled.json --input-version v1_6 --fail-on-errors
```

**4. Mostra i documenti.** In Visual Studio usa **File → Open → File** per aprire i tre JSON in `.artifacts/demo-sbom`. Nel viewer usa **Dentro la SBOM → Applicazione / Immagine / Unificata**. Il viewer carica gli stessi tre file.

```powershell
node ../scripts/build-sbom-viewer.mjs --sbom-dir .artifacts/demo-sbom
Start-Process ./.artifacts/demo-sbom/sbom-viewer.html
```

Per provare app e API sull'immagine appena inventariata, avviala sulla stessa porta del profilo Visual Studio e apri [localhost:5083](http://localhost:5083/). Se l'app è in esecuzione da Visual Studio, fermala prima di avviare il container.

```powershell
docker run --rm -p 127.0.0.1:5083:8080 $image
```

## GitHub Actions

### Da mostrare dal vivo

1. Quando il workflow è sul branch di default, apri **Actions → BabyLog Lite · Supply chain → Run workflow**. L'opzione `include_history` aggiunge le tre versioni storiche alla 2.0.0. [Avvio manuale nella documentazione GitHub](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow)
2. Apri **Summary** per mostrare l'esito dei cinque passaggi e il confronto Chiseled/Standard. Il link sotto la tabella scarica gli SBOM e i report della versione che stai mostrando.

> NuGet Audit controlla i pacchetti dell'app. Costruiamo due immagini con lo stesso binario per vedere cosa cambia nella base. Lo SBOM elenca i componenti e Trivy segnala le vulnerabilità per le quali è disponibile una correzione.

### I cinque passaggi nel workflow

1. **Controlla le dipendenze NuGet** con restore in locked mode e audit delle dipendenze dirette e transitive. Il gate blocca vulnerabilità da Moderate a Critical e fallimenti del feed di audit.
2. **Compila, testa e pubblica l'app** una volta per versione.
3. **Avvia i container e prova l'API** sulle immagini Chiseled e Ubuntu Standard. Parte dallo stesso publish, aggiorna le basi con `--pull` e verifica la scrittura e la lettura di una poppata su SQLite.
4. **Genera e valida gli SBOM**. L'inventario NuGet `app.json` si unisce a `image-<variante>.json` in `merged-<variante>.json`, validato in CycloneDX 1.6.
5. **Controlla sistema operativo e runtime con Trivy**. La scansione esclude `/app`, salva `trivy-<variante>.json` e per la 2.0.0 blocca i finding High e Critical con fix disponibile. L'artifact raccoglie gli SBOM e i report disponibili anche in caso di errore.

Il [workflow](../../.github/workflows/babylog-lite-supply-chain.yml) verifica la 2.0.0 anche ogni lunedì e su push o pull request che toccano la demo.

### Versioni della demo

| Versione | Runtime | SQLite | Risultato atteso per CVE-2025-6965 |
| --- | --- | --- | --- |
| 0.8.0 | .NET 8.0.3 su Ubuntu 22.04 | `SQLitePCLRaw.lib.e_sqlite3 2.1.6` | Presente |
| 1.0.0 | .NET 10 | `SQLitePCLRaw.lib.e_sqlite3 2.1.11` | Presente |
| 1.1.0 | .NET 10 | `SQLitePCLRaw.lib.e_sqlite3 2.1.11` | Presente |
| 2.0.0 | .NET 11 | `Microsoft.Data.Sqlite 11.0.0` con il pacchetto nativo `SQLite 3.53.4` | Assente |

Per le versioni storiche il workflow verifica prima che il gate restituisca `NU1903` per l'advisory. Poi usa `HistoricalInventory=true` per conservare l'avviso e costruire gli artefatti della demo. Trivy registra i finding storici nel report. Il profilo normale della 2.0.0 mantiene entrambi i gate bloccanti.

La 0.8.0 usa OpenTelemetry `1.15.0` ed EF Core `8.0.0`. NuGet Audit segnala advisory per `OpenTelemetry.Api`, per l'esportatore OTLP e per `Microsoft.Extensions.Caching.Memory 8.0.0`, dipendenza transitiva di EF Core. Con `HistoricalInventory=true`, il profilo 0.8.0 conserva anche i finding Moderate come avvisi per poter generare l'inventario. [OpenTelemetry.Api](https://github.com/advisories/GHSA-g94r-2vxg-569j) · [Esportatore OTLP](https://github.com/advisories/GHSA-4625-4j76-fww9) · [Cache in memoria](https://github.com/advisories/GHSA-qj66-m88j-hmgj)

La 0.8.0 fissa la base `8.0.3-jammy`. Nella prova locale del 25 novembre 2026, Trivy ha contato 41 finding High/Critical con correzione disponibile per Standard e 36 per ciascuna variante Chiseled. Di questi, 34 riguardano il runtime .NET in tutte e tre le immagini. L'advisory SQLite compare nel report NuGet Audit e in Dependency-Track.

[Advisory CVE-2025-6965](https://github.com/advisories/GHSA-2m69-gcr7-jv3q) · [Dipendenze SQLitePCLRaw](https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3/3.0.5)

### Container in locale

Dopo il restore, pubblica una volta e costruisci entrambe le immagini:

```sh
dotnet publish BabyLogLite.Api -c Release --no-restore -o .artifacts/publish/2.0.0
docker build --pull -t babylog-lite:2.0.0-chiseled .
docker build --pull --build-arg BASE_IMAGE=mcr.microsoft.com/dotnet/aspnet:11.0-resolute -t babylog-lite:2.0.0-standard .
docker image ls babylog-lite
docker run --rm -p 127.0.0.1:5083:8080 babylog-lite:2.0.0-chiseled
```

Nel container SQLite scrive in `/tmp/babylog-lite.db`. Per mantenere il database fra container, monta una directory scrivibile dall'utente dell'immagine e configura `DatabasePath` al suo interno.

Per vedere il blocco dell'audit in locale, usa `dotnet restore BabyLogLite.slnx --locked-mode --configfile nuget.config -p:DemoVersion=0.8.0`. Ripeti con `1.0.0` e `1.1.0` per confrontare l'advisory.

Per ricostruire le immagini storiche della demo da PowerShell:

```powershell
$bases = [ordered]@{ '0.8.0' = '8.0.3-jammy'; '1.0.0' = '10.0-noble'; '1.1.0' = '10.0-noble' }
foreach ($version in $bases.Keys) {
    $base = $bases[$version]
    dotnet restore BabyLogLite.slnx --locked-mode --configfile nuget.config "-p:DemoVersion=$version" -p:HistoricalInventory=true
    dotnet publish BabyLogLite.Api -c Release --no-restore "-p:DemoVersion=$version" -p:HistoricalInventory=true -o ".artifacts/publish/$version"
    docker build --pull --build-arg "BASE_IMAGE=mcr.microsoft.com/dotnet/aspnet:$base-chiseled" --build-arg "PUBLISH_DIR=.artifacts/publish/$version" -t "babylog-lite:${version}-chiseled" .
    docker build --pull --build-arg "BASE_IMAGE=mcr.microsoft.com/dotnet/aspnet:$base" --build-arg "PUBLISH_DIR=.artifacts/publish/$version" -t "babylog-lite:${version}-standard" .
}
```

## Dependency-Track e VEX

L'invio è opzionale e parte dal branch di default quando imposti la variabile `BABYLOG_LITE_DT_URL` con l'URL base del backend HTTPS e il secret `BABYLOG_LITE_DT_API_KEY`. La chiave richiede `BOM_UPLOAD` e `PROJECT_CREATION_UPLOAD`. Gli inventari usano i progetti `babylog-lite` per chiseled e `babylog-lite-standard` per Ubuntu standard, con la versione della release come `projectVersion`. Cerca `CVE-2025-6965` nella vista dei progetti interessati per vedere le release storiche.

Per dimostrare una decisione di triage verificata, aggiungi `security/vex-<versione>-<variante>.json` in formato CycloneDX e usa i riferimenti dei componenti del relativo SBOM unificato. Per la 2.0.0 chiseled è valido anche `security/vex.json`. Il workflow aspetta l'elaborazione dello SBOM e poi chiama `POST /api/v1/vex`. La chiave richiede il permesso di analisi delle vulnerabilità.

[Documentazione Dependency-Track](https://docs.dependencytrack.org/usage/cicd/) · [Import VEX](https://dependencytrack.github.io/docs/next/reference/vex-and-vdr/) · [Copertura .NET di Trivy](https://trivy.dev/docs/latest/guide/coverage/language/dotnet/) · [Immagini chiseled .NET](https://github.com/dotnet/dotnet-docker/blob/main/documentation/ubuntu-chiseled.md)
