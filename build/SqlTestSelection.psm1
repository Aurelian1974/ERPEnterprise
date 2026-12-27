#Requires -Version 7.4
# Proiectele de integrare SQL (build/test-sql.ps1) si alegerea celor atinse de un set de fisiere schimbate (build/eod.ps1).

<#
.SYNOPSIS
    Proiectele de integrare SQL, in ordinea din rezumat: nume (parametrul -Project al test-sql.ps1) -> csproj.
#>
function Get-ErpSqlTestProjects {
    [ordered]@{
        Setup        = 'src/Setup/Erp.Setup.Tests/Erp.Setup.Tests.csproj'
        Core         = 'src/Modules/Core/Erp.Core.Tests/Erp.Core.Tests.csproj'
        Auth         = 'src/Auth/Erp.Auth.Tests/Erp.Auth.Tests.csproj'
        Finance      = 'src/Modules/Finance/Erp.Finance.Tests/Erp.Finance.Tests.csproj'
        Inventory    = 'src/Modules/Inventory/Erp.Inventory.Tests/Erp.Inventory.Tests.csproj'
        Purchasing   = 'src/Modules/Purchasing/Erp.Purchasing.Tests/Erp.Purchasing.Tests.csproj'
        Sales        = 'src/Modules/Sales/Erp.Sales.Tests/Erp.Sales.Tests.csproj'
        Integrations = 'src/Modules/Integrations/Erp.Integrations.Tests/Erp.Integrations.Tests.csproj'
        FixedAssets  = 'src/Modules/FixedAssets/Erp.FixedAssets.Tests/Erp.FixedAssets.Tests.csproj'
    }
}

# Folderele (relative la radacina, cu /) ale proiectului si ale tuturor proiectelor de care depinde, direct sau indirect (ProjectReference).
function Get-ProjectClosure([string] $Root, [string] $Project, [hashtable] $Seen) {
    $full = [IO.Path]::GetFullPath((Join-Path $Root $Project))
    if ($Seen.ContainsKey($full)) { return }
    $Seen[$full] = $true
    if (-not (Test-Path $full)) { throw "Proiectul $Project lipseste." }
    foreach ($match in [regex]::Matches((Get-Content $full -Raw), '<ProjectReference\s+Include="([^"]+)"')) {
        $reference = [IO.Path]::GetFullPath((Join-Path (Split-Path $full -Parent) ($match.Groups[1].Value -replace '\\', '/')))
        Get-ProjectClosure -Root $Root -Project ([IO.Path]::GetRelativePath($Root, $reference)) -Seen $Seen
    }
}

<#
.SYNOPSIS
    Proiectele de integrare SQL atinse de fisierele schimbate (cai relative la radacina depozitului, cu /).

.DESCRIPTION
    Un fisier dintr-un proiect atinge proiectele de test care depind de el (direct sau indirect, dupa ProjectReference); un script .sql
    atinge in plus Setup (instalarea, migratiile si actualizarea ruleaza toate scripturile). Documentatia, interfata React si configurarile
    editorului nu ating nimic. Fisierele de build comune tuturor proiectelor, uneltele rularii de teste si orice fisier pe care regulile
    nu il recunosc cer toate proiectele (All = $true). Intoarce All, Projects (in ordinea din Get-ErpSqlTestProjects) si Reasons
    (proiect -> primul fisier care l-a cerut).

    Ce nu acopera: efectul unei schimbari SQL dintr-un modul asupra testelor altui modul care nu depinde de el in cod (aceeasi baza,
    vederile rpt, evenimente). De aceea integrarea completa ramane obligatorie pentru kitul clientului si la cerere (eod.ps1 -FullSql).
#>
function Select-ErpSqlTestProjects {
    param(
        [Parameter(Mandatory)][string] $Root,
        [string[]] $Files = @()
    )
    $projects = Get-ErpSqlTestProjects
    $closures = @{}
    foreach ($name in $projects.Keys) {
        $seen = @{}
        Get-ProjectClosure -Root $Root -Project $projects[$name] -Seen $seen
        $closures[$name] = @($seen.Keys | ForEach-Object { ([IO.Path]::GetRelativePath($Root, (Split-Path $_ -Parent)) -replace '\\', '/') + '/' })
    }
    # Toate proiectele din src, ca un fisier sa fie atribuit proiectului lui (cel mai adanc folder cu csproj).
    $allProjects = @(Get-ChildItem (Join-Path $Root 'src') -Recurse -Filter *.csproj -File |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj|node_modules)[\\/]' } |
        ForEach-Object { ([IO.Path]::GetRelativePath($Root, $_.DirectoryName) -replace '\\', '/') + '/' } |
        Sort-Object Length -Descending)

    $reasons = [ordered]@{}
    $all = $false
    $allReason = $null
    $add = { param($name, $file) if (-not $reasons.Contains($name)) { $reasons[$name] = $file } }
    foreach ($file in $Files | Where-Object { $_ }) {
        $path = $file -replace '\\', '/'
        if ($path -match '^(Docs/|src/Web/erp-web/|\.github/|\.claude/|\.vscode/|\.githooks/)' -or $path -match '\.md$') { continue }
        if ($path -match '^build/') {
            # Uneltele rularii de teste schimba felul in care ruleaza toate; datele demonstrative intra in testele Setup; restul nu atinge testele SQL.
            if ($path -match '^build/(test-sql\.ps1|DockerDesktop\.psm1|SqlTestSelection\.psm1)$') { $all = $true; $allReason ??= $path }
            elseif ($path -match '\.sql$') { & $add 'Setup' $path }
            continue
        }
        $owner = $allProjects | Where-Object { $path.StartsWith($_, [StringComparison]::Ordinal) } | Select-Object -First 1
        if (-not $owner) {
            # Directory.Build.props, Directory.Packages.props, global.json, Erp.slnx si orice altceva nerecunoscut: toate proiectele.
            $all = $true
            $allReason ??= $path
            continue
        }
        foreach ($name in $projects.Keys) {
            if ($closures[$name] -contains $owner) { & $add $name $path }
        }
        if ($path -match '\.sql$') { & $add 'Setup' $path }
    }

    [pscustomobject]@{
        All       = $all
        AllReason = $allReason
        Projects  = @($projects.Keys | Where-Object { $all -or $reasons.Contains($_) })
        Reasons   = $reasons
    }
}

<#
.SYNOPSIS
    Spune daca jurnalul unei parti picate (dotnet test --output Detailed) arata numai picari de infrastructura: are cel putin un test
    picat si fiecare test picat are eroarea de deschidere a conexiunii la SQL Server (serverul din container nu a raspuns sub incarcare,
    R206). Numai o asemenea parte se reia in test-sql.ps1; o asertiune, alta exceptie sau o parte picata fara teste picate nu se reiau.
    Testul care are si asertiune picata, si eroarea de conexiune (de exemplu la eliberarea resurselor) e o asertiune picata.
#>
function Test-ErpSqlInfrastructureFailure {
    param([AllowEmptyString()] [string] $LogText)

    $signature = 'A network-related or instance-specific error occurred while establishing a connection to SQL Server'
    # Blocul unui test: randul lui „failed <nume>” si randurile indentate de sub el (mesajul si stiva). Primul rand neindentat il
    # incheie: rezultatul altui test, randul asamblarii sau rezumatul rularii nu tin de testul picat.
    $failed = 0
    $inBlock = $false
    $hasSignature = $false
    foreach ($line in ($LogText -split '\r?\n')) {
        if ($line -match '^failed \S') {
            if ($inBlock -and -not $hasSignature) { return $false }
            $failed++
            $inBlock = $true
            $hasSignature = $false
        }
        elseif ($inBlock -and ($line -eq '' -or $line -match '^\s')) {
            if ($line -match '\bAssert\.\w+\(\) Failure') { return $false }
            if ($line.Contains($signature, [StringComparison]::Ordinal)) { $hasSignature = $true }
        }
        elseif ($inBlock) {
            if (-not $hasSignature) { return $false }
            $inBlock = $false
        }
    }
    if ($inBlock -and -not $hasSignature) { return $false }
    return $failed -gt 0
}

<#
.SYNOPSIS
    Reluarea picarilor de infrastructura din test-sql.ps1 (R206). Primeste rezultatele partilor (Name, Code, Failed, Minutes, Log) si
    blocul care mai ruleaza o data o parte, dupa nume. Partea picata al carei jurnal arata numai erori de deschidere a conexiunii
    (Test-ErpSqlInfrastructureFailure) se reia o singura data: jurnalul primei incercari se muta in <parte>.incercarea1.log, iar
    rezultatul reluarii il inlocuieste pe al ei, cu duratele adunate. Orice alt esec ramane cum e. Reluarea care nu intoarce exact un
    rezultat lasa partea picata, cu jurnalul primei incercari. Intoarce Results (in ordinea primita) si Retried (parte -> jurnalul
    primei incercari).
#>
function Invoke-ErpSqlInfrastructureRetry {
    param(
        [Parameter(Mandatory)] [AllowEmptyCollection()] [object[]] $Results,
        [Parameter(Mandatory)] [string] $LogFolder,
        [Parameter(Mandatory)] [scriptblock] $Rerun
    )

    $retried = [ordered]@{}
    $final = foreach ($r in $Results) {
        # O parte fara jurnal (procesul nu a pornit) nu e picare de infrastructura cunoscuta: ramane picata.
        $logText = (Test-Path -LiteralPath $r.Log) ? [string] (Get-Content -LiteralPath $r.Log -Raw) : ''
        if ($r.Code -eq 0 -or -not (Test-ErpSqlInfrastructureFailure $logText)) { $r; continue }
        $first = Join-Path $LogFolder "$($r.Name).incercarea1.log"
        Move-Item -LiteralPath $r.Log $first -Force
        Write-Warning "$($r.Name): $($r.Failed) test(e) cu eroare de conexiune la SQL Server (infrastructura); reiau partea, singura. Prima incercare: $first"
        $again = @(& $Rerun $r.Name)
        $retried[$r.Name] = $first
        if ($again.Count -ne 1) { $r.Log = $first; $r; continue }
        $again[0].Minutes = [math]::Round($r.Minutes + $again[0].Minutes, 1)
        $again[0]
    }
    [pscustomobject]@{ Results = @($final); Retried = $retried }
}

<#
.SYNOPSIS
    Scrie un fisier dintr-o revizie Git, octet cu octet; intoarce $false (si nu lasa fisierul) cand revizia nu il are.
.DESCRIPTION
    Redirectarea directa a unei comenzi native pastreaza octetii (PowerShell 7.4). Printr-un pipeline, textul ar fi citit cu codarea
    consolei, iar diacriticele ar iesi stricate pe o consola care nu e pe UTF-8.
#>
function Save-ErpRevisionFile {
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Revision,
        [Parameter(Mandatory)][string] $Path,
        [Parameter(Mandatory)][string] $Destination
    )

    & git -C $Root show "${Revision}:$Path" 2>$null > $Destination
    if ($LASTEXITCODE -eq 0) { return $true }
    Remove-Item -LiteralPath $Destination -ErrorAction SilentlyContinue
    return $false
}

Export-ModuleMember -Function Save-ErpRevisionFile, Get-ErpSqlTestProjects, Select-ErpSqlTestProjects, Test-ErpSqlInfrastructureFailure, Invoke-ErpSqlInfrastructureRetry
