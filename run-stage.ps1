# Runs one stage: start PostgreSQL in Docker, fresh data, start the API, send the requests, stop the API.
# Use: pwsh .\run-stage.ps1 -Stage 0
#      pwsh .\run-stage.ps1 -Stage 3 -Requests 100000 -Label try
#      pwsh .\run-stage.ps1 -Stage 3 -Noisy 50 -ReportLimit 5 -Label limit-on
param(
    [Parameter(Mandatory)][int]$Stage,
    [int]$Requests = 1000000,
    [int]$Connections = 200,
    [int]$Noisy = 0,
    [int]$ReportLimit = 0,
    [string]$Label = "stage$Stage"
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$url = 'http://localhost:5200'

dotnet build "$root" -c Release -v q --nologo | Select-Object -Last 3
docker compose -f "$root\docker-compose.yml" up -d --wait | Out-Null

$env:ASPNETCORE_URLS = $url
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:Shop__Stage = $Stage
$env:Shop__Reset = 'true'
$env:Shop__ReportLimitPerSecond = $ReportLimit
$api = Start-Process dotnet -ArgumentList "$root\src\Shop.Api\bin\Release\net10.0\Shop.Api.dll" `
    -WorkingDirectory "$root\src\Shop.Api" -PassThru -WindowStyle Hidden
try {
    $ready = $false
    foreach ($i in 1..60) {
        try { Invoke-RestMethod "$url/stats" | Out-Null; $ready = $true; break } catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $ready) { throw 'The API did not start.' }
    dotnet "$root\src\LoadTest\bin\Release\net10.0\LoadTest.dll" --url $url --requests $Requests `
        --connections $Connections --noisy $Noisy --label $Label --out "$root\results"
}
finally {
    Stop-Process -Id $api.Id -Force -ErrorAction SilentlyContinue
}
