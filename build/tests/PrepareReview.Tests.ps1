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

    It 'iese cu 2 la -Runda 2 cand raportul rundei 1 lipseste, fara sa scrie pachetul' {
        # Starea proprie: o cerinta completata, ca iesirea sa vina din ramura rundei 2, nu din lipsa cerintei.
        New-Item -ItemType Directory -Force $script:Folder | Out-Null
        Set-Content $script:Requirement 'cerinta completata' -Encoding utf8
        Remove-Item (Join-Path $script:Folder 'review.md'), (Join-Path $script:Folder 'review-runda1.md') -ErrorAction SilentlyContinue
        $output = (& pwsh -NoProfile -File $script:Script -Pas $script:Step -Runda 2) -join "`n"
        $LASTEXITCODE | Should -Be 2
        $output | Should -Match 'runda 2 cere'
        Test-Path (Join-Path $script:Folder 'diff.patch') | Should -BeFalse
        Test-Path (Join-Path $script:Folder 'review-runda1.md') | Should -BeFalse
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
