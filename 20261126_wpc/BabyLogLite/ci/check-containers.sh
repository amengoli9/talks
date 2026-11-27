#!/usr/bin/env bash
set -euo pipefail

case "$DemoVersion" in
  0.8.0) base_tag=8.0.3-jammy ;;
  1.0.0|1.1.0) base_tag=10.0-noble ;;
  2.0.0) base_tag=11.0-resolute ;;
  *) echo "Versione BabyLog Lite sconosciuta: $DemoVersion" >&2; exit 1 ;;
esac

base=mcr.microsoft.com/dotnet/aspnet:$base_tag

docker build --pull --build-arg "BASE_IMAGE=$base-chiseled" \
  --build-arg "PUBLISH_DIR=.artifacts/publish/$DemoVersion" \
  --label "org.opencontainers.image.revision=$GITHUB_SHA" \
  --tag "babylog-lite:$DemoVersion-chiseled" .
docker build --pull --build-arg "BASE_IMAGE=$base" \
  --build-arg "PUBLISH_DIR=.artifacts/publish/$DemoVersion" \
  --label "org.opencontainers.image.revision=$GITHUB_SHA" \
  --tag "babylog-lite:$DemoVersion-standard" .
docker image ls --filter "reference=babylog-lite:$DemoVersion-*"

for variant in chiseled standard; do
  (
    echo "Prova HTTP e SQLite sul container $variant"
    container=$(docker run --detach --rm --publish 127.0.0.1::8080 "babylog-lite:$DemoVersion-$variant")
    response=$(mktemp)
    trap 'rm -f -- "$response"; docker logs "$container" || true; docker stop "$container" >/dev/null || true' EXIT
    endpoint="http://$(docker port "$container" 8080/tcp)/feedings"

    curl -fsS --max-time 5 --retry 10 --retry-all-errors --retry-delay 1 --output "$response" "$endpoint"
    jq -e '. == []' "$response"
    feeding_id=$(curl -fsS --max-time 5 "$endpoint" -H 'Content-Type: application/json' \
      --data '{"milliliters":120}' | jq -er '.id')
    curl -fsS --max-time 5 "$endpoint" | jq -e --arg id "$feeding_id" \
      'any(.[]; .id == $id and .milliliters == 120)'
  )
done
