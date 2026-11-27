[CmdletBinding()]
param()

. "$PSScriptRoot/../security/common.ps1"
$lite = Join-Path $SecurityRoot 'BabyLogLite'
$evidence = Join-Path $lite '.artifacts/evidence'
$output = Join-Path $SecurityRoot '.artifacts/sbom-viewer-lite'
$database = (Resolve-Path (Join-Path $SecurityRoot '.artifacts/sbom-refresh-trivy/db')).Path
$bases = @{
    '0.8.0' = 'mcr.microsoft.com/dotnet/aspnet:8.0.3-jammy-chiseled-extra'
    '1.0.0' = 'mcr.microsoft.com/dotnet/aspnet:10.0.15-noble-chiseled-extra'
    '1.1.0' = 'mcr.microsoft.com/dotnet/aspnet:10.0.15-noble-chiseled-extra'
    '2.0.0' = 'mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled-extra'
}
foreach ($version in ($bases.Keys | Sort-Object)) {
    $image = "babylog-lite:$version-chiseled-extra"
    Invoke-Checked docker @(
        'build', '--platform', 'linux/amd64', '--build-arg', "BASE_IMAGE=$($bases[$version])",
        '--build-arg', "PUBLISH_DIR=.artifacts/publish/sbom-refresh/$version", '--tag', $image, $lite
    )
    $destination = New-Item -ItemType Directory -Force -Path (Join-Path $output $version)
    $mount = "type=bind,source=$($destination.FullName),target=/output"
    $trivy = @(
        'run', '--rm', '--mount', $mount,
        '--mount', 'type=bind,source=/var/run/docker.sock,target=/var/run/docker.sock',
        '--mount', "type=bind,source=$database,target=/root/.cache/trivy/db,readonly",
        $TrivyImage, 'image', '--image-src', 'docker', '--skip-dirs', '/app', '--skip-db-update', '--skip-java-db-update'
    )
    Invoke-Checked docker ($trivy + @('--format', 'cyclonedx', '--output', '/output/image-chiseled-extra.json', $image))
    Invoke-Checked docker ($trivy + @(
        '--scanners', 'vuln', '--severity', 'HIGH,CRITICAL', '--ignore-unfixed',
        '--format', 'json', '--output', '/output/trivy-chiseled-extra.json', $image
    ))
    $appMount = "type=bind,source=$(Join-Path $evidence $version),target=/evidence,readonly"
    $cli = @('run', '--rm', '--mount', $mount, '--mount', $appMount, 'cyclonedx/cyclonedx-cli:0.33.1')
    Invoke-Checked docker ($cli + @(
        'merge', '--input-files', '/evidence/app.json', '/output/image-chiseled-extra.json',
        '--output-file', '/output/merged-chiseled-extra.json', '--output-format', 'json',
        '--output-version', 'v1_6', '--hierarchical', '--name', 'babylog-lite-chiseled-extra', '--version', $version
    ))
    Invoke-Checked docker ($cli + @(
        'validate', '--input-file', '/output/merged-chiseled-extra.json', '--input-version', 'v1_6', '--fail-on-errors'
    ))
}
Invoke-Checked node @("$PSScriptRoot/build-sbom-viewer.mjs")
