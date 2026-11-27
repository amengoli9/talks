#!/usr/bin/env bash
set -euo pipefail

dotnet tool restore --configfile nuget.config
dotnet tool run dotnet-CycloneDX -- BabyLogLite.Api/BabyLogLite.Api.csproj \
  --disable-package-restore --output .artifacts/sbom --filename app.json \
  --output-format Json --spec-version 1.6 \
  --set-name babylog-lite-app --set-version "$DemoVersion"

archive="$RUNNER_TEMP/trivy_0.76.2_Linux-64bit.tar.gz"
curl -fsSL --retry 3 -o "$archive" \
  https://github.com/aquasecurity/trivy/releases/download/v0.76.2/trivy_0.76.2_Linux-64bit.tar.gz
printf '%s  %s\n' bc0fc726e017b8927a62b2d3531d7a84ee01769daf5c99ed866dced54089fdbf "$archive" | sha256sum -c
tar -xzf "$archive" -C "$RUNNER_TEMP" trivy

cli="$RUNNER_TEMP/cyclonedx"
curl -fsSL --retry 3 -o "$cli" \
  https://github.com/CycloneDX/cyclonedx-cli/releases/download/v0.33.1/cyclonedx-linux-x64
printf '%s  %s\n' bfc8b2538da86fe239bc53658bbb63c1c8c510a293c1e6891aa5bea5d3c58746 "$cli" | sha256sum -c
chmod +x "$cli"

for variant in chiseled standard; do
  "$RUNNER_TEMP/trivy" image --image-src docker --skip-dirs /app \
    --format cyclonedx --output ".artifacts/sbom/image-$variant.json" "babylog-lite:$DemoVersion-$variant"
  "$cli" merge --input-files .artifacts/sbom/app.json ".artifacts/sbom/image-$variant.json" \
    --output-file ".artifacts/sbom/merged-$variant.json" --output-format json --output-version v1_6 \
    --hierarchical --name "babylog-lite-$variant" --version "$DemoVersion"
  "$cli" validate --input-file ".artifacts/sbom/merged-$variant.json" --input-version v1_6 --fail-on-errors
done
