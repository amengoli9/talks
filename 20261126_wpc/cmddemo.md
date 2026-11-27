## Preparazione prima della demo

Esegui questo blocco in PowerShell dalla cartella che contiene `cmddemo.md` o da `BabyLogLite`, con l’SDK .NET 11 installato e Docker Desktop in modalità Linux. Usa la stessa sessione PowerShell per i quattro comandi della demo.

```powershell
if (!(Test-Path -LiteralPath .\BabyLogLite.slnx -PathType Leaf)) {
    Set-Location -LiteralPath .\BabyLogLite -ErrorAction Stop
}

$project = (Get-Location).Path
$out = (New-Item -ItemType Directory -Force .artifacts/demo-sbom).FullName
$image = 'babylog-lite:2.0.0-demo'
$sdkMounts = @('--mount', "type=bind,source=$project,target=/work")
$trust = ''
$ca = Get-Item ../.artifacts/containers/host-trust.pem -ErrorAction Ignore
if ($ca) {
    $sdkMounts += @('--mount', "type=bind,source=$($ca.FullName),target=/host-trust.pem,readonly")
    $trust = 'cat /etc/ssl/certs/ca-certificates.crt /host-trust.pem >/tmp/babylog-certs.pem && export SSL_CERT_FILE=/tmp/babylog-certs.pem && '
}
$sdk = @('run', '--rm') + $sdkMounts + @(
    '-e', 'DOTNET_CLI_HOME=/work/.artifacts/dotnet-cli',
    '-e', 'NUGET_PACKAGES=/work/.artifacts/nuget-linux',
    '-w', '/work', 'mcr.microsoft.com/dotnet/sdk:11.0'
)
$outputMount = "type=bind,source=$out,target=/sbom"
$cyclonedx = @('run', '--rm', '--mount', $outputMount, 'cyclonedx/cyclonedx-cli:0.33.1')

docker @sdk sh -ec ($trust + 'dotnet restore BabyLogLite.slnx --locked-mode --configfile nuget.config && ' +
    'dotnet publish BabyLogLite.Api -c Release --no-restore -o .artifacts/publish/demo')
if ($LASTEXITCODE -ne 0) { throw "Preparazione del publish Linux fallita (exit code $LASTEXITCODE)." }

# Ripristina gli asset di NuGet con i percorsi locali usati da CycloneDX.
dotnet restore BabyLogLite.Api/BabyLogLite.Api.csproj --locked-mode --configfile nuget.config
if ($LASTEXITCODE -ne 0) { throw "Restore NuGet locale fallito (exit code $LASTEXITCODE)." }
dotnet tool restore --configfile nuget.config
if ($LASTEXITCODE -ne 0) { throw "Restore del tool CycloneDX fallito (exit code $LASTEXITCODE)." }
```

## Demo

### 1. Genera l’SBOM applicativa con CycloneDX

```powershell
dotnet tool run dotnet-CycloneDX -- BabyLogLite.Api/BabyLogLite.Api.csproj `
    --disable-package-restore --output .artifacts/demo-sbom --filename app.json `
    --output-format Json --spec-version 1.6 --set-name babylog-lite-app --set-version 2.0.0
```

### 2. Costruisci l’immagine chiseled

```powershell
docker build --build-arg PUBLISH_DIR=.artifacts/publish/demo -t $image .
```

### 3. Genera l’SBOM dell’immagine con Trivy

```powershell
docker run --rm --mount $outputMount `
    --mount type=bind,source=/var/run/docker.sock,target=/var/run/docker.sock `
    aquasec/trivy:0.76.2 image --image-src docker --skip-dirs /app `
    --format cyclonedx --output /sbom/image-chiseled.json $image
```

### 4. Unisci le due SBOM

```powershell
docker @cyclonedx merge --input-files /sbom/app.json /sbom/image-chiseled.json `
    --output-file /sbom/merged-chiseled.json --output-format json --output-version v1_6 `
    --hierarchical --name babylog-lite-chiseled --version 2.0.0
```

## Dopo la demo

Puoi validare il risultato e aprirlo nel viewer con Node.js.

```powershell
docker @cyclonedx validate --input-file /sbom/merged-chiseled.json --input-version v1_6 --fail-on-errors
if ($LASTEXITCODE -ne 0) { throw "Validazione CycloneDX fallita (exit code $LASTEXITCODE)." }
node ../scripts/build-sbom-viewer.mjs --sbom-dir .artifacts/demo-sbom
if ($LASTEXITCODE -ne 0) { throw "Generazione del viewer fallita (exit code $LASTEXITCODE)." }
Start-Process ./.artifacts/demo-sbom/sbom-viewer.html
```

## CVE da cercare in Dependency-Track

Per `CVE-2026-42191` (exporter OTLP di OpenTelemetry), cerca l’advisory GitHub:

```text
GHSA-4625-4j76-fww9
```

In **Affected Projects** compaiono `babylog-lite` e `babylog-lite-standard`, entrambi alla `0.8.0`. Il record NVD `GHSA-2m69-gcr7-jv3q` mostra `0` progetti.
