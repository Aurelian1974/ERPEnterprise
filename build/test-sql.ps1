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

    Proiectele sunt cele din CI, cu Erp.Setup.Tests impartit pe clase in parti (ultima ia tot ce nu e in celelalte), Erp.Finance.Tests in
    Finante (trezoreria, criteriile 02.02-F*) si Contabilitate (restul, inclusiv clasele noi), Erp.FixedAssets.Tests, Erp.Sales.Tests si
    Erp.Core.Tests in cate doua jumatati egale ca durata, iar Erp.Purchasing.Tests in cinci parti: doua jumatati fara notele de credit,
    apoi notele de credit in trei, dupa metode (ultima ia tot ce nu e in celelalte).
    In Docker fiecare parte are containerul ei, deci partile ruleaza in paralel, cate incap in memoria Docker (~2,5 GB pe container,
    cel mult -Parallel). Pe Valeria ruleaza pe rand: bazele ERP_IT_* si joburile sunt pe aceeasi instanta.
    In proiectele cu serverul ca fixture de asamblare (Core, Finance, Inventory, Purchasing, Sales, FixedAssets) clasele de teste ruleaza in paralel in
    containerul partii, cate -ClassThreads deodata (fiecare clasa are baza ei); in celelalte, pe rand.
    Solutia se compileaza o data, apoi testele ruleaza cu --no-build. Jurnalul fiecarei parti: artifacts/test-sql/<server>/<parte>.log. Durata fiecarui test, cele mai lente intai: durate-teste.csv, in acelasi folder.
    Partile pornesc de la cea mai lunga la ultima rulare (artifacts/test-sql/<server>/durate.json; o parte noua, prima), ca o parte lunga sa nu
    ramana la coada; imaginea Docker se descarca o data, inainte de pornirea in paralel.
    Pregatirea nu se repeta in fiecare container: imaginea are colatia deja schimbata (erp-test-sql:<server>-<imagine>, creata o data cu
    docker commit, Initialize-ErpTestSqlImage), iar baza-sablon a scripturilor curente se construieste o data, intr-o rulare de pregatire
    (TemplateWarmupTests), in volumul erp-test-sql-template-<server>, de unde o restaureaza toate containerele; cat timp scripturile nu se
    schimba, sablonul ramane si pentru rularile urmatoare. -NoBake revine la imaginea de baza (repornire pentru colatie, sablon pe container).
    Testele cu praguri de timp stranse (Category=Performance, de exemplu 02.02-C1-A10 < 100 ms) nu ruleaza in partile paralele: sub
    incarcarea celorlalte containere masoara contentia, nu codul. Ruleaza la final, pe rand, in partile <Proiect>-perf.
    Picarile de infrastructura (R206): partea in care fiecare test picat are eroarea de deschidere a conexiunii la SQL Server (serverul
    din container nu a raspuns sub incarcare) se reia o singura data, singura; jurnalul primei incercari ramane <parte>.incercarea1.log,
    iar rezumatul spune ce s-a reluat. O asertiune, alta exceptie sau o parte picata fara teste picate nu se reiau.
    Testele de volum (Category=Volume: luna de 2 milioane de linii, importul a 10.000 de parteneri, importul a 50.000 de facturi) ruleaza
    implicit; -NoVolume le sare (integrarea livrarii obisnuite din eod.ps1: ele raman pentru orice kit, -AllSql si -FullSql).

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

    # Cate clase de teste ruleaza deodata in containerul unei parti (proiectele cu serverul ca fixture de asamblare; fiecare clasa are baza ei).
    [ValidateRange(1, 16)]
    [int] $ClassThreads = 4,

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    [switch] $NoBuild,

    # Fara testele de volum (Category=Volume): asa ruleaza eod.ps1 integrarea livrarii obisnuite.
    [switch] $NoVolume,

    # Fara imaginea pregatita si fara volumul de sabloane: fiecare container schimba colatia si isi construieste sablonul.
    [switch] $NoBake,

    # Folderul kitului publicat anterior (implicit: kitul ultimei etichete dinaintea HEAD, daca exista in artifacts/).
    [string] $PreviousKit
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

Import-Module (Join-Path $PSScriptRoot 'SqlTestSelection.psm1') -Force
$projects = Get-ErpSqlTestProjects

# Impartirea Setup pe clase, echilibrata dupa duratele masurate pe fiecare test (09.12.2026); ultima parte ia tot ce nu e in celelalte.
# Primele patru parti sunt testele in care instalarea insasi e subiectul; restul claselor isi restaureaza baza din sablon.
$setupGroups = @(
    , @('Sql.UpgradeIntegrationTests', 'Sql.InstallResumeIntegrationTests', 'Sql.MigrationRunnerIntegrationTests')
    , @('DevDatabase.DevDatabaseSyncIntegrationTests')
    , @('DevDatabase.DevDatabaseRebuildIntegrationTests')
    , @('Sql.ReleasedKitUpgradeIntegrationTests')
) | ForEach-Object { , @($_ | ForEach-Object { "Erp.Setup.Tests.$_" }) }

# Achizitiile in doua jumatati, fara notele de credit (mai jos); clasele noi merg in a doua.
$purchasingFirst = @('DeliveryNoteIntegrationTests', 'GoodsReceiptIntegrationTests', 'ImportCostIntegrationTests', 'InvoiceMatchingIntegrationTests',
    'PurchaseNeedIntegrationTests', 'PurchaseRequestIntegrationTests', 'QuotationIntegrationTests', 'RetailReceiptIntegrationTests',
    'ServiceConfirmationIntegrationTests', 'SupplierCatalogIntegrationTests', 'SupplierInvoiceIntegrationTests', 'SupplierPerformanceIntegrationTests') |
    ForEach-Object { "Erp.Purchasing.Tests.Sql.$_" }

# Notele de credit ale furnizorilor: o singura clasa (testele ei ruleaza pe rand), cat jumatate din durata Achizitiilor. Metodele ei, citite din fisiere, merg in
# trei parti egale ca numar; ultima ia tot ce nu e in celelalte, deci si o metoda pe care citirea n-ar recunoaste-o.
$creditNotes = 'Erp.Purchasing.Tests.Sql.CreditNoteIntegrationTests'
$creditNoteMethods = @(Get-ChildItem (Join-Path $root 'src/Modules/Purchasing/Erp.Purchasing.Tests/Sql/CreditNoteIntegrationTests*.cs') | Sort-Object Name |
    Select-String -Pattern '^    public (?:async )?(?:Task|void) (\w+)\(' | ForEach-Object { "$creditNotes.$($_.Matches[0].Groups[1].Value)" })
$creditNoteGroups = @(0, 1 | ForEach-Object { $k = $_; , @(for ($i = $k; $i -lt $creditNoteMethods.Count; $i += 3) { $creditNoteMethods[$i] }) })

# Finante (trezoreria, criteriile 02.02-F1…F5); restul claselor din Erp.Finance.Tests merg la Contabilitate.
$financeTreasury = @('AdvanceIntegrationTests', 'BankFolderImportTests', 'BankLineIntegrationTests', 'BankMatchingIntegrationTests',
    'BankStatementIntegrationTests', 'CashBalancePropertyTests', 'CashDocumentIntegrationTests', 'CashFlowIntegrationTests',
    'CashRegisterIntegrationTests', 'FxTreasuryIntegrationTests', 'PaymentBatchIntegrationTests', 'PaymentOrderIntegrationTests',
    'PaymentProposalIntegrationTests', 'SettlementIntegrationTests', 'SettlementTreasuryIntegrationTests', 'TreasuryAccountIntegrationTests',
    'TreasurySettingsIntegrationTests') | ForEach-Object { "Erp.Finance.Tests.Sql.$_" }

# Mijloacele fixe in doua jumatati egale ca durata (cea mai lunga parte; duratele pe test din durate-teste.csv, 22.12.2026, plus baza
# restaurata de fiecare clasa); clasele noi merg in a doua.
$fixedAssetsFirst = @('AnalyticAllocationIntegrationTests', 'AssetCountResolutionIntegrationTests', 'AssetSaleIntegrationTests', 'ConservationIntegrationTests',
    'DashboardIntegrationTests', 'DepreciationReportIntegrationTests', 'DepreciationRunIntegrationTests', 'DepreciationValidationIntegrationTests',
    'DisposalRecoveryIntegrationTests', 'EmployeeHandoverIntegrationTests', 'FixedAssetsSetupIntegrationTests', 'GrantReleaseIntegrationTests',
    'ImpairmentIntegrationTests', 'InUseOpeningIntegrationTests', 'InUseSheetIntegrationTests', 'IntakeIntegrationTests', 'LabelSettingsIntegrationTests',
    'OpeningIntegrationTests', 'OperationReportsIntegrationTests', 'PlacementAnalyticsIntegrationTests', 'RegisterReportIntegrationTests',
    'RevaluationIntegrationTests', 'StatementIntegrationTests', 'ThirdPartyHandoverIntegrationTests', 'UsageReadingIntegrationTests') |
    ForEach-Object { "Erp.FixedAssets.Tests.Sql.$_" }

# Vanzarile si Nucleul: cate doua jumatati egale ca durata (durate-teste.csv, 22.12.2026); clasele noi merg in a doua.
$salesFirst = @('SalesAnalysisIntegrationTests', 'ReturnCreditIntegrationTests', 'SalesDiscountIntegrationTests', 'DeliveryLogisticsIntegrationTests',
    'DeliveryNoteIntegrationTests') | ForEach-Object { "Erp.Sales.Tests.Sql.$_" }
$coreFirst = @('TradeNomenclatureIntegrationTests', 'OrganizationIntegrationTests', 'OutboxDispatcherIntegrationTests', 'TransactionTypeAdminIntegrationTests') |
    ForEach-Object { "Erp.Core.Tests.Sql.$_" }
$halves = @{ Purchasing = $purchasingFirst; FixedAssets = $fixedAssetsFirst; Sales = $salesFirst; Core = $coreFirst }

$parts = foreach ($name in $projects.Keys | Where-Object { $_ -in $Project }) {
    if ($name -eq 'Setup') {
        for ($i = 0; $i -lt $setupGroups.Count; $i++) {
            [pscustomobject]@{ Name = "Setup-$($i + 1)"; Project = $projects.Setup; Filter = @($setupGroups[$i] | ForEach-Object { '--filter-class', $_ }) }
        }
        [pscustomobject]@{ Name = "Setup-$($setupGroups.Count + 1)"; Project = $projects.Setup; Filter = @($setupGroups | ForEach-Object { $_ } | ForEach-Object { '--filter-not-class', $_ }) }
    }
    elseif ($name -eq 'Finance') {
        [pscustomobject]@{ Name = 'Finante'; Project = $projects.Finance; Filter = @($financeTreasury | ForEach-Object { '--filter-class', $_ }) }
        [pscustomobject]@{ Name = 'Contabilitate'; Project = $projects.Finance; Filter = @($financeTreasury | ForEach-Object { '--filter-not-class', $_ }) }
    }
    elseif ($halves.ContainsKey($name)) {
        [pscustomobject]@{ Name = "$name-1"; Project = $projects[$name]; Filter = @($halves[$name] | ForEach-Object { '--filter-class', $_ }) }
        $elsewhere = @($halves[$name]) + @(if ($name -eq 'Purchasing') { $creditNotes })
        [pscustomobject]@{ Name = "$name-2"; Project = $projects[$name]; Filter = @($elsewhere | ForEach-Object { '--filter-not-class', $_ }) }
        if ($name -eq 'Purchasing') {
            for ($i = 0; $i -lt $creditNoteGroups.Count; $i++) {
                [pscustomobject]@{ Name = "$name-$($i + 3)"; Project = $projects[$name]; Filter = @($creditNoteGroups[$i] | ForEach-Object { '--filter-method', $_ }) }
            }
            [pscustomobject]@{ Name = "$name-$($creditNoteGroups.Count + 3)"; Project = $projects[$name]
                Filter = @('--filter-class', $creditNotes) + @($creditNoteGroups | ForEach-Object { $_ } | ForEach-Object { '--filter-not-method', $_ }) }
        }
    }
    else {
        [pscustomobject]@{ Name = $name; Project = $projects[$name]; Filter = @() }
    }
}
# Partile de performanta: la final, cate una (proiectele cu teste Category=Performance). La Mijloace fixe toate sunt si de volum:
# cu -NoVolume partea n-ar avea niciun test.
$performanceProjects = @('Finance', 'Inventory') + @(if (-not $NoVolume) { 'FixedAssets' })
$performanceParts = foreach ($name in $performanceProjects | Where-Object { $_ -in $Project }) {
    [pscustomobject]@{ Name = "$name-perf"; Project = $projects[$name]; Filter = @(); Performance = $true }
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
    $saved = Save-ErpRevisionFile -Root $root -Revision $version -Path 'build/dev-sample-data.sql' -Destination $sampleData
    $environment.ERP_TEST_PREVIOUS_SAMPLE_DATA = if ($saved) { $sampleData } else { $null }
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
    Import-Module (Join-Path $PSScriptRoot 'DockerDesktop.psm1') -Force
    Start-ErpDocker
    $memory = docker info --format '{{.MemTotal}}' 2>$null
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
# Jurnalele primei incercari ale partilor reluate la rularea dinainte nu raman langa jurnalele acestei rulari.
Remove-Item (Join-Path $logs '*.incercarea1.log') -ErrorAction SilentlyContinue

# Cea mai lunga parte intai (durata ultimei rulari pe acest server); ordinea din rezumat ramane cea din $projects.
$order = @(@($parts) + @($performanceParts) | ForEach-Object Name)
$durationsFile = Join-Path $logs 'durate.json'
$durations = @{}
if (Test-Path $durationsFile) { (Get-Content $durationsFile -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $durations[$_.Name] = [double]$_.Value } }
$parts = @($parts | Sort-Object { $durations.ContainsKey($_.Name) ? $durations[$_.Name] : [double]::MaxValue } -Descending)
$batches = @(
    [pscustomobject]@{ Parts = $parts; Limit = $throttle }
    if ($performanceParts) { [pscustomobject]@{ Parts = @($performanceParts); Limit = 1 } }
)

# Imaginea se descarca o data, nu de fiecare container pornit in paralel.
if ($environment.ERP_TEST_SQL_IMAGE -or $Server -eq 'ci') {
    $image = $environment.ERP_TEST_SQL_IMAGE ?? 'mcr.microsoft.com/mssql/server:2022-latest'
    docker image inspect $image *> $null
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Descarc imaginea $image..." -ForegroundColor Cyan
        docker pull -q $image | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Imaginea $image nu s-a descarcat." }
    }

    if (-not $NoBake) {
        # Colatia e deja in imagine, iar baza-sablon se construieste o data (rularea de pregatire), nu in fiecare container.
        $baked = Initialize-ErpTestSqlImage -Name $Server -BaseImage $image -Collation 'SQL_Latin1_General_CP1_CS_AS'
        $environment.ERP_TEST_SQL_IMAGE = $baked.Image
        $environment.ERP_TEST_SQL_COLLATION = 'SQL_Latin1_General_CP1_CS_AS'
        $environment.ERP_TEST_SQL_BAKED = '1'
        $environment.ERP_TEST_SQL_SA_PASSWORD = $baked.Password
        $environment.ERP_TEST_SQL_TEMPLATE_VOLUME = "erp-test-sql-template-$Server"
        $environment.ERP_TEST_SQL_TEMPLATE_WRITE = $null

        $clock = [Diagnostics.Stopwatch]::StartNew()
        foreach ($key in $environment.Keys) { if ($null -eq $environment[$key]) { Remove-Item "env:$key" -ErrorAction SilentlyContinue } else { Set-Item "env:$key" $environment[$key] } }
        $env:ERP_TEST_SQL_TEMPLATE_WRITE = '1'
        try {
            & dotnet test --project (Join-Path $root $projects.Core) -c $Configuration --no-build --filter-class Erp.Core.Tests.Sql.TemplateWarmupTests *> (Join-Path $logs 'Sablon.log')
            $warm = $LASTEXITCODE
        }
        finally {
            Remove-Item env:ERP_TEST_SQL_TEMPLATE_WRITE, env:ERP_TEST_SQL_SA_PASSWORD -ErrorAction SilentlyContinue
        }
        if ($warm -ne 0) { Write-Warning "Baza-sablon nu s-a pregatit (vezi $(Join-Path $logs 'Sablon.log')): fiecare container si-o construieste singur." }
        else { Write-Host ("Baza-sablon pregatita ({0:N0} s)." -f $clock.Elapsed.TotalSeconds) -ForegroundColor Cyan }
    }
}
Write-Host "Server $Server, $($parts.Count) parti, $throttle deodata, apoi $(@($performanceParts).Count) de performanta pe rand; jurnale in $logs" -ForegroundColor Cyan
$started = Get-Date

$runPart = {
    $part = $_
    $variables = $using:environment
    foreach ($key in $variables.Keys) {
        $value = $variables[$key]
        if ($null -eq $value) { Remove-Item "env:$key" -ErrorAction SilentlyContinue } else { Set-Item "env:$key" $value }
    }

    $log = Join-Path $using:logs "$($part.Name).log"
    $clock = [Diagnostics.Stopwatch]::StartNew()
    # Iesirea detaliata pastreaza in jurnal durata fiecarui test: din ea se scrie durate-teste.csv.
    $arguments = @('test', '--project', (Join-Path $using:root $part.Project), '-c', $using:Configuration, '--no-build',
        '--timeout', '45m', '--output', 'Detailed') + $part.Filter
    # Doua --filter-trait s-ar combina cu SAU: partea de performanta filtreaza numai pe Performance (toate sunt si Integration).
    $arguments += $part.Performance ? @('--filter-trait', 'Category=Performance') : @('--filter-trait', 'Category=Integration', '--filter-not-trait', 'Category=Performance')
    # Partile de performanta masoara timpi: o singura clasa odata. La fel pe serverul real, unde totul ruleaza pe rand.
    # Celelalte proiecte (Setup, Auth, Integrari) raman cu setarea runner-ului: clasele lor impart colectia.
    if ($part.Performance -or $using:Server -eq 'valeria') { $arguments += @('--max-threads', 1) }
    elseif ($part.Project -match 'Erp\.(Core|Finance|Inventory|Purchasing|Sales|FixedAssets)\.Tests') { $arguments += @('--max-threads', $using:ClassThreads) }
    if ($using:NoVolume) { $arguments += @('--filter-not-trait', 'Category=Volume') }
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
$results = @(foreach ($batch in $batches) { $batch.Parts | ForEach-Object -ThrottleLimit $batch.Limit -Parallel $runPart })

# Reluarea picarilor de infrastructura (R206): partea in care fiecare test picat are eroarea de deschidere a conexiunii la SQL Server
# (serverul din container nu a raspuns sub incarcarea celorlalte) se mai ruleaza o data, singura. Jurnalul primei incercari ramane
# ca <parte>.incercarea1.log. Orice alt esec nu se reia, iar partea care pica si a doua oara ramane picata.
$allParts = @($parts) + @($performanceParts)
$retry = Invoke-ErpSqlInfrastructureRetry -Results $results -LogFolder $logs -Rerun {
    param($name)
    $allParts | Where-Object Name -eq $name | ForEach-Object -ThrottleLimit 1 -Parallel $runPart
}
$results = $retry.Results
$retried = $retry.Retried

Write-Host ''
Write-Host ("Server {0}, {1:N1} min" -f $Server, ((Get-Date) - $started).TotalMinutes) -ForegroundColor Cyan
foreach ($r in $results) { $durations[$r.Name] = $r.Minutes }
$durations | ConvertTo-Json | Set-Content $durationsFile -Encoding utf8NoBOM

# Durata fiecarui test (fara baza clasei, care se restaureaza inaintea primului test): cele mai lente intai, pentru impartirea pe parti.
$testTimes = foreach ($r in $results) {
    foreach ($m in [regex]::Matches((Get-Content $r.Log -Raw), '(?m)^passed (\S+?)(\(.*\))? \((?:(\d+)h )?(?:(\d+)m )?(?:(\d+)s )?(\d+)ms\)\s*$')) {
        $name = $m.Groups[1].Value
        $cut = $name.LastIndexOf('.')
        [pscustomobject]@{
            Parte   = $r.Name
            Clasa   = $name.Substring(0, $cut)
            Test    = $name.Substring($cut + 1) + $m.Groups[2].Value
            Secunde = [math]::Round(3600 * [int]('0' + $m.Groups[3].Value) + 60 * [int]('0' + $m.Groups[4].Value) + [int]('0' + $m.Groups[5].Value) + [int]$m.Groups[6].Value / 1000, 3)
        }
    }
}
$testTimesFile = Join-Path $logs 'durate-teste.csv'
$testTimes | Sort-Object Secunde -Descending | Export-Csv $testTimesFile -Encoding utf8NoBOM
Write-Host "Duratele pe test: $testTimesFile" -ForegroundColor DarkGray
foreach ($r in $results | Sort-Object { [array]::IndexOf($order, $_.Name) }) {
    $ok = $r.Code -eq 0
    Write-Host ("{0,-10} {1,-7} {2,4} teste, {3} picate ({4} min)" -f $r.Name, ($ok ? 'trecut' : 'PICAT'), $r.Total, $r.Failed, $r.Minutes) -ForegroundColor ($ok ? 'Green' : 'Red')
    foreach ($f in $r.Failures) { Write-Host "    $f" -ForegroundColor Red }
    if (-not $ok -and $r.Failures.Count -eq 0) { Write-Host "    vezi $($r.Log)" -ForegroundColor Red }
    if ($retried.Contains($r.Name)) { Write-Host "    reluata dupa erori de conexiune la SQL Server (infrastructura); prima incercare: $($retried[$r.Name])" -ForegroundColor Yellow }
}

if ($results | Where-Object Code -ne 0) {
    exit 1
}

# Explicit: altfel ramane codul ultimei comenzi native, de exemplu al pregatirii bazei-sablon, care da numai avertisment.
exit 0
