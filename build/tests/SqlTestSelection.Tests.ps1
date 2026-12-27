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

Describe 'Test-ErpSqlInfrastructureFailure' {
    BeforeAll {
        $script:Connection = @'
failed Erp.Inventory.Tests.Sql.StockTests.Receipt (2s 014ms)
  Microsoft.Data.SqlClient.SqlException : A network-related or instance-specific error occurred while establishing a connection to SQL Server. The server was not found or was not accessible. (provider: TCP Provider, error: 0 - A duplicate name exists on the network.)
    at Microsoft.Data.SqlClient.SqlConnection.OpenAsync()
'@
        $script:Assertion = @'
failed Erp.Inventory.Tests.Sql.StockTests.Issue (310ms)
  Assert.Equal() Failure: Values differ
    Expected: 5
    Actual:   4
'@
        $script:Passed = "passed Erp.Inventory.Tests.Sql.StockTests.Transfer (120ms)`n"
        # Sfarsitul unui jurnal real: randul asamblarii si rezumatul rularii, neindentate.
        $script:Tail = @'
D:\x\Erp.Inventory.Tests.dll (net10.0|x64) failed with 1 error(s) (46s 248ms)

Test run summary: Failed!
  total: 3
  failed: 1
'@
    }

    It 'reia partea in care fiecare test picat are eroarea de deschidere a conexiunii' {
        Test-ErpSqlInfrastructureFailure ($script:Passed + $script:Connection + "`n" + $script:Passed + $script:Connection) | Should -BeTrue
    }

    It 'nu reia o asertiune picata' {
        Test-ErpSqlInfrastructureFailure ($script:Passed + $script:Assertion) | Should -BeFalse
    }

    It 'nu reia partea in care langa eroarea de conexiune a picat si o asertiune' {
        Test-ErpSqlInfrastructureFailure ($script:Connection + "`n" + $script:Assertion + "`n" + $script:Passed) | Should -BeFalse
        Test-ErpSqlInfrastructureFailure ($script:Assertion + "`n" + $script:Connection) | Should -BeFalse
    }

    It 'nu reia testul care are si asertiune picata, si eroarea de conexiune' {
        $both = $script:Assertion + "`n" + (($script:Connection -split '\r?\n' | Select-Object -Skip 1) -join "`n")
        Test-ErpSqlInfrastructureFailure $both | Should -BeFalse
    }

    It 'judeca numai randurile indentate ale testului picat, nu ce urmeaza dupa el in jurnal' {
        $after = "Erp.Inventory.Tests.dll: A network-related or instance-specific error occurred while establishing a connection to SQL Server`n" + $script:Tail
        Test-ErpSqlInfrastructureFailure ($script:Connection + "`n" + $script:Assertion + "`n" + $after) | Should -BeFalse
        Test-ErpSqlInfrastructureFailure ($script:Passed + $script:Connection + "`n" + $script:Tail) | Should -BeTrue
    }

    It 'nu reia partea picata fara teste picate (curatare, timeout, proces oprit)' {
        Test-ErpSqlInfrastructureFailure ($script:Passed + 'Execution Timeout Expired. A network-related or instance-specific error occurred while establishing a connection to SQL Server') | Should -BeFalse
        Test-ErpSqlInfrastructureFailure '' | Should -BeFalse
    }
}

Describe 'Invoke-ErpSqlInfrastructureRetry' {
    BeforeAll {
        $script:ConnectionLog = "failed Erp.X.Tests.A.B (1s 002ms)`n  SqlException : A network-related or instance-specific error occurred while establishing a connection to SQL Server. (provider: TCP Provider)`n`nTest run summary: Failed!`n  failed: 1`n"
        $script:AssertionLog = "failed Erp.X.Tests.A.C (10ms)`n  Assert.Equal() Failure`n`nTest run summary: Failed!`n  failed: 1`n"
        # LogText fara tip: [string] ar face din $null un jurnal gol, nu unul lipsa.
        function New-Part([string] $Name, [int] $Code, $LogText) {
            $log = Join-Path $TestDrive "$Name.log"
            if ($null -ne $LogText) { Set-Content -LiteralPath $log -Value $LogText -NoNewline }
            [pscustomobject]@{ Name = $Name; Code = $Code; Failed = ($Code -eq 0 ? 0 : 1); Minutes = 2.0; Log = $log }
        }
    }

    BeforeEach {
        Get-ChildItem $TestDrive -Filter *.log | Remove-Item
        $script:Calls = [System.Collections.Generic.List[string]]::new()
    }

    It 'reia o singura data partea picata din erori de conexiune, pastreaza jurnalul primei incercari si aduna duratele' {
        $parts = @((New-Part 'Trecuta' 0 'passed X (1ms)'), (New-Part 'Retea' 1 $script:ConnectionLog))
        $result = Invoke-ErpSqlInfrastructureRetry -Results $parts -LogFolder $TestDrive -WarningAction SilentlyContinue -Rerun {
            param($name)
            $script:Calls.Add($name)
            New-Part $name 0 'passed Erp.X.Tests.A.B (1ms)'
        }

        $script:Calls | Should -Be @('Retea')
        $result.Results.Name | Should -Be @('Trecuta', 'Retea')
        $result.Results[1].Code | Should -Be 0
        $result.Results[1].Minutes | Should -Be 4.0
        $first = Join-Path $TestDrive 'Retea.incercarea1.log'
        $result.Retried['Retea'] | Should -Be $first
        Get-Content $first -Raw | Should -Be $script:ConnectionLog
        Get-Content (Join-Path $TestDrive 'Retea.log') -Raw | Should -Be 'passed Erp.X.Tests.A.B (1ms)'
    }

    It 'lasa picata partea care pica si la reluare' {
        $result = Invoke-ErpSqlInfrastructureRetry -Results @(New-Part 'Retea' 1 $script:ConnectionLog) -LogFolder $TestDrive -WarningAction SilentlyContinue -Rerun {
            param($name)
            $script:Calls.Add($name)
            New-Part $name 1 $script:ConnectionLog
        }

        $script:Calls | Should -Be @('Retea')
        $result.Results[0].Code | Should -Be 1
        $result.Retried.Contains('Retea') | Should -BeTrue
    }

    It 'nu reia o asertiune picata, o parte picata fara jurnal sau una trecuta' {
        $parts = @((New-Part 'Asertiune' 1 $script:AssertionLog), (New-Part 'FaraJurnal' 1 $null), (New-Part 'Trecuta' 0 $script:ConnectionLog))
        Test-Path $parts[1].Log | Should -BeFalse
        $result = Invoke-ErpSqlInfrastructureRetry -Results $parts -LogFolder $TestDrive -Rerun { param($name) $script:Calls.Add($name) }

        $script:Calls | Should -BeNullOrEmpty
        $result.Results.Code | Should -Be @(1, 1, 0)
        $result.Retried.Count | Should -Be 0
        Test-Path (Join-Path $TestDrive 'Asertiune.incercarea1.log') | Should -BeFalse
    }

    It 'lasa partea picata, cu jurnalul primei incercari, cand reluarea nu intoarce niciun rezultat' {
        $result = Invoke-ErpSqlInfrastructureRetry -Results @(New-Part 'Retea' 1 $script:ConnectionLog) -LogFolder $TestDrive -WarningAction SilentlyContinue -Rerun { param($name) }

        $result.Results.Count | Should -Be 1
        $result.Results[0].Code | Should -Be 1
        $result.Results[0].Log | Should -Be (Join-Path $TestDrive 'Retea.incercarea1.log')
    }
}

Describe 'Save-ErpRevisionFile' {
    BeforeAll {
        $script:Repo = Join-Path $TestDrive 'revizie'
        New-Item $script:Repo -ItemType Directory | Out-Null
        git -C $script:Repo init -q
        git -C $script:Repo config user.name t
        git -C $script:Repo config user.email t@t
        git -C $script:Repo config core.autocrlf false
        $script:Source = Join-Path $script:Repo 'date.sql'
        [IO.File]::WriteAllText($script:Source, "N'Șurub și piuliță, țeavă în bară';`n", [Text.UTF8Encoding]::new($false))
        git -C $script:Repo add -A
        git -C $script:Repo commit -q -m v1
    }

    It 'scrie fisierul reviziei octet cu octet si pe o consola care nu e pe UTF-8' {
        $target = Join-Path $TestDrive 'copie.sql'
        $before = [Console]::OutputEncoding
        try {
            [Console]::OutputEncoding = [System.Text.Encoding]::Latin1
            $saved = Save-ErpRevisionFile -Root $script:Repo -Revision HEAD -Path 'date.sql' -Destination $target
        }
        finally { [Console]::OutputEncoding = $before }
        $saved | Should -BeTrue
        (Get-FileHash $target).Hash | Should -Be (Get-FileHash $script:Source).Hash
    }

    It 'intoarce $false si nu lasa un fisier gol cand revizia nu il are' {
        $target = Join-Path $TestDrive 'lipsa.sql'
        Save-ErpRevisionFile -Root $script:Repo -Revision HEAD -Path 'altul.sql' -Destination $target | Should -BeFalse
        Test-Path $target | Should -BeFalse
    }
}

Describe 'test-sql.ps1' {
    It 'iese explicit cu 0 cand toate partile au trecut' {
        (Get-Content (Join-Path $PSScriptRoot '..' 'test-sql.ps1') -Raw).TrimEnd() | Should -Match '(?m)^exit 0\z'
    }
}
