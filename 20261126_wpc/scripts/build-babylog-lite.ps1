[CmdletBinding()]
param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug')

$ErrorActionPreference = 'Stop'
$projectDirectory = Join-Path (Split-Path $PSScriptRoot -Parent) 'BabyLogLite'

Push-Location -LiteralPath $projectDirectory
try {
    dotnet build BabyLogLite.slnx --configuration $Configuration -p:RestoreLockedMode=true
    exit $LASTEXITCODE
} finally {
    Pop-Location
}
