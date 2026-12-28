#Requires -Version 7.4
# Commitul facut de livrare (build/Delivery.psm1, folosit de build/eod.ps1), in depozite Git de proba.

BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '..' 'Delivery.psm1') -Force

    # Depozitul dupa commitul local al pasului: un fisier urmarit si artifacts/ ignorat.
    function New-Repository {
        $repo = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        New-Item (Join-Path $repo 'artifacts') -ItemType Directory -Force | Out-Null
        git -C $repo init -q
        git -C $repo config user.name t
        git -C $repo config user.email t@t
        git -C $repo config core.autocrlf false
        Set-Content (Join-Path $repo '.gitignore') 'artifacts/'
        Set-Content (Join-Path $repo 'urmarit.txt') 'v1'
        git -C $repo add -A
        git -C $repo commit -q -m 'pasul livrat'
        $repo
    }

    # Ce schimba altcineva cat ruleaza verificarile: un fisier urmarit si unul nou.
    function Add-ForeignChanges([string] $Repo) {
        Set-Content (Join-Path $Repo 'urmarit.txt') 'v2'
        Set-Content (Join-Path $Repo 'nou.txt') 'nou'
    }

    function Add-ForeignCommit([string] $Repo) {
        Set-Content (Join-Path $Repo 'strain.txt') 'strain'
        git -C $Repo add -A
        git -C $Repo commit -q -m 'commit strain'
    }

    function Get-Subjects([string] $Repo) { @(git -C $Repo log --format=%s) }
}

Describe 'Get-ErpUncommittedFiles' {
    It 'da fisierele modificate si noi, fara cele ignorate' {
        $repo = New-Repository
        Set-Content (Join-Path $repo 'artifacts/jurnal.log') 'x'
        @(Get-ErpUncommittedFiles -Root $repo).Count | Should -Be 0
        Add-ForeignChanges $repo
        @(Get-ErpUncommittedFiles -Root $repo | Sort-Object) | Should -Be @('nou.txt', 'urmarit.txt')
    }

    It 'numeste fiecare fisier dintr-un folder nou, nu numai folderul' {
        $repo = New-Repository
        New-Item (Join-Path $repo 'Docs/nou') -ItemType Directory -Force | Out-Null
        Set-Content (Join-Path $repo 'Docs/nou/a.md') 'a'
        Set-Content (Join-Path $repo 'Docs/nou/b.md') 'b'
        @(Get-ErpUncommittedFiles -Root $repo | Sort-Object) | Should -Be @('Docs/nou/a.md', 'Docs/nou/b.md')
    }

    It 'citeste numele cu diacritice si pe o consola care nu e pe UTF-8, fara sa schimbe consola' {
        $repo = New-Repository
        Set-Content (Join-Path $repo 'notă-fiscală.txt') 'x'
        $before = [Console]::OutputEncoding
        try {
            [Console]::OutputEncoding = [System.Text.Encoding]::Latin1
            $files = @(Get-ErpUncommittedFiles -Root $repo)
            $after = [Console]::OutputEncoding.WebName
        }
        finally { [Console]::OutputEncoding = $before }
        $files | Should -Be @('notă-fiscală.txt')
        $after | Should -Be ([System.Text.Encoding]::Latin1.WebName)
    }

    It 'se opreste cand starea depozitului nu poate fi citita, nu o ia drept folder curat' {
        $folder = Join-Path $TestDrive 'fara-git'
        New-Item $folder -ItemType Directory | Out-Null
        Set-Content (Join-Path $folder '.git') 'gitdir: lipsa'
        { Get-ErpUncommittedFiles -Root $folder 2>$null } | Should -Throw 'Starea depozitului Git nu poate fi citita.'
    }
}

Describe 'Save-ErpDeliveryCommit' {
    It 'cu folderul curat la pornire, nu comite ce a aparut intre timp si numeste fisierele' {
        $repo = New-Repository
        Add-ForeignChanges $repo
        Save-ErpDeliveryCommit -Root $repo -Message 'livrare' -UncommittedAtStart $false -StartCommit (Get-ErpHeadCommit -Root $repo) -WarningVariable warnings -WarningAction SilentlyContinue |
            Should -Be (Get-ErpHeadCommit -Root $repo)
        Get-Subjects $repo | Should -Be @('pasul livrat')
        @(Get-ErpUncommittedFiles -Root $repo | Sort-Object) | Should -Be @('nou.txt', 'urmarit.txt')
        "$warnings" | Should -Match 'urmarit\.txt'
        "$warnings" | Should -Match 'nou\.txt'
    }

    It 'cu modificari necomise la pornire, comite tot ce e necomis, cu mesajul si coautorul livrarii' -ForEach @(@{ Kit = $false }, @{ Kit = $true }) {
        $repo = New-Repository
        Add-ForeignChanges $repo
        $delivered = Save-ErpDeliveryCommit -Root $repo -Message 'livrare' -UncommittedAtStart $true -StartCommit (Get-ErpHeadCommit -Root $repo) -Kit:$Kit
        $delivered | Should -Be (Get-ErpHeadCommit -Root $repo)
        Get-Subjects $repo | Should -Be @('livrare', 'pasul livrat')
        git -C $repo log -1 --format=%b | Out-String | Should -Match 'Co-authored-by: Copilot'
        @(git -C $repo show --name-only --format= HEAD | Sort-Object) | Should -Be @('nou.txt', 'urmarit.txt')
        @(Get-ErpUncommittedFiles -Root $repo).Count | Should -Be 0
    }

    It 'nu face commit cand nu e nimic necomis (modificari la pornire: <AtStart>)' -ForEach @(@{ AtStart = $false }, @{ AtStart = $true }) {
        $repo = New-Repository
        Save-ErpDeliveryCommit -Root $repo -Message 'livrare' -UncommittedAtStart $AtStart -StartCommit (Get-ErpHeadCommit -Root $repo) -Kit -WarningVariable warnings |
            Should -Be (Get-ErpHeadCommit -Root $repo)
        Get-Subjects $repo | Should -Be @('pasul livrat')
        $warnings | Should -BeNullOrEmpty
    }

    It 'opreste livrarea cu kit cand fisierele aparute nu sunt in commit' {
        $repo = New-Repository
        Add-ForeignChanges $repo
        { Save-ErpDeliveryCommit -Root $repo -Message 'livrare' -UncommittedAtStart $false -StartCommit (Get-ErpHeadCommit -Root $repo) -Kit } | Should -Throw '*inainte de push*nou.txt*'
        Get-Subjects $repo | Should -Be @('pasul livrat')
    }

    It 'se opreste cand commitul e refuzat (hook-ul pre-commit)' {
        $repo = New-Repository
        Add-ForeignChanges $repo
        Set-Content (Join-Path $repo '.git/hooks/pre-commit') "#!/bin/sh`nexit 1" -NoNewline
        { Save-ErpDeliveryCommit -Root $repo -Message 'livrare' -UncommittedAtStart $true -StartCommit (Get-ErpHeadCommit -Root $repo) } | Should -Throw 'git commit a esuat.'
        Get-Subjects $repo | Should -Be @('pasul livrat')
    }

    It 'cu un commit strain facut intre timp, publica numai commitul verificat si il numeste pe celalalt' {
        $repo = New-Repository
        $start = Get-ErpHeadCommit -Root $repo
        Add-ForeignCommit $repo
        Save-ErpDeliveryCommit -Root $repo -Message 'livrare' -UncommittedAtStart $false -StartCommit $start -WarningVariable warnings -WarningAction SilentlyContinue |
            Should -Be $start
        "$warnings" | Should -Match (Get-ErpHeadCommit -Root $repo).Substring(0, 7)
        Get-Subjects $repo | Should -Be @('commit strain', 'pasul livrat')
    }

    It 'nu isi pune commitul peste unul strain facut intre timp' {
        $repo = New-Repository
        $start = Get-ErpHeadCommit -Root $repo
        Add-ForeignCommit $repo
        Add-ForeignChanges $repo
        { Save-ErpDeliveryCommit -Root $repo -Message 'livrare' -UncommittedAtStart $true -StartCommit $start } | Should -Throw '*inainte de push*neverificat*'
        Get-Subjects $repo | Should -Be @('commit strain', 'pasul livrat')
    }

    It 'opreste livrarea cu kit la un commit strain facut intre timp' {
        $repo = New-Repository
        $start = Get-ErpHeadCommit -Root $repo
        Add-ForeignCommit $repo
        { Save-ErpDeliveryCommit -Root $repo -Message 'livrare' -UncommittedAtStart $false -StartCommit $start -Kit } | Should -Throw '*neverificat*'
    }
}

Describe 'Assert-ErpKitSource' {
    It 'accepta folderul neschimbat de la commitul publicat' {
        $repo = New-Repository
        { Assert-ErpKitSource -Root $repo -Commit (Get-ErpHeadCommit -Root $repo) } | Should -Not -Throw
    }

    It 'refuza kitul cand un fisier s-a schimbat cat s-a construit' {
        $repo = New-Repository
        Add-ForeignChanges $repo
        { Assert-ErpKitSource -Root $repo -Commit (Get-ErpHeadCommit -Root $repo) } | Should -Throw '*urmarit.txt*nu primeste tag*'
    }

    It 'refuza kitul cand ramura a trecut la alt commit' {
        $repo = New-Repository
        $start = Get-ErpHeadCommit -Root $repo
        Add-ForeignCommit $repo
        { Assert-ErpKitSource -Root $repo -Commit $start } | Should -Throw '*nu primeste tag*'
    }
}

Describe 'eod.ps1' {
    It 'publica numai commitul intors de verificare si verifica sursa kitului inainte de tag' {
        # Livrarea intreaga ar porni toata suita; aici se tine numai legatura cu functiile de mai sus.
        $text = Get-Content (Join-Path $PSScriptRoot '..' 'eod.ps1') -Raw
        $text | Should -Match '(?s)\$startCommit = Get-ErpHeadCommit.*\$commit = Save-ErpDeliveryCommit [^\r\n]*-StartCommit \$startCommit[^\r\n]*\r?\nif \(\$commit -cne \$startCommit\) \{\r?\n(?:    [^\r\n]*\r?\n)+\}\r?\nInvoke-Git push origin "\$\{commit\}:refs/heads/\$branch"'
        # SEC-02: commitul facut acum din fisierele necomise se cauta de secrete inainte de push, si cu -SkipTests.
        $text | Should -Match "(?s)if \(\`$commit -cne \`$startCommit\) \{[^}]*check-secrets\.ps1'\)\r?\n\s*if \(\`$LASTEXITCODE -ne 0\) \{ throw "
        $text | Should -Match "(?s)package-kit\.ps1'\) @kitArgs\r?\nAssert-ErpKitSource -Root \`$root -Commit \`$commit.*Invoke-Git tag"
        $text | Should -Not -Match 'push origin \$branch'
    }
}
