#Requires -Version 7.4
# Testele pentru build/prepare-review.ps1: sablonul scris de -Init si iesirea cu 2 fara cerinta
# (Docs/arhitectura/bune-practici/00_Proces/CodeReview.md, sectiunea 3).

BeforeAll {
    $script:Root = (Resolve-Path (Join-Path $PSScriptRoot '..' '..')).Path
    $script:Script = Join-Path $PSScriptRoot '..' 'prepare-review.ps1'
    $script:Step = "pester-$([guid]::NewGuid().ToString('N').Substring(0, 12))"
    $script:Folder = Join-Path $script:Root "artifacts/review/$($script:Step)"
    $script:Requirement = Join-Path $script:Folder 'cerinta.md'
}

AfterAll {
    # Numai folderul creat de aceste teste.
    if (Test-Path $script:Folder) { Remove-Item $script:Folder -Recurse -Force }
}

Describe 'prepare-review.ps1' {
    It 'iese cu 2 cand cerinta lipseste' {
        & pwsh -NoProfile -File $script:Script -Pas $script:Step | Out-Null
        $LASTEXITCODE | Should -Be 2
        Test-Path $script:Requirement | Should -BeFalse
    }

    It 'scrie cu -Init sablonul cu cele cinci rubrici' {
        & pwsh -NoProfile -File $script:Script -Pas $script:Step -Init | Out-Null
        $LASTEXITCODE | Should -Be 0
        $text = Get-Content $script:Requirement -Raw
        $text | Should -Match ([regex]::Escape("# Pas $($script:Step)"))
        foreach ($heading in 'Ce se face:', 'Criterii de acceptare:', 'În afara scopului:', 'Fișiere/zone vizate:') {
            $text | Should -Match ([regex]::Escape($heading))
        }
    }

    It 'nu rescrie cu -Init o cerinta care exista' {
        New-Item -ItemType Directory -Force $script:Folder | Out-Null
        Set-Content $script:Requirement 'cerinta completata' -Encoding utf8
        & pwsh -NoProfile -File $script:Script -Pas $script:Step -Init | Out-Null
        $LASTEXITCODE | Should -Be 0
        (Get-Content $script:Requirement -Raw).Trim() | Should -Be 'cerinta completata'
    }

    It 'refuza -Init impreuna cu -Verifica' {
        & pwsh -NoProfile -File $script:Script -Pas $script:Step -Init -Verifica | Out-Null
        $LASTEXITCODE | Should -Be 2
    }

    It 'iese cu 2 la -Runda 2 cand rapoartele rundei 1 lipsesc, fara sa scrie pachetul' {
        # Starea proprie: o cerinta completata, ca iesirea sa vina din ramura rundei 2, nu din lipsa cerintei.
        New-Item -ItemType Directory -Force $script:Folder | Out-Null
        Set-Content $script:Requirement 'cerinta completata' -Encoding utf8
        Remove-Item (Join-Path $script:Folder 'review.md'), (Join-Path $script:Folder 'verificari-runda1.log') -ErrorAction SilentlyContinue
        $output = (& pwsh -NoProfile -File $script:Script -Pas $script:Step -Runda 2) -join "`n"
        $LASTEXITCODE | Should -Be 2
        $output | Should -Match 'runda 2 cere'
        Test-Path (Join-Path $script:Folder 'diff.patch') | Should -BeFalse
        Test-Path (Join-Path $script:Folder 'verificari-runda1.log') | Should -BeFalse
    }

    It 'iese cu 1 la -Verifica fara jurnal si fara raport' {
        & pwsh -NoProfile -File $script:Script -Pas $script:Step -Verifica | Out-Null
        $LASTEXITCODE | Should -Be 1
    }

    It 'iese cu 1 la -Verifica daca raportul nu e APROBAT sau fisierele nu sunt cele revizuite, fara sa scrie nimic' {
        $log = Join-Path $script:Folder 'verificari.log'
        $review = Join-Path $script:Folder 'review.md'
        Set-Content $log @("Pas: $($script:Step)", 'Runda: 1', 'Amprenta: 00', '', 'REZULTAT: TRECUT') -Encoding utf8
        Set-Content $review @('Verdict: RESPINS', 'Runda: 1', "Pas: $($script:Step)") -Encoding utf8
        $before = (Get-Content $log -Raw), (Get-Content $review -Raw)

        $output = (& pwsh -NoProfile -File $script:Script -Pas $script:Step -Verifica) -join "`n"
        $LASTEXITCODE | Should -Be 1
        $output | Should -Match 'review\.md nu are Verdict: APROBAT'
        $output | Should -Match 'fisierele nu mai sunt cele revizuite'

        # Un raport aprobat nu ajunge: amprenta din jurnal nu e a fisierelor de acum.
        Set-Content $review @('Verdict: APROBAT', 'Runda: 1', "Pas: $($script:Step)") -Encoding utf8
        $output = (& pwsh -NoProfile -File $script:Script -Pas $script:Step -Verifica) -join "`n"
        $LASTEXITCODE | Should -Be 1
        $output | Should -Not -Match 'Verdict: APROBAT'
        $output | Should -Match 'fisierele nu mai sunt cele revizuite'
        (Get-Content $log -Raw) | Should -Be $before[0]
        Test-Path (Join-Path $script:Folder 'diff.patch') | Should -BeFalse
    }
}

Describe 'prepare-review.ps1, drumul intreg' {
    BeforeAll {
        # Un depozit de proba cu scriptul lui: singura verificare ceruta e «documente», inlocuita aici cu una care poate schimba un fisier.
        $script:Trial = Join-Path $TestDrive 'proba'
        New-Item (Join-Path $script:Trial 'build') -ItemType Directory -Force | Out-Null
        Copy-Item (Join-Path $PSScriptRoot '..' 'prepare-review.ps1'), (Join-Path $PSScriptRoot '..' 'ReviewChecks.psm1') (Join-Path $script:Trial 'build')
        Set-Content (Join-Path $script:Trial 'build/check-docs.ps1') @'
if (Test-Path (Join-Path $PSScriptRoot '../artifacts/schimba')) { Add-Content (Join-Path $PSScriptRoot '../nota.md') 'altcineva' }
exit 0
'@
        Set-Content (Join-Path $script:Trial '.gitignore') 'artifacts/'
        Set-Content (Join-Path $script:Trial 'nota.md') 'v1'
        git -C $script:Trial init -q
        git -C $script:Trial config user.name t
        git -C $script:Trial config user.email t@t
        git -C $script:Trial config core.autocrlf false
        git -C $script:Trial add -A
        git -C $script:Trial commit -q -m v1

        $script:Package = Join-Path $script:Trial 'artifacts/review/P1'
        function Invoke-Prepare([string[]] $Extra) {
            $output = (& pwsh -NoProfile -File (Join-Path $script:Trial 'build/prepare-review.ps1') -Pas P1 @Extra) -join "`n"
            [pscustomobject]@{ Code = $LASTEXITCODE; Output = $output }
        }
        function Set-Review([string] $Verdict, [int] $Round) {
            Set-Content (Join-Path $script:Package 'review.md') @("Verdict: $Verdict", "Runda: $Round", 'Pas: P1') -Encoding utf8
        }
    }

    BeforeEach {
        Remove-Item (Join-Path $script:Trial 'artifacts') -Recurse -Force -ErrorAction SilentlyContinue
        New-Item $script:Package -ItemType Directory -Force | Out-Null
        Set-Content (Join-Path $script:Package 'cerinta.md') 'cerinta completata' -Encoding utf8
        Set-Content (Join-Path $script:Trial 'nota.md') 'v2'
        (Invoke-Prepare @()).Code | Should -Be 0
    }

    It 'confirma pasul aprobat si neschimbat' {
        Set-Review 'APROBAT' 1
        (Invoke-Prepare '-Verifica').Code | Should -Be 0
    }

    It 'pastreaza la -Runda 2 raportul si diff-ul primei runde si cere un raport al rundei a doua' {
        Set-Review 'RESPINS' 1
        $first = Get-Content (Join-Path $script:Package 'diff.patch') -Raw
        Set-Content (Join-Path $script:Trial 'nota.md') 'v3'
        (Invoke-Prepare '-Runda', '2').Code | Should -Be 0

        Get-Content (Join-Path $script:Package 'review-runda1.md') | Should -Contain 'Verdict: RESPINS'
        Get-Content (Join-Path $script:Package 'diff-runda1.patch') -Raw | Should -Be $first
        Get-Content (Join-Path $script:Package 'diff.patch') -Raw | Should -Match '\+v3'
        Get-Content (Join-Path $script:Package 'verificari.log') | Should -Contain 'Runda: 2'

        Set-Review 'APROBAT' 1
        $other = Invoke-Prepare '-Verifica'
        $other.Code | Should -Be 1
        $other.Output | Should -Match 'nu e pentru runda din verificari\.log'

        Set-Review 'APROBAT' 2
        (Invoke-Prepare '-Verifica').Code | Should -Be 0
    }

    It 'trece la runda urmatoare si fara verdict, cu rapoartele specialistilor din runda dinainte' {
        # Runda 1: numai specialistul SQL; constatarea lui schimba pachetul, deci nu se cere verdict (CodeReview.md, sectiunea 5).
        Set-Content (Join-Path $script:Package 'review-sql.md') 'Specialist: SQL · Pas: P1 · Runda: 1' -Encoding utf8
        Set-Content (Join-Path $script:Trial 'nota.md') 'v3'
        (Invoke-Prepare '-Runda', '2').Code | Should -Be 0
        Get-Content (Join-Path $script:Package 'review-sql-runda1.md') | Should -Match 'Runda: 1$'
        Get-Content (Join-Path $script:Package 'verificari-runda1.log') | Should -Contain 'Runda: 1'

        # Runda 2 n-a primit inca niciun raport: cel din runda 1 nu tine locul lui.
        $early = Invoke-Prepare '-Runda', '3'
        $early.Code | Should -Be 2
        $early.Output | Should -Match 'rapoartele rundei 2'

        # O runda sarita nu trece: niciun raport nu e al rundei 3.
        (Invoke-Prepare '-Runda', '4').Code | Should -Be 2

        Set-Content (Join-Path $script:Package 'review-csharp.md') 'Specialist: C# · Pas: P1 · Runda: 2' -Encoding utf8
        Set-Content (Join-Path $script:Trial 'nota.md') 'v4'
        (Invoke-Prepare '-Runda', '3').Code | Should -Be 0
        Test-Path (Join-Path $script:Package 'review-csharp-runda2.md') | Should -BeTrue
        Test-Path (Join-Path $script:Package 'review-sql-runda2.md') | Should -BeFalse
        Get-Content (Join-Path $script:Package 'diff-runda2.patch') -Raw | Should -Match '\+v3'
        Set-Review 'APROBAT' 3
        (Invoke-Prepare '-Verifica').Code | Should -Be 0
    }

    It 'refuza rapoartele unei runde al carei pachet nu a fost regenerat' {
        # Raportul spune runda 2, dar jurnalul si diff-ul din folder sunt inca ale rundei 1 (R195).
        Set-Review 'RESPINS' 2
        $stale = Invoke-Prepare '-Runda', '3'
        $stale.Code | Should -Be 2
        $stale.Output | Should -Match 'cere pachetul si rapoartele rundei 2'
        Test-Path (Join-Path $script:Package 'review-runda2.md') | Should -BeFalse
    }

    It 'pastreaza arhiva cand aceeasi runda se ruleaza din nou' {
        Set-Review 'RESPINS' 1
        $first = Get-Content (Join-Path $script:Package 'diff.patch') -Raw
        foreach ($text in 'v3', 'v4') {
            Set-Content (Join-Path $script:Trial 'nota.md') $text
            (Invoke-Prepare '-Runda', '2').Code | Should -Be 0
        }
        Get-Content (Join-Path $script:Package 'diff-runda1.patch') -Raw | Should -Be $first
        Get-Content (Join-Path $script:Package 'diff.patch') -Raw | Should -Match '\+v4'
    }

    It 'refuza la -Verifica un raport mai vechi decat jurnalul' {
        Set-Review 'APROBAT' 1
        (Get-Item (Join-Path $script:Package 'review.md')).LastWriteTimeUtc = (Get-Item (Join-Path $script:Package 'verificari.log')).LastWriteTimeUtc.AddMinutes(-1)
        $old = Invoke-Prepare '-Verifica'
        $old.Code | Should -Be 1
        $old.Output | Should -Match 'mai vechi decat verificari\.log'
    }

    It 'pica daca fisierele se schimba in timpul verificarilor' {
        Set-Content (Join-Path $script:Trial 'artifacts/schimba') 'da'
        (Invoke-Prepare @()).Code | Should -Be 1
        (Get-Content (Join-Path $script:Package 'verificari.log'))[-1] | Should -Be 'REZULTAT: PICAT (fisiere-schimbate)'
    }
}
