#Requires -Version 7.4
# Alegerea proiectelor de integrare SQL atinse de o livrare (build/SqlTestSelection.psm1, folosita de build/eod.ps1).

BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '..' 'SqlTestSelection.psm1') -Force
    $script:Root = (Resolve-Path (Join-Path $PSScriptRoot '..' '..')).Path
    function Select-For([string[]] $Files) { Select-ErpSqlTestProjects -Root $script:Root -Files $Files }
}

Describe 'Select-ErpSqlTestProjects' {
    It 'nu alege nimic pentru documentatie, interfata, configurari si scripturile de livrare' {
        $result = Select-For @('Docs/arhitectura/README.md', 'CLAUDE.md', 'src/Web/erp-web/src/App.tsx', '.github/workflows/ci.yml', 'build/eod.ps1')
        $result.All | Should -BeFalse
        $result.Projects | Should -BeNullOrEmpty
    }

    It 'alege Sales si Mijloacele fixe (care folosesc factura FV-MF) pentru cod C# din Vanzari' {
        (Select-For @('src/Modules/Sales/Erp.Sales.Application/X.cs')).Projects | Should -Be @('Sales', 'FixedAssets')
    }

    It 'adauga Setup la un script SQL, pe langa proiectele care depind de modul' {
        (Select-For @('src/Modules/Sales/Erp.Sales.Infrastructure/Database/Programmability/Procedures/sal.usp_X.sql')).Projects | Should -Be @('Setup', 'Sales', 'FixedAssets')
    }

    It 'alege si modulele care depind de modulul schimbat' {
        (Select-For @('src/Modules/Finance/Erp.Finance.Domain/X.cs')).Projects | Should -Be @('Finance', 'Inventory', 'Purchasing', 'Sales', 'FixedAssets')
        (Select-For @('src/Modules/Inventory/Erp.Inventory.Infrastructure/X.cs')).Projects | Should -Be @('Inventory', 'Purchasing', 'Sales', 'FixedAssets')
    }

    It 'alege toate modulele pentru Nucleu' {
        (Select-For @('src/Modules/Core/Erp.Core.Application/X.cs')).Projects |
            Should -Be @('Core', 'Auth', 'Finance', 'Inventory', 'Purchasing', 'Sales', 'Integrations', 'FixedAssets')
    }

    It 'alege numai proiectul de teste schimbat' {
        (Select-For @('src/Modules/Purchasing/Erp.Purchasing.Tests/Sql/X.cs')).Projects | Should -Be @('Purchasing')
    }

    It 'cere toate proiectele pentru fisierele comune de build, uneltele rularii de teste si fisierele nerecunoscute' {
        foreach ($file in 'Directory.Packages.props', 'global.json', 'build/test-sql.ps1', 'un-fisier-nou.txt') {
            $result = Select-For @($file)
            $result.All | Should -BeTrue -Because $file
            $result.Projects.Count | Should -Be (Get-ErpSqlTestProjects).Count -Because $file
        }
    }

    It 'nu alege nimic pentru un proiect de care nu depinde niciun test de integrare' {
        (Select-For @('src/Host/Erp.Host/Program.cs')).Projects | Should -BeNullOrEmpty
    }
}
