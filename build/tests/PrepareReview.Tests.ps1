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
}
