# Appunti: Supply Chain Security in .NET (SBOM, vulnerabilità, DevOps)

Riassunto di tutte le decisioni e dei concetti emersi nella preparazione del talk (45'). Pensato per studio e ripasso.

> **Da verificare sempre:** nomi di opzioni, versioni di tool e action cambiano spesso. Ogni punto marcato *(verifica)* va provato su un repo di prova prima del talk.

---

## 1. Architettura scelta (la "storia" in una figura)

```
                 ┌──────────────── APP (.NET) ────────────────┐
  restore --locked-mode ──► NuGet Audit = GATE app
  build / test
  dotnet CycloneDX ──────► sbom/app.json
                 └────────────────────────────────────────────┘
                 ┌──────────── IMMAGINE (Docker) ─────────────┐
  docker build (chiseled)
  trivy image --skip-dirs /app ► sbom/image.json
  trivy image (HIGH,CRITICAL, --ignore-unfixed) = GATE immagine
                 └────────────────────────────────────────────┘
  cyclonedx merge --hierarchical ► sbom/merged.json
  upload su Dependency-Track (+ VEX CycloneDX)
```

**Decisioni prese**
- Gate **separati**: NuGet Audit per l'app, Trivy per l'immagine.
- SBOM **unificato** (merge gerarchico) solo per l'inventario in Dependency-Track.
- Trivy **non guarda `/app`** (`--skip-dirs`): evita duplicati, l'app è già coperta da NuGet Audit.
- Firma/attestation **tolte dal talk**; al loro posto un blocco sul **CRA**.
- Falsi positivi e non sfruttabili: **VEX in formato CycloneDX** gestito su DT; `NuGetAuditSuppress` per il gate dell'app.
- Demo extra: confronto **chiseled vs standard**.
- Grype **fuori** dalla pipeline (Trivy unico scanner).

---

## 2. Concetti base

- **Dipendenze transitive:** la vera superficie d'attacco. Non scrivi il 90% del codice che esegui.
- **SBOM:** inventario di cosa c'è dentro il software. Valore vero: puoi **ri-scansionarlo domani** senza ricostruire.
- **CycloneDX** (ECMA-424) vs **SPDX** (ISO/IEC 5962): stessi scopi, due standard.
- **purl / CPE:** identificatori dei pacchetti. Un match CPE sbagliato è fonte classica di falsi positivi.
- **CVE / GHSA / OSV / NVD:** identificativi e database delle vulnerabilità.
- **EPSS** (probabilità di sfruttamento) e **CISA KEV** (vulnerabilità già sfruttate): per prioritizzare.
- **VEX:** dichiarazione machine-readable "questa CVE ci riguarda davvero?". Stati: `not_affected`, `affected`, `fixed`, `under_investigation` (in CycloneDX anche `false_positive`, `exploitable`, `in_triage`, `resolved`).
- **SBOM vs VEX:** lo SBOM dice *cosa c'è dentro*, il VEX dice *se la vulnerabilità conta*.

---

## 3. Gate dell'app: NuGet Audit

```xml
<NuGetAudit>true</NuGetAudit>
<NuGetAuditMode>all</NuGetAuditMode>      <!-- include le transitive -->
<NuGetAuditLevel>moderate</NuGetAuditLevel>
<WarningsAsErrors>$(WarningsAsErrors);NU1902;NU1903;NU1904</WarningsAsErrors>
```
- NU1901-1904 = low, moderate, high, critical. Promuoverli a errore blocca `restore`/`build` senza script.
- Dal .NET 10 `all` dovrebbe essere il default *(verifica)*.
- Controllo manuale: `dotnet list package --vulnerable --include-transitive`.
- **Eccezione documentata:**
  ```xml
  <!-- CVE-2026-0000: usiamo solo il serializzatore JSON. Revisione: 2027-03-01 -->
  <NuGetAuditSuppress Include="https://github.com/advisories/GHSA-xxxx-xxxx-xxxx" />
  ```
  Versione minima di SDK/NuGet per `NuGetAuditSuppress` *(verifica)*.
- **Limite:** guarda solo pacchetti NuGet, non OS, runtime nativo o container.

## 4. Difese complementari (a freddo)

- **Lockfile:** `RestorePackagesWithLockFile=true` + `dotnet restore --locked-mode` in CI (niente aggiornamenti silenziosi).
- **Dependency confusion:** Package Source Mapping in `nuget.config` + `<clear />`. Vince il pattern più specifico; pacchetto senza match = nessun restore (fail closed). Complementare: Reserved ID Prefix su nuget.org.
- **Trusted signers:** `signatureValidationMode=require` + `dotnet nuget trust source nuget.org` (genera il blocco senza copiare fingerprint). Introdurre gradualmente.
- Frase: *le firme dicono **chi** ha pubblicato, il mapping dice **da dove** scaricare.*

---

## 5. Immagine Docker

- NuGet Audit **non basta**: l'immagine ha OS base, runtime e librerie native.
- **Trivy** come gate e come generatore di SBOM dell'immagine:
  ```bash
  trivy image --format cyclonedx --skip-dirs /app -o sbom/image.json myapp:TAG
  trivy image --skip-dirs /app --severity HIGH,CRITICAL --ignore-unfixed --exit-code 1 myapp:TAG
  ```
- `--ignore-unfixed`: evita di bloccare su CVE senza fix, prima causa di gate disattivati.
- **Perché `--skip-dirs /app` e non `--pkg-types os`:** il runtime .NET viene rilevato dai `.deps.json` e va controllato (sono CVE del runtime, non della tua app).
- **Attenzione:** se pubblichi *self-contained* il runtime sta in `/app` e con `--skip-dirs /app` non lo controlli più. Verifica anche il path e la sintassi *(verifica)*.
- La maggior parte dei finding viene dalla **base**: il fix tipico è aggiornare/cambiare l'immagine base, non un bump NuGet.
- **Rebuild schedulato** settimanale (l'OS riceve patch che il repo non vede) e pin per digest con Renovate/Dependabot.

### Chiseled vs standard (demo)
- Chiseled: niente shell, niente package manager, utente non-root, meno pacchetti = meno CVE e meno rumore.
- Confronti: dimensione (`docker images`), n. componenti dello SBOM (`jq '.components | length'`), n. vulnerabilità, e `docker run --entrypoint sh` (con chiseled fallisce: momento wow).
- Costi: niente `docker exec` per debug; le varianti base non hanno ICU/tzdata (serve la variante *extra* o globalizzazione invariante).
- **Non promette zero CVE.** I numeri cambiano ogni giorno: lancia i comandi il giorno prima e tieni screenshot.

---

## 6. Unire gli SBOM e Dependency-Track

```bash
./cyclonedx merge --input-files sbom/app.json sbom/image.json \
  --output-file sbom/merged.json --hierarchical --name myapp --version $TAG
```
- **Hierarchical** (consigliato): sotto il componente radice restano distinti app e immagine; in DT vedi da dove arriva ogni finding. Opzioni esatte con `cyclonedx merge --help` *(verifica)*.
- I gate restano **prima** del merge: il merge serve solo a DT.
- Upload: `POST /api/v1/bom` (multipart, `X-Api-Key`, `autoCreate=true`).
- Alternativa: gerarchia di progetti in DT (`parentName`/`parentVersion`), ma due VEX da gestire.
- Momento wow: *Affected projects* su una CVE = "chi usa questa libreria?" in un click.

---

## 7. Falsi positivi e non sfruttabili

**Principio:** la pipeline non decide mai se una CVE è sfruttabile. Lo decide **una persona, una volta, per iscritto, via PR**; la decisione vive in un file nel repo che la pipeline rilegge a ogni build.

**Tre casi**
1. **Vero positivo** → fix/bump.
2. **Falso positivo del tool** (match sbagliato) → correggi o sopprimi.
3. **Presente ma non sfruttabile** → VEX `not_affected` + giustificazione.

**Flusso:** gate rosso → triage (match corretto? fix disponibile? codice raggiunto?) → fix oppure eccezione in PR → gate verde.

**Dove vivono le eccezioni**
| Livello | Dove | Note |
|---|---|---|
| App (NuGet) | `NuGetAuditSuppress` | Con motivo e data di revisione nel commento |
| Immagine | `.trivyignore` (o `--vex`) | Solo OS e runtime |
| Inventario/dashboard | VEX **CycloneDX** su DT | `POST /api/v1/vex` |

- **DT importa VEX CycloneDX, non OpenVEX** *(verifica)*. Carica prima lo SBOM, poi il VEX. Il campo `affects.ref` deve combaciare con il `bom-ref` nello SBOM **unito**: scrivi il VEX guardando `merged.json`.
- La stessa decisione può stare in due posti (suppress + VEX): per la demo è accettabile; evoluzione futura = generare il VEX dalle eccezioni.

**Regole pragmatiche**
- Blocca su **high/critical**, warning sul resto.
- Prioritizza con **EPSS** e **KEV**.
- Ogni eccezione **scade** (data di revisione + controllo schedulato).
- Revisione obbligatoria (CODEOWNERS al team sicurezza).
- `not_affected` solo se verificato; altrimenti `under_investigation`.
- Ri-scansione periodica: una CVE nuova può rendere falsa una decisione vecchia.

---

## 8. CRA (Cyber Resilience Act)

- Regolamento (UE) 2024/2847, in vigore dal 10 dicembre 2024.
- **Obblighi di segnalazione** (vulnerabilità sfruttate e incidenti gravi): dal **11 settembre 2026**, quindi già attivi.
- **Applicazione completa**: **11 dicembre 2027**. Qui rientrano gli **SBOM leggibili da macchina**.
- Le segnalazioni valgono anche per prodotti già sul mercato.
- Il software open source non monetizzato è fuori dal CRA: se vendi un prodotto con dipendenze OSS, il fabbricante sei tu.
- Aggancio con il talk: per segnalare serve sapere se contieni quel componente → SBOM.
- CRA = sicurezza dei *prodotti*; NIS2 = sicurezza delle *organizzazioni*.
- Inquadramento, non consulenza legale: rimanda alle fonti ufficiali.

---

## 9. Attestation (fuori dal talk, utile per le domande)

- Dichiarazione **firmata** su un artefatto: quale workflow, repo e commit l'ha prodotto (provenienza).
- GitHub: OIDC → Sigstore Fulcio → log Rekor; `actions/attest-build-provenance`, `actions/attest-sbom`; verifica con `gh attestation verify`. Corrisponde a SLSA Build L2 (L3 con reusable workflow). Repo privati: serve Enterprise Cloud.
- **Non confondere:** attestation = *come* è stato costruito; firma NuGet = *chi* ha pubblicato; scansione = *cosa* c'è dentro. La provenienza non prova l'assenza di vulnerabilità.
- Azure DevOps non ha un equivalente nativo: cosign con chiave in Key Vault, o Notation per i container *(verifica)*.

---

## 10. GitHub vs Azure DevOps

- I comandi sono identici (NuGet Audit, Trivy, CycloneDX, DT): *la sicurezza sta nei comandi, non nella piattaforma*.
- Secret: in ADO vanno mappati esplicitamente in `env` negli step `script`.
- Aggiornamenti automatici: Dependabot (GitHub) vs Renovate (ADO).
- Il file `azure-pipelines.yml` già prodotto è della versione precedente (senza Trivy/merge/VEX): da allineare se serve.
- Consiglio: evoluzione completa dal vivo su GitHub, su ADO solo YAML finale.

**Evoluzione della pipeline** (tag Git `step-1`…`step-4`): 1 baseline → 2 gate (locked + NuGet Audit) → 3 immagine + SBOM + Trivy → 4 merge + DT + VEX.

---

## 11. Bug corretto in corso d'opera

Nel workflow GitHub l'`env` definito a livello di step non è visibile nell'`if` dello stesso step: `DT_URL` va definito a **livello workflow**. Già sistemato nei file nuovi.

## 12. Checklist "da verificare prima del talk"

- [ ] `NuGetAuditSuppress`: versione minima SDK/NuGet
- [ ] Sintassi e path di `trivy --skip-dirs` sull'immagine reale
- [ ] Opzioni di `cyclonedx merge` e validità del file unito
- [ ] DT: import del VEX CycloneDX e match `bom-ref`
- [ ] Tag e proprietà per chiseled (`ContainerFamily` se usi `PublishContainer`)
- [ ] Versioni pinned di Trivy e CycloneDX CLI
- [ ] Numeri della demo chiseled salvati + screenshot di backup

## 13. Da studiare

- **Fondamenti:** NTIA *Minimum Elements for an SBOM*, CISA SBOM guidance, EO 14028
- **Normativa:** CRA (date, art. 14, Annex I), NIS2
- **Formati:** CycloneDX, SPDX, purl, CPE, VEX (OpenVEX, CSAF, CycloneDX VEX)
- **Dati:** NVD, GitHub Advisory, OSV, EPSS, CISA KEV
- **Supply chain:** SLSA, in-toto, Sigstore, OpenSSF Scorecard; casi reali SolarWinds, Log4Shell, xz-utils, typosquatting NuGet
- **.NET/NuGet:** Package Source Mapping, lockfile, trusted signers, Central Package Management, reproducible builds
- **Container:** immagini chiseled/distroless, pin per digest, Trivy
- **Tool:** Dependency-Track, Trivy, CycloneDX CLI, Dependabot/Renovate
