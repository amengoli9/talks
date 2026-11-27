#!/usr/bin/env bash
set -euo pipefail

step_result() {
  case "$1" in
    success) printf 'OK' ;;
    failure) printf '**Fallito**' ;;
    *) printf 'Saltato' ;;
  esac
}

count_from_report() {
  if [[ -s "$1" ]]; then
    jq -er "$2" "$1" 2>/dev/null || printf '—'
  else
    printf '—'
  fi
}

{
  printf '## BabyLog Lite %s\n\n' "$DemoVersion"
  if [[ "$HistoricalInventory" == true ]]; then
    printf 'Versione storica. Il controllo NuGet riesce se osserva il blocco atteso per CVE-2025-6965 e completa il restore per la demo. Trivy registra i finding a scopo di confronto.\n\n'
  fi

  printf '| Passaggio | Esito |\n| --- | --- |\n'
  printf '| 1. Controlla le dipendenze NuGet | %s |\n' "$(step_result "$NUGET_RESULT")"
  printf '| 2. Compila, testa e pubblica l’app | %s |\n' "$(step_result "$APP_RESULT")"
  printf '| 3. Avvia i container e prova l’API | %s |\n' "$(step_result "$CONTAINERS_RESULT")"
  printf '| 4. Genera e valida gli SBOM | %s |\n' "$(step_result "$SBOM_RESULT")"
  printf '| 5. Controlla sistema operativo e runtime con Trivy | %s |\n' "$(step_result "$TRIVY_RESULT")"
  if [[ "$DT_RESULT" != skipped ]]; then
    printf '| Importa in Dependency-Track | %s |\n' "$(step_result "$DT_RESULT")"
  fi

  printf '\n| Immagine | Componenti nello SBOM immagine | Finding High/Critical con fix |\n| --- | ---: | ---: |\n'
  for variant in Chiseled Standard; do
    components=$(count_from_report ".artifacts/sbom/image-${variant,,}.json" '.components // [] | length')
    findings=$(count_from_report ".artifacts/sbom/trivy-${variant,,}.json" '[.Results[]?.Vulnerabilities[]?] | length')
    printf '| %s | %s | %s |\n' "$variant" "$components" "$findings"
  done

  if [[ -n "$ARTIFACT_URL" ]]; then
    printf '\n[Scarica gli SBOM e i report](%s)\n' "$ARTIFACT_URL"
  fi
} >> "$GITHUB_STEP_SUMMARY"
