#Requires -Version 7.4
<#
.SYNOPSIS
    Testele e2e (Playwright) intr-un mediu separat in Docker: SQL Server ca serverul de dezvoltare, Mailpit pentru email, Erp.Host si Erp.Worker
    pe portul 7190. Baza de dezvoltare (Valeria/ERP_DEV) nu se atinge.

.DESCRIPTION
    1. Porneste containerele erp-e2e-sql (SQL Server 2025 CU11, SQL_Latin1_General_CP1_CS_AS, portul 14330), erp-e2e-mail (Mailpit: SMTP 1025,
       interfata si API http://localhost:8025) si erp-e2e-anaf (simulatorul ANAF, WireMock pe http://localhost:8090, cu raspunsurile din
       build/e2e-sim/anaf/mappings: serviciul v9 de verificare a contribuabililor raspunde pentru orice CUI cu o firma simulata; OAuth-ul, e-Factura,
       validarea publica si e-Transport raspund ca ANAF, iar Erp.Host si Erp.Worker primesc adresele lui prin Integrations:Anaf).
    2. Creeaza baza ERP_DEV_E2E (numele ERP_DEV* e cerut de datele demonstrative) cu src/Tools/Erp.DevDatabase (aceeasi sincronizare ca Erp.Host in Development), incarca datele demonstrative si
       indreapta SMTP-ul instalarii spre Mailpit si serviciul ANAF spre simulator.
    3. Construieste interfata (npm run build, in wwwroot) in paralel cu pasii 1-2, apoi compileaza solutia si porneste Erp.Host (https://localhost:7190) si Erp.Worker cu baza ERP_DEV_E2E.
       Conexiunea foloseste loginul SQL al containerului (ERP_DEV_SQL_PASSWORD), care exista doar in build-ul Debug.
    4. Verifica intai contractul API (npm run check:api, UI-03b): daca fisierele din depozit difera de cele generate de la acest Host sau
       verificarea nu se poate face, testele nu mai ruleaza. Apoi ruleaza Playwright cu ERP_E2E_BASE_URL, ERP_E2E_SQL_SERVER, ERP_E2E_DATABASE si ERP_E2E_MAILPIT_URL; utilizatorii E2E se reseteaza in global-setup.
    5. Opreste Host-ul si Worker-ul si sterge containerele (cu -Keep raman, pentru investigatii: interfata Mailpit, baza).
    Jurnalele: artifacts/test-e2e/.

.EXAMPLE
    ./build/test-e2e.ps1
    ./build/test-e2e.ps1 -Spec e2e/sales-invoicing.spec.ts
    ./build/test-e2e.ps1 -Keep -NoBuild
#>
[CmdletBinding()]
param(
    # Fisierele sau filtrul dat lui Playwright (implicit toate testele din e2e/).
    [string[]] $Spec = @(),

    [switch] $NoBuild,

    # Containerele si procesele raman pornite dupa teste.
    [switch] $Keep
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$web = Join-Path $root 'src/Web/erp-web'
$logs = Join-Path $root 'artifacts/test-e2e'
New-Item -ItemType Directory -Force $logs | Out-Null

$sqlName = 'erp-e2e-sql'
$mailName = 'erp-e2e-mail'
$anafName = 'erp-e2e-anaf'
$anafPort = 8090
$sqlPort = 14330
$hostUrl = 'https://localhost:7190'
$database = 'ERP_DEV_E2E'
$image = 'mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-22.04'
# Parola containerului: generata la fiecare rulare, doar in memorie si in mediul proceselor pornite aici.
$password = 'E2e!' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(12))

function Remove-Environment {
    foreach ($name in $sqlName, $mailName, $anafName) { docker rm -f $name 2>$null | Out-Null }
}

function Stop-Processes([Diagnostics.Process[]] $Processes) {
    foreach ($p in $Processes | Where-Object { $_ -and -not $_.HasExited }) {
        Get-CimInstance Win32_Process -Filter "ParentProcessId=$($p.Id)" | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
    }
}

Import-Module (Join-Path $PSScriptRoot 'DockerDesktop.psm1') -Force
Start-ErpDocker
if (Get-NetTCPConnection -LocalPort 7190 -State Listen -ErrorAction SilentlyContinue) { throw 'Portul 7190 e ocupat (un mediu e2e ramas? ./build/test-e2e.ps1 il curata la pornire doar pentru containere).' }

Remove-Environment
Write-Host 'Pornesc SQL Server, Mailpit si simulatorul ANAF...' -ForegroundColor Cyan
docker run -d --name $sqlName -p "${sqlPort}:1433" -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=$password" -e MSSQL_COLLATION=SQL_Latin1_General_CP1_CS_AS `
    -e MSSQL_AGENT_ENABLED=true $image | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Containerul SQL Server nu a pornit.' }
docker run -d --name $mailName -p 1025:1025 -p 8025:8025 axllent/mailpit | Out-Null
if ($LASTEXITCODE -ne 0) { Remove-Environment; throw 'Containerul Mailpit nu a pornit.' }
docker run -d --name $anafName -p "${anafPort}:8080" -v "$(Join-Path $PSScriptRoot 'e2e-sim/anaf'):/home/wiremock:ro" wiremock/wiremock:3.13.2 --disable-banner | Out-Null
if ($LASTEXITCODE -ne 0) { Remove-Environment; throw 'Containerul simulatorului ANAF nu a pornit.' }

$processes = @()
$webBuild = $null
$failed = $true
try {
    # Interfata se construieste in paralel cu pornirea SQL Server si crearea bazei; Erp.Host se compileaza dupa ea (fisierele din wwwroot).
    if (-not $NoBuild) {
        $webBuild = Start-Process cmd -ArgumentList '/c npm run build' -WorkingDirectory $web -WindowStyle Hidden -PassThru `
            -RedirectStandardOutput (Join-Path $logs 'npm-build.log') -RedirectStandardError (Join-Path $logs 'npm-build.err.log')
        $null = $webBuild.Handle
    }

    # Serverul e gata cand accepta loginul sa (dupa schimbarea colatiei, care reporneste serviciul o data).
    $ready = $false
    for ($i = 0; $i -lt 120 -and -not $ready; $i++) {
        Start-Sleep 2
        docker exec $sqlName /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P $password -C -Q 'SELECT 1' -b *> $null
        $ready = $LASTEXITCODE -eq 0
    }
    if (-not $ready) { throw "SQL Server nu raspunde in 4 minute; vezi docker logs $sqlName." }

    $env:ERP_DEV_SQL_PASSWORD = $password
    $env:ERP_DEV_SQL_USER = 'sa'
    $server = "localhost,$sqlPort"

    Write-Host "Creez baza $database cu datele demonstrative..." -ForegroundColor Cyan
    dotnet run --project (Join-Path $root 'src/Tools/Erp.DevDatabase/Erp.DevDatabase.csproj') -- --server $server --database $database --instance DEV `
        --repo $root --sample-data (Join-Path $PSScriptRoot 'dev-sample-data.sql') --dev-smtp localhost:1025 `
        --dev-anaf "http://localhost:$anafPort/api/PlatitorTvaRest/v9/tva" *> (Join-Path $logs 'database.log')
    if ($LASTEXITCODE -ne 0) { throw "Baza $database nu s-a creat (cod $LASTEXITCODE); vezi artifacts/test-e2e/database.log." }

    if (-not $NoBuild) {
        Write-Host 'Construiesc solutia...' -ForegroundColor Cyan
        $webBuild.WaitForExit()
        if ($webBuild.ExitCode -ne 0) { throw 'npm run build a esuat; vezi artifacts/test-e2e/npm-build.log si npm-build.err.log.' }
        dotnet build (Join-Path $root 'src/Host/Erp.Host/Erp.Host.csproj') -v q --nologo *> (Join-Path $logs 'dotnet-build.log')
        if ($LASTEXITCODE -ne 0) { throw 'Compilarea Erp.Host a esuat (Erp.Host pornit din VS Code? opriti-l); vezi artifacts/test-e2e/dotnet-build.log.' }
        dotnet build (Join-Path $root 'src/Worker/Erp.Worker/Erp.Worker.csproj') -v q --nologo *> (Join-Path $logs 'dotnet-build-worker.log')
        if ($LASTEXITCODE -ne 0) { throw 'Compilarea Erp.Worker a esuat; vezi artifacts/test-e2e/dotnet-build-worker.log.' }
    }

    # Host-ul si Worker-ul cu baza din container; fara sincronizarea automata a bazei (e deja la zi) si fara profilul de lansare (portul 7180).
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:DOTNET_ENVIRONMENT = 'Development'
    $env:Database__Server = $server
    $env:Database__Name = $database
    $env:DevDatabase__AutoSync = 'false'
    $env:ASPNETCORE_URLS = $hostUrl
    # Linkurile din e-mailuri (recuperarea parolei) duc la Host-ul acestui mediu.
    $env:Erp__PublicOrigin = $hostUrl
    # Integrari ANAF (02.14, 9.3): OAuth-ul, API-ul (/test/, /prod/) si serviciile publice pe simulator.
    $env:Integrations__Anaf__OAuthBaseUrl = "http://localhost:$anafPort/anaf-oauth2/v1/"
    $env:Integrations__Anaf__ApiBaseUrl = "http://localhost:$anafPort/"
    $env:Integrations__Anaf__PublicServicesBaseUrl = "http://localhost:$anafPort/"
    foreach ($target in 'Host', 'Worker') {
        $project = Join-Path $root "src/$target/Erp.$target/Erp.$target.csproj"
        $processes += Start-Process dotnet -ArgumentList "run --project `"$project`" --no-build --no-launch-profile" -WorkingDirectory (Split-Path $project) `
            -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $logs "$target.log") -RedirectStandardError (Join-Path $logs "$target.err.log")
    }

    $up = $false
    for ($i = 0; $i -lt 90 -and -not $up; $i++) {
        Start-Sleep 1
        if ($processes | Where-Object HasExited) { throw 'Erp.Host sau Erp.Worker s-a oprit; vezi artifacts/test-e2e/*.log.' }
        try { $up = (Invoke-WebRequest "$hostUrl/health" -SkipCertificateCheck -TimeoutSec 2 -ErrorAction Stop).StatusCode -eq 200 } catch { }
    }
    if (-not $up) { throw "Erp.Host nu raspunde pe $hostUrl in 90 s; vezi artifacts/test-e2e/Host.log." }
    Write-Host "Mediul e2e e gata: $hostUrl, Mailpit http://localhost:8025, simulatorul ANAF http://localhost:$anafPort" -ForegroundColor Green

    $env:ERP_E2E_BASE_URL = $hostUrl
    $env:ERP_E2E_SQL_SERVER = $server
    $env:ERP_E2E_DATABASE = $database
    $env:ERP_E2E_MAILPIT_URL = 'http://localhost:8025'
    $env:ERP_E2E_ANAF_SIMULATOR = '1'
    Push-Location $web
    try {
        # UI-03b: contractul din depozit e cel generat de la acest Host; altfel testele ar rula pe tipuri ramase in urma.
        $env:ERP_OPENAPI_URL = "$hostUrl/openapi/v1.json"
        npm run check:api
        if ($LASTEXITCODE -ne 0) {
            Write-Host 'Verificarea contractului API a esuat (vezi mesajul de mai sus); testele Playwright nu mai ruleaza.' -ForegroundColor Red
            $failed = $true
        }
        else {
            npx playwright test @Spec --reporter=list
            $failed = $LASTEXITCODE -ne 0
        }
    }
    finally { Pop-Location }
}
finally {
    # Cu tot cu procesele pornite de npm (tsc, vite), si cu -Keep: o rulare oprita nu lasa interfata sa se construiasca mai departe.
    if ($webBuild -and -not $webBuild.HasExited) { $webBuild.Kill($true) }
    if ($Keep) {
        Write-Host "Raman pornite: $hostUrl (PID $(($processes | ForEach-Object Id) -join ', ')), SQL localhost,$sqlPort (sa), Mailpit http://localhost:8025." -ForegroundColor Yellow
        Write-Host "Oprire: docker rm -f $sqlName $mailName $anafName; Stop-Process $(($processes | ForEach-Object Id) -join ',')" -ForegroundColor Yellow
    }
    else {
        Stop-Processes $processes
        Remove-Environment
    }
    foreach ($name in 'ASPNETCORE_ENVIRONMENT', 'DOTNET_ENVIRONMENT', 'ERP_DEV_SQL_PASSWORD', 'ERP_DEV_SQL_USER', 'Database__Server', 'Database__Name', 'DevDatabase__AutoSync', 'ASPNETCORE_URLS', 'Erp__PublicOrigin',
        'Integrations__Anaf__OAuthBaseUrl', 'Integrations__Anaf__ApiBaseUrl', 'Integrations__Anaf__PublicServicesBaseUrl',
        'ERP_OPENAPI_URL', 'ERP_E2E_BASE_URL', 'ERP_E2E_SQL_SERVER', 'ERP_E2E_DATABASE', 'ERP_E2E_MAILPIT_URL', 'ERP_E2E_ANAF_SIMULATOR') {
        Remove-Item "env:$name" -ErrorAction SilentlyContinue
    }
}

if ($failed) { exit 1 }
