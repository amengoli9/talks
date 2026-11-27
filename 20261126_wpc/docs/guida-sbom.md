# Genera uno SBOM per il tuo progetto .NET

Laboratorio dopo la sessione WPC. Uno SBOM (*Software Bill of Materials*) è l’inventario dei componenti di una release. Con BabyLogLite vedrai quali pacchetti risolve NuGet e quali componenti Trivy rileva nell’immagine che distribuisci. Poi potrai ripetere gli stessi passaggi sul tuo progetto.

## 1. Genera lo SBOM dell’app

Dalla cartella della sessione apri PowerShell 7. Per BabyLogLite servono l’SDK indicato in [`global.json`](../BabyLogLite/global.json) e il runtime .NET 8 per CycloneDX .NET 6.3.1. Per il passaggio sui container serve Docker in modalità Linux. [Pacchetto CycloneDX .NET](https://www.nuget.org/packages/CycloneDX/6.3.1)

```powershell
Set-Location BabyLogLite
dotnet tool restore --configfile nuget.config
dotnet restore BabyLogLite.Api/BabyLogLite.Api.csproj -p:Configuration=Release --locked-mode --configfile nuget.config
dotnet tool run dotnet-CycloneDX -- BabyLogLite.Api/BabyLogLite.Api.csproj `
    --configuration Release --disable-package-restore --output .artifacts/guida-sbom `
    --filename app.json --output-format Json --spec-version 1.6 `
    --set-name babylog-lite-app --set-version 2.0.0
```

Apri `.artifacts/guida-sbom/app.json` e cerca `SQLite` in `components`. In BabyLogLite 2.0.0 trovi il pacchetto `SQLite` alla versione `3.53.4`, con PURL `pkg:nuget/SQLite@3.53.4`. Il PURL identifica il pacchetto. In `dependencies` puoi seguire i riferimenti per vedere quali componenti lo richiedono.

## 2. Genera lo SBOM dell’immagine

Continua nello stesso terminale. Il Dockerfile di BabyLogLite copia il risultato di `dotnet publish` in `/app`. Nella demo Trivy esclude quella directory per inventariare la base Ubuntu e il runtime .NET. Lo SBOM NuGet del primo passaggio fornisce l’inventario applicativo. [Dockerfile di BabyLogLite](../BabyLogLite/Dockerfile) · [SBOM con Trivy](https://trivy.dev/docs/latest/guide/supply-chain/sbom/)

```powershell
$image = 'babylog-lite:2.0.0-guida-sbom'
$out = (Get-Item .artifacts/guida-sbom).FullName
$mount = "type=bind,source=$out,target=/sbom"

dotnet publish BabyLogLite.Api/BabyLogLite.Api.csproj -c Release --no-restore -o .artifacts/publish/guida-sbom
docker build --build-arg PUBLISH_DIR=.artifacts/publish/guida-sbom -t $image .
docker run --rm --mount $mount `
    --mount type=bind,source=/var/run/docker.sock,target=/var/run/docker.sock `
    aquasec/trivy:0.76.2 image --image-src docker --skip-dirs /app `
    --format cyclonedx --output /sbom/image-chiseled.json $image
```

## 3. Unisci e valida gli inventari

Usa il merge se vuoi consegnare un solo JSON. `--hierarchical` conserva app e immagine come due rami. La validazione controlla la conformità al formato CycloneDX 1.6. [CycloneDX CLI](https://github.com/CycloneDX/cyclonedx-cli)

```powershell
$cli = @('run', '--rm', '--mount', $mount, 'cyclonedx/cyclonedx-cli:0.33.1')
docker @cli merge --input-files /sbom/app.json /sbom/image-chiseled.json `
    --output-file /sbom/merged-chiseled.json --output-format json --output-version v1_6 `
    --hierarchical --name babylog-lite-chiseled --version 2.0.0
docker @cli validate --input-file /sbom/merged-chiseled.json --input-version v1_6 --fail-on-errors
```

## 4. Ripeti sul tuo progetto

1. **Scegli il progetto che rilasci.** Sostituisci `BabyLogLite.Api/BabyLogLite.Api.csproj` con il `.csproj` dell’app e imposta il nome e la versione della tua release. Usa la configurazione di build con cui la pubblichi e la configurazione NuGet del tuo repo.
2. **Fissa tool e dipendenze.** Se manca `.config/dotnet-tools.json`, crealo con `dotnet new tool-manifest`. Aggiungi CycloneDX con `dotnet tool install --local CycloneDX --version 6.3.1`. Se manca `packages.lock.json`, generalo con `dotnet restore <progetto.csproj> --use-lock-file -p:Configuration=Release`. Versiona manifest e lockfile, poi usa `dotnet tool restore` e `dotnet restore <progetto.csproj> --locked-mode -p:Configuration=Release` nelle esecuzioni successive. [Lockfile NuGet](https://learn.microsoft.com/nuget/consume-packages/package-references-in-project-files#locking-dependencies)
3. **Se rilasci un container, scansiona l’immagine che distribuisci.** Usa il tuo Dockerfile e i tuoi parametri di build. Parti dalla scansione completa togliendo `--skip-dirs /app`. Se vuoi riprodurre il merge della demo, escludi solo il percorso applicativo effettivo dopo aver verificato quali dipendenze copre lo SBOM dell’app. Per una release senza container puoi consegnare `app.json` e validarlo con lo stesso comando del passaggio 3.
4. **Automatizza il flusso in CI.** Genera e valida gli SBOM dal checkout della release, con lo stesso restore e la stessa immagine usati per pubblicarla. Conserva i JSON come artifact associati alla versione e, per i container, al digest dell’immagine. [Script SBOM di BabyLogLite](../BabyLogLite/ci/create-sboms.sh) · [Workflow della demo](../../.github/workflows/babylog-lite-supply-chain.yml)

Per fare una prova sul tuo progetto, aggiorna una dipendenza NuGet, rigenera il lockfile e lo SBOM e cerca la nuova versione in `components`. Se cambi la base del container, rigenera anche lo SBOM dell’immagine e confronta i pacchetti che rileva Trivy.
