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

<#
.SYNOPSIS
    Comite, dupa verificari, modificarile unei livrari pornite cu lucru necomis.

.DESCRIPTION
    Cu modificari necomise la pornire (-UncommittedAtStart) comite tot ce e necomis acum. Cu folderul curat la pornire, commitul livrarii e
    deja facut (GIT-02): fisierele aparute in timpul verificarilor nu au trecut prin ele si pot fi ale altcuiva, deci raman necomise si sunt
    numite intr-un avertisment. Cu -Kit opresc livrarea: kitul se construieste din folderul de lucru, deci le-ar contine fara sa fie in
    commitul cu tag.
#>
function Save-ErpDeliveryCommit {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Message,
        [Parameter(Mandatory)][bool] $UncommittedAtStart,
        [switch] $Kit
    )

    $files = @(Get-ErpUncommittedFiles -Root $Root)
    if ($files.Count -eq 0) { return }

    if ($UncommittedAtStart) {
        & git -C $Root add -A
        if ($LASTEXITCODE -ne 0) { throw 'git add a esuat.' }
        & git -C $Root commit -m $Message -m 'Co-authored-by: Copilot <223556219+Copilot@users.noreply.github.com>'
        if ($LASTEXITCODE -ne 0) { throw 'git commit a esuat.' }
        return
    }

    $list = $files -join ', '
    if ($Kit) {
        throw "Livrarea cu kit s-a oprit inainte de push: in timpul verificarilor au aparut fisiere care nu sunt in commit, iar kitul le-ar contine: $list. Comiteti-le sau mutati-le, apoi reluati."
    }
    Write-Warning "In timpul verificarilor au aparut fisiere care nu intra in livrare si raman necomise: $list"
}

Export-ModuleMember -Function Get-ErpUncommittedFiles, Save-ErpDeliveryCommit
