#Requires -Version 7.4
# Alegerea verificarilor unui pas dupa fisierele atinse (build/ReviewChecks.psm1, folosita de build/prepare-review.ps1).

BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '..' 'ReviewChecks.psm1') -Force
    function Names([string[]] $Files) { @((Get-ErpReviewChecks -Files $Files) | ForEach-Object Name) }
}

Describe 'Get-ErpReviewChecks' {
    It 'cere compilarea si testele unitare pentru cod C#' {
        Names @('src/Modules/Sales/Erp.Sales.Application/X.cs') | Should -Be @('compilare', 'teste-unitare')
    }

    It 'adauga verificarea scripturilor la un fisier SQL' {
        Names @('src/Modules/Sales/Erp.Sales.Infrastructure/Database/Migrations/2026.12.001_X.sql') | Should -Be @('compilare', 'teste-unitare', 'scripturi-sql')
    }

    It 'cere numai verificarile interfetei pentru un fisier din erp-web' {
        Names @('src/Web/erp-web/src/App.tsx') | Should -Be @('ui-lint', 'ui-format-check', 'ui-typecheck', 'ui-check-decimal', 'ui-check-disable', 'ui-test')
    }

    It 'cere Pester pentru scripturile de build si check-docs pentru documente si configurarile agentilor' {
        Names @('build/eod.ps1') | Should -Be @('pester')
        Names @('Docs/arhitectura/README.md') | Should -Be @('documente')
        Names @('.claude/settings.json') | Should -Be @('documente')
    }

    It 'pastreaza ordinea: compilare, teste, SQL, interfata, Pester, documente' {
        Names @('Docs/x.md', 'build/x.psm1', 'src/Web/erp-web/src/a.ts', 'src/A/x.sql', 'src/A/B.cs') |
            Should -Be @('compilare', 'teste-unitare', 'scripturi-sql', 'ui-lint', 'ui-format-check', 'ui-typecheck', 'ui-check-decimal', 'ui-check-disable', 'ui-test', 'pester', 'documente')
    }

    It 'nu cere nimic pentru o lista goala' {
        Names @() | Should -BeNullOrEmpty
    }
}
