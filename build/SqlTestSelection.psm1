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

Export-ModuleMember -Function Get-ErpSqlTestProjects, Select-ErpSqlTestProjects
