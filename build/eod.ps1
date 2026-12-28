<#
.SYNOPSIS
    Livrarea unui task: commit si push; cu -Kit si kitul de testare cu tag (GIT-06, kit la cerere din 09.12.2026).
.DESCRIPTION
    Inlocuieste CI-ul de backend din GitHub (ci.yml ruleaza doar manual, GIT-04, 09.12.2026); pe GitHub ruleaza automat doar ci-web.yml.
    Livrarea obisnuita (fara -Kit), la fiecare task:
    1. opreste serviciile dev (blocheaza build-ul); compilare Release (avertismente = erori), testele unitare .NET, testele Pester ale
       build-ului de kit, cautarea secretelor (check-secrets.ps1, SEC-02) si scanarea dependentelor vulnerabile (check-vulnerabilities.ps1,
       SEC-04); orice esec opreste inainte de push;
    2. push pe branch-ul curent al commitului facut dinainte; fara kit si fara tag; reporneste serviciile dev. Cu modificari necomise la
       pornire comite intai tot ce e necomis in acel moment, inclusiv ce a aparut in timpul verificarilor. Cu folderul curat la pornire,
       fisierele aparute in timpul verificarilor raman necomise si sunt numite intr-un avertisment; cu -Kit opresc livrarea, pentru ca
       kitul se construieste din folderul de lucru (build/Delivery.psm1). Un commit facut intre timp de altcineva nu se publica: ramane
       local, cu avertisment, sau opreste livrarea cand ea are de comis ori cu -Kit;
    3. porneste in fundal integrarea SQL in Docker pentru commitul livrat (build/eod-sql.ps1 -> build/test-sql.ps1 -Server ci, SQL Server
       2022, versiunea minima suportata, SQL_Latin1_General_CP1_CS_AS). Starea e in artifacts/test-sql/integrare.json
       (running/passed/failed), jurnalul in integrare.log; la esec apare un mesaj, iar livrarea urmatoare ruleaza integrarea inainte de
       push pana trece (un main rosu se repara intai, GIT-04). O integrare inca in curs la livrarea urmatoare e oprita si inlocuita
       de cea noua. Ruleaza numai proiectele de teste atinse de ce s-a schimbat de la ultima integrare trecuta
       (build/SqlTestSelection.psm1: dupa referintele dintre proiecte; un script .sql adauga Setup; fisierele comune de build cer tot),
       deci nimic daca s-au schimbat numai Docs, *.md, interfata React, configurari sau build.
    Livrarea cu kit (-Kit), numai la cererea responsabilului proiectului, cand lucrul e gata de testare:
    1. aceleasi verificari, apoi integrarea SQL cu toate proiectele, inainte de push (esecul opreste livrarea);
    2. push, ca la livrarea obisnuita; versiunea urmatoare AAAA.LL.Major.Release.ServicePack din ultimul tag;
    3. kitul (de test daca lipsesc cheile de semnare) din commitul trimis, verificat (folderul de lucru neschimbat cat s-a construit,
       PackagedKitTests); tagul pe commit, publicat.
       Kitul ramane in artifacts; instalarea de test se actualizeaza manual din el, cu ErpSetup.
    Toate proiectele ruleaza si cu -AllSql (in fundal) sau -FullSql; testele de volum (Category=Volume: luna de 2 milioane de linii,
    importul a 10.000 de parteneri, importul a 50.000 de facturi) ruleaza la orice kit (-Kit, inclusiv kitul clientului), cu -AllSql si cu -FullSql;
    nu la livrarea obisnuita (decizia D7 din planul Nucleului, 13.12.2026).
    -WaitSql ruleaza integrarea inainte de push (esecul opreste livrarea). -FullSql la fel, pe ambele servere: SQL Server 2022 si
    SQL Server 2025 CU11, copia serverului de dezvoltare (-Server dev). Un kit pentru client (cu cheile de semnare) activeaza singur
    -Kit si -FullSql si refuza -SkipTests / -SkipDockerSql. -SqlTests: si pe serverul masinii (-Server valeria), inainte de push.
    -SkipTests sare toate testele; -SkipDockerSql sare integrarea SQL din Docker si cand s-a schimbat cod (de exemplu numai scripturi de build).
    Major si Release se schimba manual cu -Major / -Release (numai cu -Kit); ServicePack creste automat.
.EXAMPLE
    ./build/eod.ps1 -Message "Corectie licente"
    ./build/eod.ps1 -Message "Kit de testare" -Kit
    ./build/eod.ps1 -Message "Sfarsitul zilei" -SqlTests
    ./build/eod.ps1 -Message "Kit pentru client" -SigningKeyPath <cheie> -PublicKeyPath <cheie publica> -CodeSigningCertThumbprint <amprenta>
    ./build/eod.ps1 -Message "Scripturi de build" -SkipDockerSql
    ./build/eod.ps1 -Message "Migrare riscanta" -WaitSql
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Message,
    [int]$Major = -1,
    [int]$Release = -1,
    [string]$SigningKeyPath,
    [string]$PublicKeyPath,
    [string]$CodeSigningCertThumbprint,
    [string]$HostingBundlePath,
    [switch]$Kit,
    [switch]$SkipTests,
    [switch]$SqlTests,
    [switch]$SkipDockerSql,
    [switch]$FullSql,
    [switch]$WaitSql,
    [switch]$AllSql,
    [switch]$NoRestart
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
Set-Location $root
Import-Module (Join-Path $PSScriptRoot 'KitBuilder.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'SqlTestSelection.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'Delivery.psm1') -Force

function Invoke-Git { & git @args; if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') a esuat." } }

# Starea ultimei integrari SQL (build/eod-sql.ps1 sau rularea dinaintea commitului): $null daca nu a rulat niciuna.
$sqlStatusFile = Join-Path $root 'artifacts/test-sql/integrare.json'
function Get-SqlIntegrationStatus {
    if (Test-Path $sqlStatusFile) { Get-Content $sqlStatusFile -Raw | ConvertFrom-Json }
}

# Fisierele schimbate fata de commitul ultimei integrari SQL trecute, inclusiv cele necomise si cele noi; $null daca nu se pot afla.
function Get-ChangedSince([string] $Commit) {
    & git cat-file -e "$Commit^{commit}" 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    $diff = @(& git diff --name-only $Commit)
    if ($LASTEXITCODE -ne 0) { return $null }
    @($diff + @(& git ls-files --others --exclude-standard) | Where-Object { $_ } | Sort-Object -Unique)
}

# Kitul pentru client (semnat) trece obligatoriu prin integrarea SQL pe ambele servere.
$clientKit = $SigningKeyPath -and $PublicKeyPath -and $CodeSigningCertThumbprint
if ($clientKit) {
    if ($SkipTests -or $SkipDockerSql) { throw 'Kitul pentru client (semnat) cere toate testele: fara -SkipTests / -SkipDockerSql.' }
    $FullSql = [switch]$true
    $Kit = [switch]$true
}
if (-not $Kit -and ($Major -ge 0 -or $Release -ge 0)) { throw '-Major / -Release schimba versiunea kitului: se folosesc numai cu -Kit.' }

$branch = (& git rev-parse --abbrev-ref HEAD).Trim()
if ($branch -eq 'HEAD') { throw 'HEAD detasat; treceti pe un branch.' }
# Inaintea verificarilor: cu folderul curat, ce apare de aici incolo nu intra in livrare.
$uncommittedAtStart = @(Get-ErpUncommittedFiles -Root $root).Count -gt 0
$startCommit = Get-ErpHeadCommit -Root $root

& (Join-Path $PSScriptRoot 'dev-stop-backend.ps1')
& (Join-Path $PSScriptRoot 'dev-stop-frontend.ps1')

if (-not $SkipTests) {
    # Ce facea jobul „installer” din ci.yml: compilarea Release, testele unitare si testele Pester ale build-ului de kit.
    & dotnet build Erp.slnx -c Release -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Compilarea Release a esuat; nu se face commit.' }
    & dotnet test --solution Erp.slnx --filter-not-trait 'Category=Integration'
    if ($LASTEXITCODE -ne 0) { throw 'Testele au esuat; nu se face commit.' }

    if (-not (Get-Module -ListAvailable Pester | Where-Object Version -ge ([version]'5.5.0'))) {
        Install-Module Pester -MinimumVersion 5.5.0 -Force -Scope CurrentUser -SkipPublisherCheck
    }
    Import-Module Pester -MinimumVersion 5.5.0
    $pester = New-PesterConfiguration
    $pester.Run.Path = Join-Path $PSScriptRoot 'tests'
    $pester.Run.PassThru = $true
    $pester.Output.Verbosity = 'Normal'
    # Dupa rezultat, nu dupa FailedCount: un fisier de test care nu se incarca nu are teste picate, dar rularea nu e 'Passed'.
    $pesterResult = Invoke-Pester -Configuration $pester
    if ($null -eq $pesterResult -or $pesterResult.Result -cne 'Passed') { throw 'Testele Pester ale build-ului de kit au esuat; nu se face commit.' }

    # SEC-02: hook-ul de commit poate lipsi pe o clona noua; inainte de push se cauta din nou.
    & (Join-Path $PSScriptRoot 'check-secrets.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Un secret in depozit (SEC-02); nu se face push.' }

    # SEC-04: o vulnerabilitate critica cunoscuta intr-o dependenta NuGet sau npm opreste livrarea.
    & (Join-Path $PSScriptRoot 'check-vulnerabilities.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Dependente cu vulnerabilitati critice (SEC-04); nu se face commit.' }

    # Ce facea jobul „sql-integration” din ci.yml: aceleasi proiecte, in Docker; solutia e deja compilata (Debug). Implicit dupa livrare, in
    # fundal (build/eod-sql.ps1), pe SQL Server 2022 (versiunea minima: prinde ce exista doar in 2025, versiunea serverului de dezvoltare);
    # inainte de commit cu -WaitSql, cu -FullSql (si SQL Server 2025) sau dupa o integrare picata.
    $previous = Get-SqlIntegrationStatus
    if ($previous -and $previous.State -eq 'running') {
        $process = Get-Process -Id $previous.Pid -ErrorAction SilentlyContinue
        # Acelasi proces, nu un PID refolosit (ConvertFrom-Json intoarce data ca DateTime).
        if ($process -and [math]::Abs(($process.StartTime - [datetime]$previous.ProcessStart).TotalSeconds) -lt 2) {
            Write-Warning "Integrarea SQL a livrarii $($previous.Version) inca ruleaza: o opresc, o inlocuieste cea a acestei livrari."
            & taskkill /PID $previous.Pid /T /F *> $null
        }
    }
    # Livrarea obisnuita ruleaza numai proiectele atinse de ce s-a schimbat de la ultima integrare trecuta (build/SqlTestSelection.psm1);
    # toate proiectele: -Kit, -AllSql, -FullSql sau cand nu exista o integrare trecuta cu care sa compar.
    $verified = if ($previous) { $previous.VerifiedCommit ?? $(if ($previous.State -eq 'passed') { $previous.Commit }) }
    $changedFiles = if ($verified) { Get-ChangedSince $verified }
    $everything = Get-ErpSqlTestProjects
    if ($Kit -or $FullSql -or $AllSql -or $null -eq $changedFiles) {
        $sqlProjects = @($everything.Keys)
        $why = if ($Kit) { 'livrare cu kit' } elseif ($FullSql -or $AllSql) { 'la cerere' } else { 'nu exista o integrare trecuta cu care sa compar' }
    }
    else {
        $selection = Select-ErpSqlTestProjects -Root $root -Files $changedFiles
        $sqlProjects = @($selection.Projects)
        $why = if ($selection.All) { "s-a schimbat $($selection.AllReason)" }
            else { ($selection.Reasons.Keys | ForEach-Object { "$_ ($($selection.Reasons[$_]))" }) -join '; ' }
    }

    if ($SkipDockerSql) {
        Write-Warning 'Fara integrarea SQL din Docker (-SkipDockerSql).'
    }
    elseif ($sqlProjects.Count -eq 0) {
        Write-Host "Fara integrarea SQL din Docker: de la $($verified.Substring(0, 7)) nu s-a schimbat nimic din ce ating testele SQL ($($changedFiles.Count) fisiere: documentatie, interfata, configurari, build)." -ForegroundColor Yellow
    }
    else {
        # Testele de volum (Category=Volume) ruleaza numai la integrarea completa ceruta: orice kit (D7, 13.12.2026), -FullSql, -AllSql.
        $sqlVolume = $Kit -or $FullSql -or $AllSql
        $what = if ($sqlProjects.Count -eq $everything.Count) { 'toate proiectele' } else { $sqlProjects -join ', ' }
        Write-Host "Integrarea SQL: $what$(if (-not $sqlVolume) { ', fara testele de volum' }). Motiv: $why" -ForegroundColor Cyan
        if ($Kit -or $FullSql -or $WaitSql -or ($previous -and $previous.State -eq 'failed')) {
            if (-not $Kit -and -not $FullSql -and -not $WaitSql) {
                Write-Warning "Integrarea SQL a livrarii $($previous.Version) a picat ($($previous.Detail)): ruleaza acum, inainte de commit."
            }
            $servers = if ($FullSql) { @('ci', 'dev') } else { @('ci') }
            foreach ($server in $servers) {
                & (Join-Path $PSScriptRoot 'test-sql.ps1') -Server $server -NoBuild -Project $sqlProjects -NoVolume:(-not $sqlVolume)
                if ($LASTEXITCODE -ne 0) { throw "Testele de integrare SQL in Docker (-Server $server) au esuat; nu se face commit." }
            }
            $sqlPassed = $true
        }
        else {
            $sqlAfterDelivery = $true
        }
    }
}

# Testele de integrare pe serverul real al masinii; solutia e deja compilata.
if ($SqlTests) {
    & (Join-Path $PSScriptRoot 'test-sql.ps1') -Server valeria -NoBuild:(-not $SkipTests)
    if ($LASTEXITCODE -ne 0) { throw 'Testele de integrare SQL pe Valeria au esuat; nu se face commit.' }
}

# Se publica numai commitul verificat, nu ramura asa cum e acum: un commit facut intre timp de altcineva ramane local.
$commit = Save-ErpDeliveryCommit -Root $root -Message $Message -UncommittedAtStart $uncommittedAtStart -StartCommit $startCommit -Kit:$Kit
if ($commit -cne $startCommit) {
    # SEC-02: fisierele necomise la pornire au intrat abia acum in commit, deci cautarea de mai sus nu le-a vazut.
    & (Join-Path $PSScriptRoot 'check-secrets.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Un secret in commitul livrarii (SEC-02); nu se face push. Scoateti-l si refaceti commitul, ramas local.' }
}
Invoke-Git push origin "${commit}:refs/heads/$branch"
# Eticheta livrarii in starea integrarii SQL: versiunea kitului sau, fara kit, commitul.
$version = $commit.Substring(0, 7)

if ($Kit) {
# Versiunea urmatoare: AAAA.LL din data, Major.Release din ultimul tag (sau argumente), ServicePack + 1
Invoke-Git fetch --tags
$last = Get-KitVersionTags -RepoRoot $root | Sort-Object { Get-VersionSortKey $_.Version } | Select-Object -Last 1
$p = if ($last) { @($last.Version.Split('.') | ForEach-Object { [int]$_ }) + @(0, 0, 0, 0, 0) } else { @(0, 0, 1, 0, 0) }
$now = Get-Date
$mj = if ($Major -ge 0) { $Major } else { $p[2] }
$rl = if ($Release -ge 0) { $Release } else { $p[3] }
$sp = if ($p[0] -eq $now.Year -and $p[1] -eq $now.Month -and $p[2] -eq $mj -and $p[3] -eq $rl) { $p[4] + 1 } else { 1 }
$version = '{0}.{1}.{2}.{3}.{4}' -f $now.Year, $now.Month, $mj, $rl, $sp

$kitArgs = @{ Version = $version }
if ($SigningKeyPath -and $PublicKeyPath -and $CodeSigningCertThumbprint) {
    $kitArgs += @{ SigningKeyPath = $SigningKeyPath; PublicKeyPath = $PublicKeyPath; CodeSigningCertThumbprint = $CodeSigningCertThumbprint }
}
else {
    Write-Warning 'Fara chei de semnare: kit de test (nu se livreaza).'
    $kitArgs.TestKit = $true
}
$bundle = if ($HostingBundlePath) { $HostingBundlePath } else { Get-ChildItem (Join-Path $root 'artifacts\prereq') -Filter 'dotnet-hosting-*-win.exe' -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName }
if ($bundle) { $kitArgs.HostingBundlePath = $bundle }

& (Join-Path $PSScriptRoot 'package-kit.ps1') @kitArgs
Assert-ErpKitSource -Root $root -Commit $commit

# Verificarea kitului generat (PackagedKitTests, ca in ci.yml), inainte de tag.
if (-not $SkipTests) {
    $env:ERP_TEST_KIT_DIR = (Resolve-Path (Join-Path $root "artifacts/ERP-$version-kit")).Path
    $env:ERP_TEST_KIT_PUBLIC_KEY = if ($kitArgs.TestKit) { (Resolve-Path (Join-Path $root 'artifacts/kit-signing-test/kit-test-public.pem')).Path } else { (Resolve-Path $PublicKeyPath).Path }
    try {
        & dotnet test --project (Join-Path $root 'src/Setup/Erp.Setup.Tests/Erp.Setup.Tests.csproj') --filter-class Erp.Setup.Tests.Kit.PackagedKitTests
        if ($LASTEXITCODE -ne 0) { throw "Verificarea kitului $version a esuat; tagul nu se pune." }
    }
    finally {
        Remove-Item env:ERP_TEST_KIT_DIR, env:ERP_TEST_KIT_PUBLIC_KEY -ErrorAction SilentlyContinue
    }
}

Invoke-Git tag $version $commit
Invoke-Git push origin $version
Write-Host "Gata: commit $($commit.Substring(0, 7)), tag $version, kit in artifacts."
}
else {
    Write-Host "Gata: commit $($commit.Substring(0, 7)), fara kit si fara tag (kitul de testare: -Kit)."
}

if ($sqlPassed) {
    New-Item -ItemType Directory -Force (Split-Path $sqlStatusFile) | Out-Null
    [ordered]@{ State = 'passed'; Commit = $commit; VerifiedCommit = $commit; Version = $version; Projects = $sqlProjects; Finished = (Get-Date).ToString('o'); Detail = 'inainte de commit' } |
        ConvertTo-Json | Set-Content $sqlStatusFile -Encoding utf8NoBOM
}
if ($sqlAfterDelivery) {
    # Integrarea SQL a commitului livrat, in fundal; ea opreste Docker la sfarsit.
    $sqlArguments = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'eod-sql.ps1'), '-Commit', $commit, '-Version', $version, '-Project', ($sqlProjects -join ','))
    if (-not $sqlVolume) { $sqlArguments += '-NoVolume' }
    Start-Process pwsh -WindowStyle Hidden -ArgumentList $sqlArguments
    Write-Host "Integrarea SQL (SQL Server 2022) ruleaza in fundal: starea in artifacts/test-sql/integrare.json, jurnalul in integrare.log." -ForegroundColor Cyan
}
else {
    # Docker Desktop tine rezervata memoria cat ruleaza (Hyper-V): se opreste daca nu mai ruleaza niciun container; testele il pornesc singure.
    Import-Module (Join-Path $PSScriptRoot 'DockerDesktop.psm1') -Force
    Stop-ErpDocker
}

if (-not $NoRestart) {
    foreach ($s in 'dev-start-backend.ps1', 'dev-start-frontend.ps1') {
        Start-Process pwsh -WindowStyle Hidden -ArgumentList '-NoProfile', '-File', (Join-Path $PSScriptRoot $s)
    }
}

# Livrarea a reusit: codul de iesire nu ramane cel al ultimei comenzi native (de exemplu «docker info» cu Docker deja oprit).
exit 0
