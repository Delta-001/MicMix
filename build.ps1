param([switch]$Offline, [switch]$HardwareTests)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $restore = @('restore', 'MicMix.sln', '--packages', '.packages', '--locked-mode')
    if ($Offline) { $restore += @('--source', (Join-Path $env:USERPROFILE '.nuget\packages'), '-p:NuGetAudit=false') }
    & dotnet @restore
    if ($LASTEXITCODE) { throw 'Échec de restauration.' }
    & dotnet build MicMix.sln -c Release --no-restore --nologo
    if ($LASTEXITCODE) { throw 'Échec de compilation. Fermez MicMix avant de recompiler.' }
    New-Item -ItemType Directory -Force artifacts | Out-Null
    $testArgs = @('tests/MicMix.Tests/bin/Release/net9.0-windows/MicMix.Tests.dll', 'artifacts/test-results.json')
    if ($HardwareTests) { $testArgs += '--hardware' }
    & dotnet @testArgs
    if ($LASTEXITCODE) { throw 'Échec des tests. Voir artifacts/test-results.json.' }
    & dotnet publish src/MicMix.App/MicMix.App.csproj -c Release --no-restore --no-build --no-self-contained -o artifacts/MicMix
    if ($LASTEXITCODE) { throw 'Échec de publication.' }
    Copy-Item README.md, THIRD-PARTY-NOTICES.md -Destination artifacts/MicMix
    Write-Host "Prêt : $(Join-Path $PSScriptRoot 'artifacts\MicMix\MicMix.exe')"
} finally { Pop-Location }
