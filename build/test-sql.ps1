#Requires -Version 7.4
<#
.SYNOPSIS
    Testele de integrare SQL (Category=Integration) pe serverul ales, cu rezumat pe proiecte.

.DESCRIPTION
    -Server dev     (implicit) copia serverului de dezvoltare in Docker: SQL Server 2025 Developer, colatia SQL_Latin1_General_CP1_CS_AS,
                    SQL Agent. Imaginea e CU11 fixata, nu RTM ca pe Valeria (17.0.1155.3 RTM-GDR): in imaginea RTM schimbarea colatiei
                    la pornire se blocheaza uneori (dump, login refuzat), iar o imagine RTM-GDR nu exista.
    -Server ci      containerul din CI: SQL Server 2022 (versiunea minima), SQL_Latin1_General_CP1_CS_AS. Serverele CI nu se testeaza:
                    ERP-ul cere un server case sensitive (installer-ul le refuza, C-21, D33).
    -Server valeria serverul real al masinii (ERP_TEST_SQL_SERVER=Valeria): la sfarsitul zilei, si din eod.ps1 -SqlTests.

    Proiectele sunt cele din CI, cu Erp.Setup.Tests impartit pe clase in 3 parti (ultima ia tot ce nu e in primele doua).
    In Docker fiecare parte are containerul ei, deci partile ruleaza in paralel, cate incap in memoria Docker (~2,5 GB pe container,
    cel mult -Parallel). Pe Valeria ruleaza pe rand: bazele ERP_IT_* si joburile sunt pe aceeasi instanta.
    Solutia se compileaza o data, apoi testele ruleaza cu --no-build. Jurnalul fiecarei parti: artifacts/test-sql/<server>/<parte>.log.
    Partile pornesc de la cea mai lunga la ultima rulare (artifacts/test-sql/<server>/durate.json; o parte noua, prima), ca o parte lunga sa nu
    ramana la coada; imaginea Docker se descarca o data, inainte de pornirea in paralel.

    Actualizarea din kitul publicat (ReleasedKitUpgradeIntegrationTests): kitul ultimei etichete dinaintea commit-ului curent, din
    artifacts/ERP-<eticheta>-kit, cu datele demonstrative ale acelei etichete (git show). -PreviousKit da alt kit; fara kit, testul se sare.

.EXAMPLE
    ./build/test-sql.ps1
    ./build/test-sql.ps1 -Project Sales,Core
    ./build/test-sql.ps1 -Server valeria
    ./build/test-sql.ps1 -Server ci -Parallel 2
#>
[CmdletBinding()]
param(
    [ValidateSet('dev', 'ci', 'valeria')]
    [string] $Server = 'dev',

    [ValidateSet('Setup', 'Core', 'Auth', 'Finance', 'Inventory', 'Purchasing', 'Sales', 'Integrations', 'FixedAssets')]
    [string[]] $Project = @('Setup', 'Core', 'Auth', 'Finance', 'Inventory', 'Purchasing', 'Sales', 'Integrations', 'FixedAssets'),

    [ValidateRange(1, 16)]
    [int] $Parallel = 8,

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    [switch] $NoBuild,

    # Folderul kitului publicat anterior (implicit: kitul ultimei etichete dinaintea HEAD, daca exista in artifacts/).
    [string] $PreviousKit
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

$projects = [ordered]@{
    Setup      = 'src/Setup/Erp.Setup.Tests/Erp.Setup.Tests.csproj'
    Core       = 'src/Modules/Core/Erp.Core.Tests/Erp.Core.Tests.csproj'
    Auth       = 'src/Auth/Erp.Auth.Tests/Erp.Auth.Tests.csproj'
    Finance    = 'src/Modules/Finance/Erp.Finance.Tests/Erp.Finance.Tests.csproj'
    Inventory  = 'src/Modules/Inventory/Erp.Inventory.Tests/Erp.Inventory.Tests.csproj'
    Purchasing = 'src/Modules/Purchasing/Erp.Purchasing.Tests/Erp.Purchasing.Tests.csproj'
    Sales      = 'src/Modules/Sales/Erp.Sales.Tests/Erp.Sales.Tests.csproj'
    Integrations = 'src/Modules/Integrations/Erp.Integrations.Tests/Erp.Integrations.Tests.csproj'
    FixedAssets = 'src/Modules/FixedAssets/Erp.FixedAssets.Tests/Erp.FixedAssets.Tests.csproj'
}

# Impartirea Setup ca in .github/workflows/ci.yml.
$setupFirst = @('UpgradeIntegrationTests', 'InstallResumeIntegrationTests') | ForEach-Object { "Erp.Setup.Tests.Sql.$_" }
$setupSecond = @('DatabaseSetupIntegrationTests', 'MigrationRunnerIntegrationTests', 'ScriptVersionIntegrationTests', 'InitialAdminIntegrationTests') |
    ForEach-Object { "Erp.Setup.Tests.Sql.$_" }

$parts = foreach ($name in $projects.Keys | Where-Object { $_ -in $Project }) {
    if ($name -eq 'Setup') {
        [pscustomobject]@{ Name = 'Setup-1'; Project = $projects.Setup; Filter = @($setupFirst | ForEach-Object { '--filter-class', $_ }) }
        [pscustomobject]@{ Name = 'Setup-2'; Project = $projects.Setup; Filter = @($setupSecond | ForEach-Object { '--filter-class', $_ }) }
        [pscustomobject]@{ Name = 'Setup-3'; Project = $projects.Setup; Filter = @($setupFirst + $setupSecond | ForEach-Object { '--filter-not-class', $_ }) }
    }
    else {
        [pscustomobject]@{ Name = $name; Project = $projects[$name]; Filter = @() }
    }
}

$environment = switch ($Server) {
    'dev' { @{ ERP_TEST_SQL_SERVER = $null; ERP_TEST_SQL_IMAGE = 'mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-22.04'; ERP_TEST_SQL_COLLATION = 'SQL_Latin1_General_CP1_CS_AS' } }
    'ci' { @{ ERP_TEST_SQL_SERVER = $null; ERP_TEST_SQL_IMAGE = $null; ERP_TEST_SQL_COLLATION = $null } }
    'valeria' { @{ ERP_TEST_SQL_SERVER = 'Valeria'; ERP_TEST_SQL_IMAGE = $null; ERP_TEST_SQL_COLLATION = $null } }
}

# Kitul publicat anterior si datele demonstrative ale versiunii lui, pentru testul de actualizare din Setup.
if (-not $PreviousKit) {
    $tag = git -C $root describe --tags --abbrev=0 HEAD 2>$null
    if ($tag -and (git -C $root rev-list -n 1 $tag) -eq (git -C $root rev-parse HEAD)) { $tag = git -C $root describe --tags --abbrev=0 'HEAD^' 2>$null }
    if ($tag -and (Test-Path (Join-Path $root "artifacts/ERP-$tag-kit/database"))) { $PreviousKit = Join-Path $root "artifacts/ERP-$tag-kit" }
}
if ($PreviousKit) {
    $environment.ERP_TEST_PREVIOUS_KIT = (Resolve-Path $PreviousKit).Path
    $version = (Get-Content (Join-Path $PreviousKit 'manifest.json') -Raw | ConvertFrom-Json).version
    $sampleData = Join-Path $root "artifacts/test-sql/sample-data-$version.sql"
    New-Item -ItemType Directory -Force (Split-Path $sampleData) | Out-Null
    git -C $root show "${version}:build/dev-sample-data.sql" 2>$null | Set-Content $sampleData -Encoding utf8NoBOM
    $environment.ERP_TEST_PREVIOUS_SAMPLE_DATA = if ($LASTEXITCODE -eq 0) { $sampleData } else { $null }
    Write-Host "Actualizarea din kitul $version$(if ($environment.ERP_TEST_PREVIOUS_SAMPLE_DATA) { ', cu datele lui demonstrative' })." -ForegroundColor Cyan
}
else {
    $environment.ERP_TEST_PREVIOUS_KIT = $null
    $environment.ERP_TEST_PREVIOUS_SAMPLE_DATA = $null
}

if ($Server -eq 'valeria') {
    $throttle = 1
}
else {
    $memory = docker info --format '{{.MemTotal}}' 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'Docker nu ruleaza (porniti Docker Desktop, cu containere Linux).' }
    $fit = [math]::Max(1, [math]::Floor([double]$memory / 2.5GB))
    $throttle = [math]::Min($Parallel, $fit)
    if ($fit -lt $Parallel) {
        Write-Warning ("Docker are {0:N1} GB: ruleaza {1} container(e) deodata. Mariti memoria in Docker Desktop › Settings › Resources pentru paralelism." -f ([double]$memory / 1GB), $throttle)
    }
}

if (-not $NoBuild) {
    Write-Host "Compilez solutia ($Configuration)..." -ForegroundColor Cyan
    dotnet build (Join-Path $root 'Erp.slnx') -c $Configuration -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Compilarea a esuat.' }
}

$logs = Join-Path $root "artifacts/test-sql/$Server"
New-Item -ItemType Directory -Force $logs | Out-Null

# Cea mai lunga parte intai (durata ultimei rulari pe acest server); ordinea din rezumat ramane cea din $projects.
$order = @($parts.Name)
$durationsFile = Join-Path $logs 'durate.json'
$durations = @{}
if (Test-Path $durationsFile) { (Get-Content $durationsFile -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $durations[$_.Name] = [double]$_.Value } }
$parts = @($parts | Sort-Object { $durations.ContainsKey($_.Name) ? $durations[$_.Name] : [double]::MaxValue } -Descending)

# Imaginea se descarca o data, nu de fiecare container pornit in paralel.
if ($environment.ERP_TEST_SQL_IMAGE -or $Server -eq 'ci') {
    $image = $environment.ERP_TEST_SQL_IMAGE ?? 'mcr.microsoft.com/mssql/server:2022-latest'
    docker image inspect $image *> $null
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Descarc imaginea $image..." -ForegroundColor Cyan
        docker pull -q $image | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Imaginea $image nu s-a descarcat." }
    }
}
Write-Host "Server $Server, $($parts.Count) parti, $throttle deodata; jurnale in $logs" -ForegroundColor Cyan
$started = Get-Date

$results = $parts | ForEach-Object -ThrottleLimit $throttle -Parallel {
    $part = $_
    $variables = $using:environment
    foreach ($key in $variables.Keys) {
        $value = $variables[$key]
        if ($null -eq $value) { Remove-Item "env:$key" -ErrorAction SilentlyContinue } else { Set-Item "env:$key" $value }
    }

    $log = Join-Path $using:logs "$($part.Name).log"
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $arguments = @('test', '--project', (Join-Path $using:root $part.Project), '-c', $using:Configuration, '--no-build',
        '--filter-trait', 'Category=Integration', '--timeout', '45m') + $part.Filter
    & dotnet @arguments *> $log
    $code = $LASTEXITCODE
    $text = Get-Content $log -Raw
    $count = { param($label) if ($text -match "(?m)^\s*${label}:\s*(\d+)") { [int]$Matches[1] } else { 0 } }
    [pscustomobject]@{
        Name      = $part.Name
        Code      = $code
        Total     = & $count 'total'
        Failed    = & $count 'failed'
        Succeeded = & $count 'succeeded'
        Minutes   = [math]::Round($clock.Elapsed.TotalMinutes, 1)
        Failures  = @([regex]::Matches($text, '(?m)^failed (\S+)') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
        Log       = $log
    }
    Write-Host ("{0,-10} {1} ({2} min)" -f $part.Name, ($code -eq 0 ? 'trecut' : 'PICAT'), [math]::Round($clock.Elapsed.TotalMinutes, 1))
}

Write-Host ''
Write-Host ("Server {0}, {1:N1} min" -f $Server, ((Get-Date) - $started).TotalMinutes) -ForegroundColor Cyan
foreach ($r in $results) { $durations[$r.Name] = $r.Minutes }
$durations | ConvertTo-Json | Set-Content $durationsFile -Encoding utf8NoBOM
foreach ($r in $results | Sort-Object { [array]::IndexOf($order, $_.Name) }) {
    $ok = $r.Code -eq 0
    Write-Host ("{0,-10} {1,-7} {2,4} teste, {3} picate ({4} min)" -f $r.Name, ($ok ? 'trecut' : 'PICAT'), $r.Total, $r.Failed, $r.Minutes) -ForegroundColor ($ok ? 'Green' : 'Red')
    foreach ($f in $r.Failures) { Write-Host "    $f" -ForegroundColor Red }
    if (-not $ok -and $r.Failures.Count -eq 0) { Write-Host "    vezi $($r.Log)" -ForegroundColor Red }
}

if ($results | Where-Object Code -ne 0) {
    exit 1
}
