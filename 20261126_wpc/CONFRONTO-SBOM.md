# Come leggere gli inventari di BabyLog

Apri **Actions → BabyLog supply chain → Summary**. Il riepilogo confronta i pacchetti NuGet per nome e versione. Scarica l’artefatto **babylog-supply-chain** per consultare i documenti originali e la matrice completa.

| Strumento | Input effettivo | Che cosa trovi nel report |
|---|---|---|
| GitHub Dependency Graph | Grafo del branch predefinito di tutto `talks`, al momento dell’esportazione | Uno SPDX con le dipendenze che GitHub riconosce, comprese quelle di altri progetti. Durante una PR il grafo può riferirsi a una revisione diversa dal checkout. |
| Microsoft SBOM Tool | Directory del publish e directory sorgente `BabyLog` per il rilevamento dei componenti | Un manifest SPDX 2.2 con informazioni su file distribuiti, hash e componenti rilevati. Il workflow valida il manifest rispetto al publish. |
| CycloneDX .NET | Progetto `BabyLog.csproj` dopo il restore | Grafo dei pacchetti NuGet risolti, incluse le dipendenze transitive. La configurazione esclude progetti di test e dipendenze di sviluppo. |
| Syft | Filesystem finale delle immagini Docker `standard` e `chiseled` costruite dallo stesso publish | Un CycloneDX per variante con i componenti riconoscibili dai catalogatori, inclusi pacchetti di sistema e .NET. La disponibilità di metadati nel filesystem influenza ciò che viene identificato. |
| Grype | Ciascuno dei due SBOM prodotti da Syft | Advisory associati ai componenti inventariati. Il risultato dipende dalla versione del database delle vulnerabilità. |
| NuGet Audit | Dipendenze dirette e transitive del progetto | Advisory NuGet applicabili alle versioni risolte. |
| CodeQL | Sorgenti supportati in `20261126_wpc` | Risultati di analisi statica consultabili in GitHub Code scanning. L’analisi gira in un workflow separato. |

## Come confrontare i pacchetti

Apri `sbom/package-matrix.csv`. Ogni riga rappresenta una Package URL con versione. Un **1** indica che lo strumento ha identificato il pacchetto, uno **0** che non lo ha elencato con quella chiave. Il confronto normalizza maiuscole e minuscole degli identificatori NuGet e trascura qualificatori e sottopercorsi delle Package URL. Due build per architetture differenti possono quindi condividere la stessa riga. I record privi di un’identità confrontabile sono disponibili in `sbom/unmatched-identifiers.csv`.

Per confrontare Microsoft e CycloneDX filtra le righe `pkg:nuget/`. Per confrontare le immagini filtra le colonne Syft e cerca le righe presenti in una sola variante. Un pacchetto presente soltanto nel grafo GitHub potrebbe appartenere a un altro talk. Una differenza richiede di verificare input e metadati nei documenti originali.

## Come leggere le vulnerabilità

Per ogni immagine consulta `security/grype-standard.json` o `security/grype-chiseled.json`. Per il progetto consulta `security/nuget-audit.json`. Il gate distingue una scansione completata che ha trovato vulnerabilità High/Critical da un errore nell’esecuzione degli strumenti. Una CVE pubblicata dopo la build può comparire riesaminando il medesimo SBOM con un database aggiornato.

## Una domanda per aprire il talk

> Domattina esce una CVE su SQLite. Quali versioni di BabyLog abbiamo in produzione? Contengono la libreria interessata? Per correggerle dobbiamo aggiornare un pacchetto NuGet o ricostruire l’immagine di base?

Mostra la matrice della demo. Microsoft SBOM Tool e Syft elencano **13 identificatori NuGet ciascuno, di cui solo 10 in comune**. Per capire se dobbiamo intervenire servono il nome del componente, la sua versione e la prova che sia arrivato nella release. [Run GitHub Actions con i report originali](https://github.com/amengoli9/talks/actions/runs/44515020653)

### Tre differenze da mostrare sullo schermo

| Riga da cercare | Che cosa è successo in BabyLog | Decisione pratica |
|---|---|---|
| `Microsoft.EntityFrameworkCore.Analyzers` | Microsoft e CycloneDX .NET vedono il pacchetto usato in compilazione. Syft non trova la sua identità NuGet nelle immagini finali. | Se un advisory riguarda l’analyzer, controlla anche l’esposizione della macchina di build. Uno strumento eseguito durante la compilazione può richiedere un aggiornamento anche se non viene distribuito. |
| `SQLitePCLRaw.lib.e_sqlite3@2.1.13` | Il restore identifica il pacchetto che trasporta SQLite. Nel publish Linux troviamo `runtimes/linux-x64/native/libe_sqlite3.so`. Nelle colonne Syft la riga NuGet vale zero. | Leggi quale prodotto e versione cita l’advisory. Verifica dai metadati del produttore quale versione della libreria contiene il pacchetto NuGet, poi cerca il binario nel digest distribuito. La versione del pacchetto e quella della libreria seguono numerazioni distinte. |
| `libssl3t64` | Syft rileva il pacchetto Ubuntu in entrambe le immagini. Entra nella release attraverso la base ASP.NET. | Per una CVE di OpenSSL consulta l’advisory Ubuntu per quella release e revisione del pacchetto. Se la versione è affetta, aggiorna la base, ricostruisci e verifica il nuovo digest. |

Per mostrare l’effetto di una scelta architetturale, apri le colonne Syft di `standard` e `chiseled`. Lo stesso publish produce immagini con **110 e 24 identificatori confrontabili**, con gli stessi 13 NuGet. Nella standard trovi anche `bash`, `apt` e `dpkg`. Prima di adottare la chiseled, verifica se sonde, script di avvio o procedure di diagnosi dipendono da quei programmi.

## Come scegliere gli strumenti su un progetto reale

1. **Formula la domanda prima della prova.** Per scegliere fra due scanner di immagini, dai a entrambi lo stesso digest e la stessa architettura. Per seguire una dipendenza dal restore alla produzione, conserva insieme commit, lock file, publish e digest. Il primo esperimento misura le differenze fra scanner. Il secondo mostra come cambia il software durante la build.
2. **Scegli tre componenti di cui puoi verificare il percorso.** Bastano una dipendenza di build, una libreria nativa e un pacchetto della base. Scrivi dove ti aspetti di trovarli. Conserva per ciascuno una prova indipendente dal conteggio, ad esempio la voce del lock file, il percorso nel publish o i metadati del pacchetto Ubuntu.
3. **Indaga le righe discordanti.** Confronta identificatore e versione. Se un componente sembra mancare, cerca anche per nome del binario e apri i record senza Package URL. Se stai confrontando CVE, annota data e versione dei database degli advisory: due scansioni dello stesso digest eseguite in giorni diversi possono produrre risultati diversi.
4. **Fai una prova di risposta a un advisory.** Chiedi a un collega di partire da un advisory reale e identificare la release coinvolta, la dipendenza da aggiornare e la prova della correzione. Annota dove ha dovuto indovinare. Quello è il punto in cui migliorare la pipeline.

**Per un servizio .NET in container**, partirei con CycloneDX .NET e NuGet Audit per risalire al pacchetto da aggiornare, più Syft e Grype sul digest di ogni immagine rilasciata. Aggiungerei Microsoft SBOM Tool quando serve verificare file e hash del publish. Userei Dependency Review nelle PR per vedere quali dipendenze introduce una modifica e Dependabot per seguire gli advisory. Terrei in CI ogni report per cui il team sa rispondere a una domanda concreta: **chi lo apre, per decidere cosa, il giorno in cui esce una CVE?**
