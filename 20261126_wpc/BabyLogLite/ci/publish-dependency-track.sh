#!/usr/bin/env bash
set -euo pipefail

: "${DT_API_KEY:?Configura il secret BABYLOG_LITE_DT_API_KEY}"
api="${DT_URL%/}/api/v1"
auth="X-Api-Key: $DT_API_KEY"

for variant in chiseled standard; do
  project="babylog-lite-$variant"
  if [[ "$variant" == chiseled ]]; then
    project=babylog-lite
  fi
  response=$(curl -fsS --max-time 30 -H "$auth" \
    -F "projectName=$project" -F "projectVersion=$DemoVersion" \
    -F 'autoCreate=true' -F "bom=@.artifacts/sbom/merged-$variant.json;type=application/json" "$api/bom")
  token=$(jq -er '.token | strings | select(length > 0)' <<<"$response")

  vex="security/vex-$DemoVersion-$variant.json"
  if [[ "$DemoVersion-$variant" == 2.0.0-chiseled && ! -f "$vex" ]]; then
    vex=security/vex.json
  fi
  if [[ ! -f "$vex" ]]; then
    continue
  fi

  for ((attempt = 1; attempt <= 30; attempt++)); do
    status=$(curl -fsS --max-time 10 -H "$auth" "$api/bom/token/$token")
    if jq -e '.processing == false' <<<"$status" >/dev/null; then
      curl -fsS --max-time 30 -H "$auth" \
        -F "projectName=$project" -F "projectVersion=$DemoVersion" \
        -F "vex=@$vex;type=application/json" "$api/vex"
      break
    fi
    sleep 2
  done
  if ((attempt > 30)); then
    echo "Dependency-Track sta ancora elaborando lo SBOM di $project." >&2
    exit 1
  fi
done
