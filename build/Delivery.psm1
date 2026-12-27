#Requires -Version 7.4
# Commitul facut de livrare (build/eod.ps1) pentru modificarile necomise la pornirea ei.

<#
.SYNOPSIS
    Fisierele necomise ale depozitului: modificate, sterse, redenumite si noi (fiecare, si cele dintr-un folder nou), fara cele ignorate.
#>
function Get-ErpUncommittedFiles {
    param([Parameter(Mandatory)][string] $Root)

    # Git scrie numele in UTF-8, iar PowerShell le citeste cu codarea consolei: fara schimbarea ei, diacriticele ies stricate.
    $oldEncoding = [Console]::OutputEncoding
    [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
    try {
        $status = @(& git -C $Root -c core.quotepath=false status --porcelain -uall)
        if ($LASTEXITCODE -ne 0) { throw 'Starea depozitului Git nu poate fi citita.' }
    }
    finally { [Console]::OutputEncoding = $oldEncoding }
    $status | Where-Object { $_ } | ForEach-Object { $_.Substring(3) }
}

# Commitul curent al folderului de lucru.
function Get-ErpHeadCommit {
    param([Parameter(Mandatory)][string] $Root)

    $commit = & git -C $Root rev-parse --verify HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Commitul curent nu poate fi citit.' }
    "$commit".Trim()
}

<#
.SYNOPSIS
    Comite, dupa verificari, modificarile unei livrari pornite cu lucru necomis.

.DESCRIPTION
    Cu modificari necomise la pornire (-UncommittedAtStart) comite tot ce e necomis acum. Cu folderul curat la pornire, commitul livrarii e
    deja facut (GIT-02): fisierele aparute in timpul verificarilor nu au trecut prin ele si pot fi ale altcuiva, deci raman necomise si sunt
    numite intr-un avertisment. Cu -Kit opresc livrarea: kitul se construieste din folderul de lucru, deci le-ar contine fara sa fie in
    commitul cu tag.
    Intoarce commitul de publicat. Un commit facut de altcineva in timpul verificarilor (HEAD nu mai e -StartCommit) nu a trecut prin ele
    (GIT-04): cu folderul curat la pornire ramane local, numit intr-un avertisment, si se publica numai -StartCommit; cu modificari necomise
    (commitul livrarii ar sta peste el) sau cu -Kit, livrarea se opreste.
#>
function Save-ErpDeliveryCommit {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Message,
        [Parameter(Mandatory)][bool] $UncommittedAtStart,
        [Parameter(Mandatory)][string] $StartCommit,
        [switch] $Kit
    )

    $files = @(Get-ErpUncommittedFiles -Root $Root)
    $head = Get-ErpHeadCommit -Root $Root
    if ($head -cne $StartCommit) {
        $moved = "In timpul verificarilor ramura a trecut de la $($StartCommit.Substring(0, 7)) la $($head.Substring(0, 7)), un commit neverificat"
        if ($Kit -or ($UncommittedAtStart -and $files.Count -gt 0)) { throw "Livrarea s-a oprit inainte de push. ${moved}: reluati livrarea." }
        Write-Warning "${moved}: se publica numai $($StartCommit.Substring(0, 7)), restul ramane local pana la livrarea urmatoare."
    }
    if ($files.Count -eq 0) { return $StartCommit }

    if ($UncommittedAtStart) {
        & git -C $Root add -A | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'git add a esuat.' }
        & git -C $Root commit -m $Message -m 'Co-authored-by: Copilot <223556219+Copilot@users.noreply.github.com>' | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'git commit a esuat.' }
        return Get-ErpHeadCommit -Root $Root
    }

    $list = $files -join ', '
    if ($Kit) {
        throw "Livrarea cu kit s-a oprit inainte de push: in timpul verificarilor au aparut fisiere care nu sunt in commit, iar kitul le-ar contine: $list. Comiteti-le sau mutati-le, apoi reluati."
    }
    Write-Warning "In timpul verificarilor au aparut fisiere care nu intra in livrare si raman necomise: $list"
    return $StartCommit
}

<#
.SYNOPSIS
    Dupa construirea kitului, inainte de tag: folderul de lucru din care s-a construit e inca exact commitul publicat (GIT-06).
#>
function Assert-ErpKitSource {
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $Commit)

    $changed = @(Get-ErpUncommittedFiles -Root $Root)
    $head = Get-ErpHeadCommit -Root $Root
    if ($changed.Count -eq 0 -and $head -ceq $Commit) { return }
    $what = if ($changed.Count -gt 0) { "fisiere schimbate: $($changed -join ', ')" } else { "ramura e la $($head.Substring(0, 7))" }
    throw "Folderul de lucru s-a schimbat cat s-a construit kitul din commitul $($Commit.Substring(0, 7)) ($what): kitul nu primeste tag si nu se foloseste. Reluati livrarea."
}

Export-ModuleMember -Function Get-ErpUncommittedFiles, Get-ErpHeadCommit, Save-ErpDeliveryCommit, Assert-ErpKitSource
