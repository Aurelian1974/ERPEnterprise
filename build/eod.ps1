<#
.SYNOPSIS
    End of day (GIT-06): commit, push, kit nou si tag pe commit.
.DESCRIPTION
    Inlocuieste CI-ul de backend din GitHub (ci.yml ruleaza doar manual, GIT-04, 09.12.2026); pe GitHub ruleaza automat doar ci-web.yml.
    1. opreste serviciile dev (blocheaza build-ul); compilare Release (avertismente = erori), testele unitare .NET, testele Pester ale
       build-ului de kit si testele de integrare SQL in Docker (build/test-sql.ps1): implicit pe SQL Server 2022, versiunea minima suportata
       (-Server ci); cu -FullSql si pe SQL Server 2025 CU11, copia serverului de dezvoltare (-Server dev); ambele
       SQL_Latin1_General_CP1_CS_AS. Integrarea se sare singura daca de la ultimul tag (ultima livrare) s-au schimbat numai fisiere care
       nu ajung in baza sau in backend: Docs, *.md, interfata React (src/Web/erp-web), .github, .claude, .vscode. Cu -SqlTests si pe
       serverul masinii (-Server valeria); orice esec opreste inainte de commit;
    2. commit (daca exista modificari) si push pe branch-ul curent;
    3. calculeaza versiunea urmatoare AAAA.LL.Major.Release.ServicePack din ultimul tag;
    4. construieste kitul (de test daca lipsesc cheile de semnare) din commitul trimis si il verifica (PackagedKitTests);
    5. pune tagul pe commit si il publica; opreste Docker Desktop daca nu mai ruleaza niciun container (memoria revine la Windows);
       reporneste serviciile dev.
    -SkipTests sare toate testele; -SkipDockerSql sare integrarea SQL din Docker si cand s-a schimbat cod (de exemplu numai scripturi de build);
    -FullSql ruleaza integrarea pe ambele servere (o data pe zi). Un kit pentru client (cu cheile de semnare) activeaza singur -FullSql,
    fara saritul automat, si refuza -SkipTests / -SkipDockerSql.
    Major si Release se schimba manual cu -Major / -Release; ServicePack creste automat.
.EXAMPLE
    ./build/eod.ps1 -Message "Corectie licente"
    ./build/eod.ps1 -Message "Sfarsitul zilei" -SqlTests
    ./build/eod.ps1 -Message "Kit pentru client" -SigningKeyPath <cheie> -PublicKeyPath <cheie publica> -CodeSigningCertThumbprint <amprenta>
    ./build/eod.ps1 -Message "Scripturi de build" -SkipDockerSql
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
    [switch]$SkipTests,
    [switch]$SqlTests,
    [switch]$SkipDockerSql,
    [switch]$FullSql,
    [switch]$NoRestart
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
Set-Location $root
Import-Module (Join-Path $PSScriptRoot 'KitBuilder.psm1') -Force

function Invoke-Git { & git @args; if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') a esuat." } }

# Fisierele care nu ajung in baza sau in backend: schimbarile numai in ele nu cer integrarea SQL (la fel ca paths-ignore din ci.yml).
function Test-NonBackendPath([string] $Path) {
    $Path -match '^(Docs/|src/Web/erp-web/|\.github/|\.claude/|\.vscode/)' -or $Path -match '\.md$'
}

# Fisierele schimbate de la ultimul tag de kit (ultima livrare), inclusiv cele necomise si cele noi; Known = $false daca nu exista tag.
function Get-ChangedSinceLastDelivery {
    $last = Get-KitVersionTags -RepoRoot $root | Sort-Object { Get-VersionSortKey $_.Version } | Select-Object -Last 1
    if (-not $last) { return [pscustomobject]@{ Known = $false; Since = $null; Files = @() } }
    $diff = @(& git diff --name-only $last.Tag)
    if ($LASTEXITCODE -ne 0) { return [pscustomobject]@{ Known = $false; Since = $last.Tag; Files = @() } }
    $files = $diff + @(& git ls-files --others --exclude-standard)
    [pscustomobject]@{ Known = $true; Since = $last.Tag; Files = @($files | Where-Object { $_ } | Sort-Object -Unique) }
}

# Kitul pentru client (semnat) trece obligatoriu prin integrarea SQL pe ambele servere.
$clientKit = $SigningKeyPath -and $PublicKeyPath -and $CodeSigningCertThumbprint
if ($clientKit) {
    if ($SkipTests -or $SkipDockerSql) { throw 'Kitul pentru client (semnat) cere toate testele: fara -SkipTests / -SkipDockerSql.' }
    $FullSql = [switch]$true
}

$branch = (& git rev-parse --abbrev-ref HEAD).Trim()
if ($branch -eq 'HEAD') { throw 'HEAD detasat; treceti pe un branch.' }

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
    if ((Invoke-Pester -Configuration $pester).FailedCount -gt 0) { throw 'Testele Pester ale build-ului de kit au esuat; nu se face commit.' }

    # Ce facea jobul „sql-integration” din ci.yml: aceleasi proiecte, in Docker; solutia e deja compilata (Debug). Implicit SQL Server 2022
    # (versiunea minima: prinde ce exista doar in 2025, versiunea serverului de dezvoltare); -FullSql adauga SQL Server 2025.
    $changed = Get-ChangedSinceLastDelivery
    $codeChanged = -not $changed.Known -or @($changed.Files | Where-Object { -not (Test-NonBackendPath $_) }).Count -gt 0
    if ($SkipDockerSql) {
        Write-Warning 'Fara integrarea SQL din Docker (-SkipDockerSql).'
    }
    elseif (-not $codeChanged -and -not $FullSql) {
        Write-Host "Fara integrarea SQL din Docker: de la $($changed.Since) s-au schimbat numai documentatie, interfata sau configurari ($($changed.Files.Count) fisiere)." -ForegroundColor Yellow
    }
    else {
        $servers = if ($FullSql) { @('ci', 'dev') } else { @('ci') }
        foreach ($server in $servers) {
            & (Join-Path $PSScriptRoot 'test-sql.ps1') -Server $server -NoBuild
            if ($LASTEXITCODE -ne 0) { throw "Testele de integrare SQL in Docker (-Server $server) au esuat; nu se face commit." }
        }
    }
}

# Testele de integrare pe serverul real al masinii; solutia e deja compilata.
if ($SqlTests) {
    & (Join-Path $PSScriptRoot 'test-sql.ps1') -Server valeria -NoBuild:(-not $SkipTests)
    if ($LASTEXITCODE -ne 0) { throw 'Testele de integrare SQL pe Valeria au esuat; nu se face commit.' }
}

if (& git status --porcelain) {
    Invoke-Git add -A
    Invoke-Git commit -m $Message -m 'Co-authored-by: Copilot <223556219+Copilot@users.noreply.github.com>'
}
Invoke-Git push origin $branch
$commit = (& git rev-parse HEAD).Trim()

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

# Docker Desktop tine rezervata memoria cat ruleaza (Hyper-V): se opreste daca nu mai ruleaza niciun container; testele il pornesc singure.
Import-Module (Join-Path $PSScriptRoot 'DockerDesktop.psm1') -Force
Stop-ErpDocker

if (-not $NoRestart) {
    foreach ($s in 'dev-start-backend.ps1', 'dev-start-frontend.ps1') {
        Start-Process pwsh -WindowStyle Hidden -ArgumentList '-NoProfile', '-File', (Join-Path $PSScriptRoot $s)
    }
}
