[CmdletBinding()]
param([ValidateRange(10, 3600)][int]$MirrorTimeoutSeconds = 600)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$apiUrl = 'http://localhost:8091'
$uiUrl = 'http://localhost:8090'
$versions = '0.8.0', '1.0.0', '1.1.0', '2.0.0'
$projects = [ordered]@{ chiseled = 'babylog-lite'; standard = 'babylog-lite-standard' }
$advisory = 'GHSA-2m69-gcr7-jv3q'
$cve = 'CVE-2025-6965'

$imports = foreach ($version in $versions) {
    foreach ($variant in $projects.Keys) {
        $bom = Join-Path $root "BabyLogLite/.artifacts/evidence/$version/merged-$variant.json"
        if (!(Test-Path -LiteralPath $bom -PathType Leaf)) {
            throw "SBOM mancante: $bom"
        }
        @{
            BomPath = $bom
            ProjectName = $projects[$variant]
            Version = $version
            IsLatest = $version -eq '2.0.0'
        }
    }
}

$snapshotDirectory = Join-Path $root '.artifacts/dependency-track/osv/NuGet'
if (!(Test-Path -LiteralPath (Join-Path $snapshotDirectory 'all.zip') -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $snapshotDirectory 'modified_id.csv') -PathType Leaf)) {
    & (Join-Path $root 'security/monitoring/refresh-osv.ps1')
}

& "$PSScriptRoot/start-dependency-track.ps1"
& "$PSScriptRoot/bootstrap-dependency-track.ps1" -UseLocalOsvSnapshot

$credentialsPath = Join-Path $root '.secrets/dependency-track.json'
$credentials = Get-Content -LiteralPath $credentialsPath -Raw | ConvertFrom-Json
$userApi = "$apiUrl/api/v1/user"
$form = @{ Method = 'Post'; ContentType = 'application/x-www-form-urlencoded'; NoProxy = $true }

# The initial password-change endpoint rejects an unchanged password.
# Bootstrap completes the first login before we set the demo password.
if ($credentials.password -cne 'admin') {
    $null = Invoke-RestMethod "$userApi/forceChangePassword" @form -Body @{
        username = $credentials.username
        password = $credentials.password
        newPassword = 'admin'
        confirmPassword = 'admin'
    }
    $credentials.password = 'admin'
    $credentials | ConvertTo-Json | Set-Content -LiteralPath $credentialsPath
}

$environmentFile = Join-Path $root '.secrets/dependency-track.env'
$composeFile = Join-Path $root 'compose.security.yaml'
docker compose --env-file $environmentFile -f $composeFile restart dtrack-api
if ($LASTEXITCODE -ne 0) { throw 'Riavvio del mirror NuGet non riuscito.' }
& "$PSScriptRoot/start-dependency-track.ps1"

$token = Invoke-RestMethod "$userApi/login" @form -Body @{
    username = 'admin'
    password = 'admin'
}
$headers = @{ Authorization = "Bearer $token" }
$advisoryUrl = "$apiUrl/api/v1/vulnerability/source/GITHUB/vuln/$advisory"
$deadline = (Get-Date).AddSeconds($MirrorTimeoutSeconds)
Write-Host "Attendo che $advisory sia disponibile in Dependency-Track."
do {
    $null = Invoke-RestMethod $advisoryUrl -Headers $headers -NoProxy -TimeoutSec 10 `
        -SkipHttpErrorCheck -StatusCodeVariable advisoryStatus
    if ($advisoryStatus -eq 200) { break }
    if ($advisoryStatus -ne 404) { throw "Ricerca advisory fallita. HTTP $advisoryStatus." }
    Start-Sleep -Seconds 5
} while ((Get-Date) -lt $deadline)
if ($advisoryStatus -ne 200) {
    throw "Il mirror non ha ancora reso disponibile $advisory. Controlla i log di dtrack-api e riesegui il comando."
}

foreach ($import in $imports) {
    & "$PSScriptRoot/upload-bom.ps1" @import | Out-Null
}

$results = foreach ($import in $imports) {
    $reportName = "$($import.ProjectName)-$($import.Version).json"
    $reportPath = Join-Path $root ".artifacts/dependency-track/$reportName"
    $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    $affected = @($report.findings | Where-Object {
        $_.component.name -eq 'SQLitePCLRaw.lib.e_sqlite3' -and $_.vulnerability.vulnId -in $advisory, $cve
    }).Count -gt 0
    [pscustomobject]@{
        Progetto = $import.ProjectName
        Versione = $import.Version
        AdvisoryRilevato = $affected
        EsitoAtteso = $affected -eq ($import.Version -ne '2.0.0')
    }
}

$results | Format-Table -AutoSize | Out-Host
if ($results | Where-Object { !$_.EsitoAtteso }) {
    throw "Gli SBOM sono stati importati. La ricerca di $cve ha restituito un risultato diverso da quello atteso."
}
Write-Host "Demo pronta su $uiUrl (admin / admin). Cerca $advisory ($cve) e apri Affected Projects."
