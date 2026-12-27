#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.5.0' }

BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '..' 'KitBuilder.psm1') -Force

    function New-FakeRepo {
        $root = Join-Path ([IO.Path]::GetTempPath()) ("erp-kit-repo-" + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Force $root | Out-Null
        $root
    }

    function Add-Sql {
        param([string]$Root, [string]$RelativePath, [string]$Content, [switch]$Bom)
        $path = Join-Path $Root $RelativePath
        New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
        [IO.File]::WriteAllText($path, $Content, [Text.UTF8Encoding]::new([bool]$Bom))
    }

    $script:core = 'src/Modules/Core/Erp.Core.Infrastructure/Database'
    $script:sales = 'src/Modules/Sales/Erp.Sales.Infrastructure/Database'
}

Describe 'Test-KitScripts' {
    BeforeEach { $repo = New-FakeRepo }
    AfterEach { Remove-Item $repo -Recurse -Force }

    It 'accepta scripturi corecte' {
        Add-Sql $repo "$core/Migrations/2026.11.001_Create_Company.sql" "CREATE TABLE core.Company (Id int NOT NULL);"
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_Company_Get.sql" "-- comentariu`n/* bloc */`nCREATE OR ALTER PROCEDURE core.usp_Company_Get AS BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; SELECT 1; END;"
        Add-Sql $repo "$core/Seed/01_Currencies.sql" "SELECT b.backup_finish_date FROM msdb.dbo.backupset AS b; EXEC master.dbo.xp_create_subdir N'B:\x';"
        Add-Sql $repo 'src/Setup/Erp.Setup.Sql/Database/Bootstrap/001_Schemas.sql' "CREATE SCHEMA core AUTHORIZATION dbo;"

        Test-KitScripts -RepoRoot $repo | Should -BeNullOrEmpty
    }

    It 'refuza numele de migrare care nu respecta MIG-01' {
        Add-Sql $repo "$core/Migrations/2026.11.1_Create_Company.sql" "SELECT 1;"
        Add-Sql $repo "$core/Migrations/2026.11.002_Create-Company.sql" "SELECT 1;"

        $errors = Test-KitScripts -RepoRoot $repo
        $errors.Count | Should -Be 2
        $errors | Should -Match 'MIG-01'
    }

    It 'refuza doua migrari cu acelasi prefix in acelasi modul, dar le accepta in module diferite' {
        Add-Sql $repo "$core/Migrations/2026.11.001_A.sql" "SELECT 1;"
        Add-Sql $repo "$core/Migrations/2026.11.001_B.sql" "SELECT 1;"
        Add-Sql $repo "$sales/Migrations/2026.11.001_C.sql" "SELECT 1;"

        $errors = Test-KitScripts -RepoRoot $repo
        $errors.Count | Should -Be 1
        $errors[0] | Should -Match 'prefixul 2026.11.001'
    }

    It 'cere CREATE OR ALTER la obiectele programabile' {
        Add-Sql $repo "$core/Programmability/Views/core.v_Company.sql" "CREATE VIEW core.v_Company AS SELECT 1 AS Id;"

        Test-KitScripts -RepoRoot $repo | Should -Match 'CREATE OR ALTER'
    }

    It 'cere SET NOCOUNT ON si SET XACT_ABORT ON in proceduri, nu si in functii sau view-uri (SP-02)' {
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_A.sql" "CREATE OR ALTER PROCEDURE core.usp_A AS BEGIN SET NOCOUNT ON; SELECT 1; END;"
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_B.sql" "CREATE OR ALTER PROCEDURE core.usp_B AS BEGIN SET NOCOUNT ON; -- SET XACT_ABORT ON;`nSELECT 1; END;"
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_C.sql" "CREATE OR ALTER PROCEDURE core.usp_C AS BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; SELECT 1; END;"
        Add-Sql $repo "$core/Programmability/Functions/core.ufn_D.sql" "CREATE OR ALTER FUNCTION core.ufn_D() RETURNS int AS BEGIN RETURN 1; END;"

        $errors = Test-KitScripts -RepoRoot $repo
        $errors.Count | Should -Be 2
        $errors | Should -Match 'SP-02'
        $errors -join ' ' | Should -Match 'usp_A'
        $errors -join ' ' | Should -Match 'usp_B'
    }

    It 'cere @CompanyId sau exceptia marcata in procedurile pe tabele pe firma (SP-25)' {
        Add-Sql $repo "$sales/Migrations/2026.11.001_Create_Order.sql" "CREATE TABLE sales.SalesOrder (`n    Id int NOT NULL,`n    CompanyId int NOT NULL`n);`nCREATE TABLE sales.Zone (`n    Id int NOT NULL`n);"
        Add-Sql $repo "$sales/Programmability/Procedures/sales.usp_A.sql" "CREATE OR ALTER PROCEDURE sales.usp_A @Id int AS BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; SELECT Id FROM sales.SalesOrder WHERE Id = @Id; END;"
        Add-Sql $repo "$sales/Programmability/Procedures/sales.usp_B.sql" "CREATE OR ALTER PROCEDURE sales.usp_B @Id int, @CompanyId int AS BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; SELECT Id FROM sales.SalesOrder WHERE Id = @Id AND CompanyId = @CompanyId; END;"
        Add-Sql $repo "$sales/Programmability/Procedures/sales.usp_C.sql" "CREATE OR ALTER PROCEDURE sales.usp_C AS BEGIN SET NOCOUNT ON; SET XACT_ABORT ON;`n-- SP-25, exceptie: job pe toate firmele`nSELECT Id FROM sales.SalesOrder; END;"
        Add-Sql $repo "$sales/Programmability/Procedures/sales.usp_D.sql" "CREATE OR ALTER PROCEDURE sales.usp_D AS BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; SELECT Id FROM sales.Zone; END;"

        $errors = Test-KitScripts -RepoRoot $repo
        $errors.Count | Should -Be 1
        $errors[0] | Should -Match 'usp_A.*sales\.SalesOrder.*SP-25'
    }

    It 'cere firma la fiecare identificator primit ca parametru (SP-25): <Name>' -ForEach @(
        @{ Name = 'identificatorul verificat la inceput se foloseste apoi singur'; Expected = $null
           Body = 'IF NOT EXISTS (SELECT 1 FROM sales.SalesOrder WHERE Id = @Id AND CompanyId = @CompanyId) THROW 50001, N''x;'', 1; UPDATE sales.SalesOrder SET Note = N'''' WHERE Id = @Id;' }
        @{ Name = 'filtrul de firma al altui identificator nu ajunge'; Expected = '@OtherId'
           Body = 'SELECT 1 FROM sales.SalesOrder WHERE Id = @Id AND CompanyId = @CompanyId; SELECT o.Note FROM sales.SalesOrder AS o WHERE o.Id = @OtherId;' }
        @{ Name = 'parametru niciodata verificat'; Expected = '@Id'
           Body = 'SELECT @CompanyId; DELETE FROM sales.SalesOrder WHERE Id = @Id;' }
        @{ Name = 'lista IN fara firma'; Expected = '@OtherId'
           Body = 'SELECT 1 FROM sales.SalesOrder WHERE Id = @Id AND CompanyId = @CompanyId; SELECT 1 FROM sales.SalesOrder WHERE Id IN (@Id, @OtherId);' }
        @{ Name = 'lista IN cu firma'; Expected = $null
           Body = 'SELECT 1 FROM sales.SalesOrder WHERE Id IN (@Id, @OtherId) AND CompanyId = @CompanyId; DELETE FROM sales.SalesOrder WHERE Id = @OtherId;' }
        @{ Name = 'lista de parametri verificata cu VALUES'; Expected = $null
           Body = 'IF EXISTS (SELECT 1 FROM (VALUES (@Id), (@OtherId)) AS v (Id) WHERE NOT EXISTS (SELECT 1 FROM sales.SalesOrder AS o WHERE o.Id = v.Id AND o.CompanyId = @CompanyId)) THROW 50001, N''x'', 1; DELETE FROM sales.SalesOrder WHERE Id IN (@Id, @OtherId);' }
        @{ Name = 'firma citita intr-o variabila si comparata'; Expected = $null
           Body = 'DECLARE @Owner int; SELECT @Owner = CompanyId FROM sales.SalesOrder WHERE Id = @Id; IF @Owner <> @CompanyId THROW 50001, N''x'', 1;' }
        @{ Name = 'firma comparata pentru alt identificator'; Expected = '@OtherId'
           Body = 'DECLARE @Owner int; SELECT @Owner = CompanyId FROM sales.SalesOrder WHERE Id = @Id; IF @Owner <> @CompanyId THROW 50001, N''x'', 1; SELECT 1 FROM sales.SalesOrder WHERE Id = @OtherId;' }
        @{ Name = 'firma citita, dar necomparata'; Expected = '@Id'
           Body = 'DECLARE @Owner int; SELECT @Owner = CompanyId FROM sales.SalesOrder WHERE Id = @Id; SELECT @Owner, @CompanyId;' }
        @{ Name = 'firma prezenta in instructiune, dar necomparata'; Expected = '@OtherId'
           Body = 'INSERT INTO sales.Zone (Id, Owner) SELECT @CompanyId, o.Id FROM sales.SalesOrder AS o WHERE o.Id = @OtherId;' }
        @{ Name = 'firma scrisa, nu verificata'; Expected = '@Id'
           Body = 'UPDATE sales.SalesOrder SET CompanyId = @CompanyId WHERE Id = @Id;' }
        @{ Name = 'firma din context'; Expected = $null
           Body = 'IF NOT EXISTS (SELECT 1 FROM sales.SalesOrder WHERE Id = @Id AND (CompanyId IS NULL OR CompanyId = @ContextCompanyId)) THROW 50001, N''x'', 1; SELECT @CompanyId;' }
        @{ Name = 'firma optionala'; Expected = $null
           Body = 'SELECT 1 FROM sales.SalesOrder AS o WHERE o.Id = @Id AND o.CompanyId IS NOT DISTINCT FROM NULLIF(@CompanyId, 0);' }
        @{ Name = 'JOIN cu firma verificata numai pe cealalta tabela'; Expected = '@OtherId'
           Body = 'SELECT 1 FROM sales.Agreement AS a LEFT JOIN sales.SalesOrder AS o ON o.Id = @OtherId WHERE a.Id = @Id AND a.CompanyId = @CompanyId;' }
        @{ Name = 'JOIN legat de firma tabelei verificate'; Expected = $null
           Body = 'SELECT 1 FROM sales.Agreement AS a LEFT JOIN sales.SalesOrder AS o ON o.Id = @OtherId AND o.CompanyId = a.CompanyId WHERE a.Id = @Id AND a.CompanyId = @CompanyId;' }
        @{ Name = 'doua subinterogari, una fara firma'; Expected = '@OtherId'
           Body = 'SELECT (SELECT a.Note FROM sales.Agreement AS a WHERE a.Id = @Id AND a.CompanyId = @CompanyId) AS A, (SELECT o.Note FROM sales.SalesOrder AS o WHERE o.Id = @OtherId) AS B;' }
        @{ Name = 'doua ramuri UNION, una fara firma'; Expected = '@OtherId'
           Body = 'SELECT Id FROM sales.Agreement WHERE Id = @Id AND CompanyId = @CompanyId UNION ALL SELECT Id FROM sales.SalesOrder WHERE Id = @OtherId;' }
        @{ Name = 'subinterogare legata de firma din afara'; Expected = $null
           Body = 'SELECT (SELECT COUNT(*) FROM sales.SalesOrder AS o WHERE o.Id = @OtherId AND o.CompanyId = a.CompanyId) AS N FROM sales.Agreement AS a WHERE a.CompanyId = @CompanyId;' }
        @{ Name = 'firma scrisa ca a doua atribuire din SET'; Expected = '@Id'
           Body = 'UPDATE sales.SalesOrder SET Note = N'''', CompanyId = @CompanyId WHERE Id = @Id;' }
        @{ Name = 'firma scrisa in SET dupa un CASE'; Expected = '@Id'
           Body = 'SELECT @CompanyId; UPDATE sales.SalesOrder SET Note = CASE WHEN @OtherId = 1 THEN N'''' ELSE Note END, CompanyId = @CompanyId WHERE Id = @Id;' }
        @{ Name = 'subinterogarea nu verifica tabela din afara'; Expected = '@OtherId'
           Body = 'SELECT o.Note, (SELECT a.Note FROM sales.Agreement AS a WHERE a.CompanyId = @CompanyId AND a.CompanyId = o.CompanyId) AS A FROM sales.SalesOrder AS o WHERE o.Id = @OtherId;' }
        @{ Name = 'LEFT JOIN cu firma nu verifica tabela principala'; Expected = '@OtherId'
           Body = 'SELECT o.Note FROM sales.SalesOrder AS o LEFT JOIN sales.Agreement AS a ON a.CompanyId = o.CompanyId AND a.CompanyId = @CompanyId WHERE o.Id = @OtherId;' }
        @{ Name = 'JOIN cu firma verifica tabela principala'; Expected = $null
           Body = 'SELECT o.Note FROM sales.SalesOrder AS o JOIN sales.Agreement AS a ON a.CompanyId = o.CompanyId AND a.CompanyId = @CompanyId WHERE o.Id = @OtherId;' }
        @{ Name = 'subinterogare comparata direct cu firma'; Expected = $null
           Body = 'IF (SELECT CompanyId FROM sales.SalesOrder WHERE Id = @Id) <> @CompanyId THROW 50001, N''x'', 1;' }
        @{ Name = 'tabela fara firma'; Expected = $null
           Body = 'SELECT @CompanyId; SELECT z.Id FROM sales.Zone AS z WHERE z.Id = @Id;' }
        @{ Name = 'exceptia scrisa'; Expected = $null
           Body = "-- SP-25, exceptie: job pe toate firmele`nSELECT @CompanyId; SELECT 1 FROM sales.SalesOrder WHERE Id = @Id;" }
    ) {
        Add-Sql $repo "$sales/Migrations/2026.11.001_Create_Order.sql" "CREATE TABLE sales.SalesOrder (`n    Id int NOT NULL,`n    CompanyId int NOT NULL`n);`nCREATE TABLE sales.Agreement (`n    Id int NOT NULL,`n    CompanyId int NOT NULL`n);`nCREATE TABLE sales.Zone (`n    Id int NOT NULL`n);"
        Add-Sql $repo "$sales/Programmability/Procedures/sales.usp_A.sql" "CREATE OR ALTER PROCEDURE sales.usp_A @Id int, @OtherId int, @CompanyId int, @ContextCompanyId int AS BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; $Body END;"

        $errors = @(Test-KitScripts -RepoRoot $repo)
        if ($null -eq $Expected) { $errors | Should -BeNullOrEmpty }
        else {
            $errors.Count | Should -Be 1
            $errors[0] | Should -Match "usp_A.*sales\.SalesOrder.*$Expected.*SP-25"
        }
    }

    It 'cere ; inaintea unui THROW fara argumente (SP-26)' {
        $head = 'AS BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; BEGIN TRY SELECT 1; END TRY BEGIN CATCH'
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_A.sql" "CREATE OR ALTER PROCEDURE core.usp_A $head IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION`n THROW; END CATCH; END;"
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_B.sql" "CREATE OR ALTER PROCEDURE core.usp_B $head IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;`n THROW; END CATCH; END;"
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_C.sql" "CREATE OR ALTER PROCEDURE core.usp_C $head THROW; END CATCH; IF 1 = 0 THROW 50001, N'x', 1; END;"

        $errors = Test-KitScripts -RepoRoot $repo
        $errors.Count | Should -Be 1
        $errors[0] | Should -Match 'usp_A.*SP-26'
    }

    It 'cere %% in mesajul fix al lui THROW (SP-04)' {
        $head = 'AS BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; IF 1 = 0'
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_A.sql" "CREATE OR ALTER PROCEDURE core.usp_A $head THROW 50001,`n N'Suma ''totală'' depășește 100%.', 1; END;"
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_B.sql" "CREATE OR ALTER PROCEDURE core.usp_B $head THROW 50001, N'Suma depășește 100%%.', 1; SELECT 1 WHERE N'a' LIKE N'%a'; END;"
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_C.sql" "CREATE OR ALTER PROCEDURE core.usp_C $head THROW 50001, N'Între 0%% și 100%%%.', 1; END;"

        $errors = Test-KitScripts -RepoRoot $repo
        $errors.Count | Should -Be 2
        $errors[0] | Should -Match 'usp_A.*SP-04'
        $errors[1] | Should -Match 'usp_C.*SP-04'
    }

    It 'accepta mesajul variabil trecut o data prin core.fn_ThrowMessage: <Name>' -ForEach @(
        @{ Name = 'la declarare'; Body = "DECLARE @M nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'A ', @Id)); THROW 50001, @M, 1;" }
        @{ Name = 'la fiecare atribuire'; Body = "DECLARE @A int, @M nvarchar(2048); SELECT TOP (1) @A = 1, @M = core.fn_ThrowMessage(CONCAT(N'(', @Id)) FROM core.A; IF @M IS NULL SET @M = core.fn_ThrowMessage (N'B'); IF @M = N'x' THROW 50001, @M, 1;" }
        @{ Name = 'declarata dupa o subinterogare'; Body = "DECLARE @A int = (SELECT 1), @M nvarchar(2048) = NULL; SET @M = core.fn_ThrowMessage(N'A'); THROW 50001, @M, 1;" }
        @{ Name = 'chiar inainte de THROW'; Body = "DECLARE @M nvarchar(2048); EXEC core.usp_B @Text = @M OUTPUT; SET @M = core.fn_ThrowMessage(@M); THROW @Code, @M, 1;" }
        @{ Name = 'dublat dupa un bloc incheiat cu ;'; Body = "DECLARE @M nvarchar(2048) = @Text; IF @Id = 1 BEGIN SELECT 1; END; SET @M = core.fn_ThrowMessage(@M); THROW 50001, @M, 1;" }
        @{ Name = 'parametru dublat inainte de THROW'; Body = "IF @Id = 1 BEGIN SET @Text = core.fn_ThrowMessage(@Text); THROW 50001, @Text, 1; END;" }
        @{ Name = 'argument de EXEC cu acelasi nume'; Body = "DECLARE @M nvarchar(2048) = core.fn_ThrowMessage(N'A'); EXEC core.usp_B @Id = 1, @M = @Text; THROW 50001, @M, 1;" }
        @{ Name = 'atribuire numai intr-un comentariu'; Body = "DECLARE @M nvarchar(2048) = core.fn_ThrowMessage(N'A'); -- SET @M = @Text`n THROW 50001, @M, 1;" }
    ) {
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_A.sql" "CREATE OR ALTER PROCEDURE core.usp_A @Id int, @Text nvarchar(2048), @Default nvarchar(2048) = NULL AS BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; $Body END;"

        Test-KitScripts -RepoRoot $repo | Should -BeNullOrEmpty
    }

    It 'refuza mesajul variabil din THROW: <Name> (SP-04)' -ForEach @(
        @{ Name = 'fara functie'; Body = "DECLARE @M nvarchar(2048) = CONCAT(N'A ', @Id); THROW 50001, @M, 1;" }
        @{ Name = 'o atribuire din doua fara functie'; Body = "DECLARE @M nvarchar(2048); SELECT @M = N'A'; IF @M IS NULL SELECT TOP (1) @M = core.fn_ThrowMessage(N'B'); THROW 50001, @M, 1;" }
        @{ Name = 'primit prin OUTPUT'; Body = "DECLARE @M nvarchar(2048) = core.fn_ThrowMessage(N'A'); EXEC core.usp_B @Text = @M OUTPUT; THROW 50001, @M, 1;" }
        @{ Name = 'primit prin FETCH'; Body = "DECLARE @A int, @M nvarchar(2048) = core.fn_ThrowMessage(N'A'); FETCH NEXT FROM c INTO @A, @M; THROW 50001, @M, 1;" }
        @{ Name = 'completat cu +='; Body = "DECLARE @M nvarchar(2048) = core.fn_ThrowMessage(N'A'); SET @M += @Text; THROW 50001, @M, 1;" }
        @{ Name = 'completat dupa functie'; Body = "DECLARE @M nvarchar(2048) = core.fn_ThrowMessage(N'A ') + @Text; THROW 50001, @M, 1;" }
        @{ Name = 'TOP cu variabila'; Body = "DECLARE @M nvarchar(2048) = core.fn_ThrowMessage(N'A'); SELECT TOP (@Id) @M = Name FROM core.A; THROW 50001, @M, 1;" }
        @{ Name = 'TOP fara paranteze'; Body = "DECLARE @M nvarchar(2048) = core.fn_ThrowMessage(N'A'); SELECT TOP 1 @M = Name FROM core.A; THROW 50001, @M, 1;" }
        @{ Name = 'parametru'; Body = "THROW 50001, @Text, 1;" }
        @{ Name = 'parametru cu valoare implicita'; Body = "THROW 50001, @Default, 1;" }
        @{ Name = 'parametru cu o atribuire corecta'; Body = "IF @Text IS NULL SET @Text = core.fn_ThrowMessage(N'A'); THROW 50001, @Text, 1;" }
        @{ Name = 'dublat conditionat'; Body = "DECLARE @M nvarchar(2048) = @Text; IF @Id = 1 SET @M = core.fn_ThrowMessage(@M); THROW 50001, @M, 1;" }
        @{ Name = 'dublat numai inaintea unuia din doi THROW'; Body = "DECLARE @M nvarchar(2048); SELECT @M = N'A'; IF @Id = 1 THROW 50001, @M, 1; SET @M = core.fn_ThrowMessage(@M); THROW 50002, @M, 1;" }
        @{ Name = 'dublat a doua oara cu SELECT'; Body = "DECLARE @M nvarchar(2048) = core.fn_ThrowMessage(N'A'); SELECT @M = core.fn_ThrowMessage(@M); THROW 50001, @M, 1;" }
        @{ Name = 'dublat cu SELECT in locul lui SET'; Body = "DECLARE @M nvarchar(2048) = @Text; SELECT @M = core.fn_ThrowMessage(@M); THROW 50001, @M, 1;" }
        @{ Name = 'dublat cu doua SET la rand'; Body = "DECLARE @M nvarchar(2048) = @Text; SET @M = core.fn_ThrowMessage(@M); SET @M = core.fn_ThrowMessage(@M); THROW 50001, @M, 1;" }
        @{ Name = 'dublat dupa o conditie cu CASE'; Body = "DECLARE @M nvarchar(2048) = @Text; IF @Id = CASE WHEN @Text IS NULL THEN 1 ELSE 2 END SET @M = core.fn_ThrowMessage(@M); THROW 50001, @M, 1;" }
        @{ Name = 'completat cu ||='; Body = "DECLARE @M nvarchar(2048) = core.fn_ThrowMessage(N'A'); SET @M ||= @Text; THROW 50001, @M, 1;" }
        @{ Name = 'dublat de doua ori'; Body = "DECLARE @M nvarchar(2048) = core.fn_ThrowMessage(N'A'); SET @M = core.fn_ThrowMessage(@M); THROW 50001, @M, 1;" }
    ) {
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_A.sql" "CREATE OR ALTER PROCEDURE core.usp_A @Id int, @Text nvarchar(2048), @Default nvarchar(2048) = NULL AS BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; $Body END;"

        $errors = @(Test-KitScripts -RepoRoot $repo)
        $errors.Count | Should -Be 1
        $errors[0] | Should -Match 'usp_A.*o singură dată prin.*SP-04'
    }

    It 'cere variabila nvarchar(2048) in THROW: <Name> (SP-04)' -ForEach @(
        @{ Name = 'prea scurta'; Body = "DECLARE @M nvarchar(400) = core.fn_ThrowMessage(N'A'); THROW 50001, @M, 1;" }
        @{ Name = 'varchar'; Body = "DECLARE @M varchar(2048); SET @M = core.fn_ThrowMessage(N'A'); THROW 50001, @M, 1;" }
        @{ Name = 'AS nvarchar(400)'; Body = "DECLARE @M AS nvarchar(400) = core.fn_ThrowMessage(N'A'); THROW 50001, @M, 1;" }
        @{ Name = 'sysname'; Body = "DECLARE @M sysname = core.fn_ThrowMessage(N'A'); THROW 50001, @M, 1;" }
        @{ Name = 'fara lungime'; Body = "DECLARE @M nvarchar = core.fn_ThrowMessage(N'A'); THROW 50001, @M, 1;" }
        @{ Name = 'nedeclarata'; Body = "SET @M = core.fn_ThrowMessage(N'A'); THROW 50001, @M, 1;" }
    ) {
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_A.sql" "CREATE OR ALTER PROCEDURE core.usp_A @Id int, @Text nvarchar(2048), @Default nvarchar(2048) = NULL AS BEGIN SET NOCOUNT ON; SET XACT_ABORT ON; $Body END;"

        $errors = @(Test-KitScripts -RepoRoot $repo)
        $errors.Count | Should -Be 1
        $errors[0] | Should -Match 'usp_A.*nvarchar\(2048\).*SP-04'
    }

    It 'refuza referintele la dbo. in afara msdb si master: <Sql>' -ForEach @(
        @{ Sql = 'SELECT * FROM dbo.Company;' }
        @{ Sql = 'SELECT * FROM [dbo].[Company];' }
        @{ Sql = 'EXEC ERP_PROD.dbo.usp_X;' }
    ) {
        Add-Sql $repo "$core/Migrations/2026.11.001_A.sql" $Sql

        Test-KitScripts -RepoRoot $repo | Should -Match 'dbo\.'
    }

    It 'ignora dbo. din comentarii' {
        Add-Sql $repo "$core/Migrations/2026.11.001_A.sql" "-- nu folosim dbo.Company`nSELECT 1;"

        Test-KitScripts -RepoRoot $repo | Should -BeNullOrEmpty
    }

    It 'refuza fisierele cu BOM sau care nu sunt UTF-8' {
        Add-Sql $repo "$core/Migrations/2026.11.001_A.sql" "SELECT N'ă';" -Bom
        $invalid = Join-Path $repo "$core/Migrations/2026.11.002_B.sql"
        [IO.File]::WriteAllBytes($invalid, [byte[]](0x53, 0xE3, 0x0A))

        $errors = (Test-KitScripts -RepoRoot $repo) -join "`n"
        $errors | Should -Match 'BOM'
        $errors | Should -Match 'UTF-8 valid'
    }

    It 'refuza un modul fara mapare spre schema' {
        Add-Sql $repo 'src/Modules/Unknown/Erp.Unknown.Infrastructure/Database/Migrations/2026.11.001_A.sql' 'SELECT 1;'

        Test-KitScripts -RepoRoot $repo | Should -Match 'Modul necunoscut'
    }

    It 'refuza o migrare livrata modificata sau stearsa (MIG-02)' {
        Add-Sql $repo "$core/Migrations/2026.11.001_A.sql" 'SELECT 1;'
        Add-Sql $repo "$core/Migrations/2026.11.002_B.sql" 'SELECT 2;'
        git -C $repo init -q
        git -C $repo add -A
        git -C $repo -c user.name=t -c user.email=t@t commit -q -m init
        git -C $repo tag v2026.11.0
        Add-Sql $repo "$core/Migrations/2026.11.001_A.sql" 'SELECT 10;'
        Remove-Item (Join-Path $repo "$core/Migrations/2026.11.002_B.sql")
        Add-Sql $repo "$core/Migrations/2026.11.003_C.sql" 'SELECT 3;'

        $errors = Test-KitScripts -RepoRoot $repo -PreviousTag v2026.11.0
        $errors.Count | Should -Be 2
        $errors | Should -Match 'MIG-02'
    }
}

Describe 'Get-KitScriptVersions' {
    BeforeEach {
        $repo = New-FakeRepo
        git -C $repo init -q
        function Save-Commit { param([string]$Message) git -C $repo add -A; git -C $repo -c user.name=t -c user.email=t@t commit -q -m $Message }
    }
    AfterEach { Remove-Item $repo -Recurse -Force }

    It 'numara schimbarile din Git: adaugare 1, modificare 2, cu numele din jurnal (5.9)' {
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_Add_Orice.sql" 'CREATE OR ALTER PROCEDURE core.usp_Add_Orice AS SELECT 1;'
        Add-Sql $repo "$core/Migrations/2026.11.001_A.sql" 'SELECT 1;'
        Add-Sql $repo "$core/Seed/01_Roles.sql" 'SELECT 1;'
        Save-Commit 'adaug'

        $versions = Get-KitScriptVersions -RepoRoot $repo
        $versions['core/Procedures/core.usp_Add_Orice.sql'] | Should -Be 1
        $versions['core/2026.11.001_A.sql'] | Should -Be 1
        $versions['core/01_Roles.sql'] | Should -Be 1

        Add-Sql $repo "$core/Programmability/Procedures/core.usp_Add_Orice.sql" 'CREATE OR ALTER PROCEDURE core.usp_Add_Orice AS SELECT 2;'
        Save-Commit 'modific'

        $versions = Get-KitScriptVersions -RepoRoot $repo
        $versions['core/Procedures/core.usp_Add_Orice.sql'] | Should -Be 2
        $versions['core/2026.11.001_A.sql'] | Should -Be 1
    }

    It 'o modificare necomisa numara ca versiunea urmatoare, iar un fisier nou necomis are versiunea 1' {
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_A.sql" 'CREATE OR ALTER PROCEDURE core.usp_A AS SELECT 1;'
        Save-Commit 'adaug'
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_A.sql" 'CREATE OR ALTER PROCEDURE core.usp_A AS SELECT 2;'
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_B.sql" 'CREATE OR ALTER PROCEDURE core.usp_B AS SELECT 1;'

        $versions = Get-KitScriptVersions -RepoRoot $repo
        $versions['core/Procedures/core.usp_A.sql'] | Should -Be 2
        $versions['core/Procedures/core.usp_B.sql'] | Should -Be 1
    }

    It 'intr-un depozit fara niciun commit, un fisier nou are versiunea 1 (git log nu are istoric)' {
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_A.sql" 'CREATE OR ALTER PROCEDURE core.usp_A AS SELECT 1;'

        (Get-KitScriptVersions -RepoRoot $repo)['core/Procedures/core.usp_A.sql'] | Should -Be 1
    }

    It 'o redenumire continua numaratoarea fisierului vechi' {
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_Old.sql" 'CREATE OR ALTER PROCEDURE core.usp_Old AS SELECT 1; -- un text destul de lung ca Git sa recunoasca redenumirea'
        Save-Commit 'adaug'
        Add-Sql $repo "$core/Programmability/Procedures/core.usp_Old.sql" 'CREATE OR ALTER PROCEDURE core.usp_Old AS SELECT 2; -- un text destul de lung ca Git sa recunoasca redenumirea'
        Save-Commit 'modific'
        git -C $repo mv "$core/Programmability/Procedures/core.usp_Old.sql" "$core/Programmability/Procedures/core.usp_New.sql"
        Save-Commit 'redenumesc'

        (Get-KitScriptVersions -RepoRoot $repo)['core/Procedures/core.usp_New.sql'] | Should -Be 3
    }
}

Describe 'New-KitManifest' {
    BeforeEach { $kit = New-FakeRepo }
    AfterEach { Remove-Item $kit -Recurse -Force }

    It 'scrie versiunile scripturilor in manifest, sub semnatura (5.9, 7)' {
        Add-Sql $kit 'database/programmability/core/Procedures/core.usp_A.sql' 'CREATE OR ALTER PROCEDURE core.usp_A AS SELECT 1;'
        $key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
        try {
            New-KitManifest -KitRoot $kit -SigningKey $key -Metadata @{
                Version = '2027.1.0'; ReleaseDate = '2027-01-15'; MinUpgradeFrom = '2027.1.0'; HostingBundleVersion = '10.0.0'
                LastMigration = $null; ScriptVersions = [ordered]@{ 'core/Procedures/core.usp_A.sql' = 7 }
            }
            $bytes = [IO.File]::ReadAllBytes((Join-Path $kit 'manifest.json'))
            $manifest = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json -AsHashtable
            $manifest.scriptVersions['core/Procedures/core.usp_A.sql'] | Should -Be 7
            $signature = [Convert]::FromBase64String((Get-Content -Raw (Join-Path $kit 'manifest.sig')))
            $key.VerifyData($bytes, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256,
                [Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation) | Should -BeTrue
        }
        finally { $key.Dispose() }
    }
}

Describe 'Get-KitMigrations' {
    BeforeEach { $repo = New-FakeRepo }
    AfterEach { Remove-Item $repo -Recurse -Force }

    It 'ordoneaza dupa prefix, apoi dupa ordinea modulelor' {
        Add-Sql $repo "$sales/Migrations/2026.11.001_Sales.sql" 'SELECT 1;'
        Add-Sql $repo "$core/Migrations/2026.12.001_Later.sql" 'SELECT 1;'
        Add-Sql $repo "$core/Migrations/2026.11.001_Core.sql" 'SELECT 1;'
        Add-Sql $repo 'src/Auth/Erp.Auth/Database/Migrations/2026.11.001_Ids.sql' 'SELECT 1;'
        Add-Sql $repo 'src/Worker/Erp.Worker/Database/Migrations/2026.11.001_Hangfire.sql' 'SELECT 1;'

        (Get-KitMigrations -RepoRoot $repo).Name | Should -Be @(
            'core/2026.11.001_Core.sql'
            'ids/2026.11.001_Ids.sql'
            'hangfire/2026.11.001_Hangfire.sql'
            'sales/2026.11.001_Sales.sql'
            'core/2026.12.001_Later.sql'
        )
    }
}

Describe 'Copy-KitDatabaseScripts' {
    It 'copiaza scripturile in structura kitului, pe scheme' {
        $repo = New-FakeRepo
        $kit = Join-Path $repo 'kit'
        Add-Sql $repo 'src/Setup/Erp.Setup.Sql/Database/Bootstrap/001_Schemas.sql' 'SELECT 1;'
        Add-Sql $repo "$sales/Migrations/2026.11.001_A.sql" 'SELECT 1;'
        Add-Sql $repo "$sales/Programmability/Procedures/sales.usp_X.sql" 'CREATE OR ALTER PROCEDURE sales.usp_X AS SELECT 1;'
        Add-Sql $repo "$sales/Seed/01_Data.sql" 'SELECT 1;'
        Add-Sql $repo 'src/Auth/Erp.Auth/Database/Migrations/2026.11.001_Ids.sql' 'SELECT 1;'

        Copy-KitDatabaseScripts -RepoRoot $repo -KitRoot $kit

        foreach ($expected in 'database/bootstrap/001_Schemas.sql', 'database/migrations/sales/2026.11.001_A.sql',
            'database/programmability/sales/Procedures/sales.usp_X.sql', 'database/seed/sales/01_Data.sql', 'database/migrations/ids/2026.11.001_Ids.sql') {
            Join-Path $kit $expected | Should -Exist
        }
        Remove-Item $repo -Recurse -Force
    }
}

Describe 'Versiuni' {
    BeforeAll {
        $tags = @(
            [pscustomobject]@{ Tag = 'v2025.3.0'; Version = '2025.3.0'; Date = [datetime]'2025-09-01' }
            [pscustomobject]@{ Tag = 'v2026.1.0'; Version = '2026.1.0'; Date = [datetime]'2026-02-01' }
            [pscustomobject]@{ Tag = 'v2026.2.0'; Version = '2026.2.0'; Date = [datetime]'2026-06-01' }
            [pscustomobject]@{ Tag = 'v2026.10.0'; Version = '2026.10.0'; Date = [datetime]'2026-12-01' }
        )
    }

    It 'minUpgradeFrom = cea mai veche versiune din ultimele 12 luni' {
        Get-KitMinUpgradeFrom -Version '2027.1.0' -ReleaseDate ([datetime]'2027-01-20') -Tags $tags | Should -Be '2026.1.0'
    }

    It 'minUpgradeFrom = versiunea curenta cand nu exista versiuni anterioare' {
        Get-KitMinUpgradeFrom -Version '2026.0.1' -ReleaseDate ([datetime]'2026-11-15') -Tags @() | Should -Be '2026.0.1'
    }

    It 'tagul anterior foloseste comparatia semantica, nu alfabetica' {
        Get-KitPreviousTag -Version '2027.1.0' -Tags $tags | Should -Be 'v2026.10.0'
    }

    It 'compara numeric versiunile cu 5 componente' {
        Compare-ProductVersion '2026.11.8.2.10' '2026.11.8.2.9' | Should -Be 1
        Compare-ProductVersion '2026.11.8.2' '2026.11.8.2.0' | Should -Be 0
        Compare-ProductVersion '2026.11.8.2.3' '2026.11.8.3.0' | Should -Be -1
    }

    It 'tagul anterior si minUpgradeFrom accepta versiuni cu 5 componente' {
        $t = @(
            [pscustomobject]@{ Tag = 'v2026.11.8.2.9'; Version = '2026.11.8.2.9'; Date = [datetime]'2026-11-01' }
            [pscustomobject]@{ Tag = 'v2026.11.8.2.10'; Version = '2026.11.8.2.10'; Date = [datetime]'2026-11-02' }
        )
        Get-KitPreviousTag -Version '2026.11.8.2.11' -Tags $t | Should -Be 'v2026.11.8.2.10'
        Get-KitMinUpgradeFrom -Version '2026.11.8.2.11' -ReleaseDate ([datetime]'2026-11-03') -Tags $t | Should -Be '2026.11.8.2.9'
    }
}

Describe 'New-KitManifest' {
    It 'listeaza toate fisierele cu SHA-256 si semneaza manifestul exact' {
        $kit = New-FakeRepo
        Add-Sql $kit 'app/host/Erp.Host.dll' 'host'
        Add-Sql $kit 'templates/answers.example.json' '{}'
        $key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)

        New-KitManifest -KitRoot $kit -SigningKey $key -Metadata @{ Version = '2026.0.1'; ReleaseDate = '2026-11-15'; MinUpgradeFrom = '2026.0.1'; HostingBundleVersion = '10.0.0'; LastMigration = $null }

        $bytes = [IO.File]::ReadAllBytes((Join-Path $kit 'manifest.json'))
        $signature = [Convert]::FromBase64String((Get-Content -Raw (Join-Path $kit 'manifest.sig')))
        $key.VerifyData($bytes, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation) | Should -BeTrue
        $manifest = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json
        $manifest.files.path | Should -Be @('app/host/Erp.Host.dll', 'templates/answers.example.json')
        $manifest.files[0].sha256 | Should -Be (Get-FileHash (Join-Path $kit 'app/host/Erp.Host.dll')).Hash.ToLowerInvariant()
        $manifest.databaseCollation | Should -BeExactly 'Latin1_General_100_CS_AS_SC_UTF8'
        $manifest.kitKeyId | Should -Be 1
        $key.Dispose()
        Remove-Item $kit -Recurse -Force
    }

    It 'scrie kitKeyId 2 pentru un kit semnat cu cheia de rezerva' {
        $kit = New-FakeRepo
        Add-Sql $kit 'app/host/Erp.Host.dll' 'host'
        $key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)

        New-KitManifest -KitRoot $kit -SigningKey $key -Metadata @{ Version = '2026.0.1'; ReleaseDate = '2026-11-15'; MinUpgradeFrom = '2026.0.1'; HostingBundleVersion = '10.0.0'; LastMigration = $null; KitKeyId = 2 }

        ((Get-Content -Raw (Join-Path $kit 'manifest.json')) | ConvertFrom-Json).kitKeyId | Should -Be 2
        $key.Dispose()
        Remove-Item $kit -Recurse -Force
    }

    It 'refuza o cheie care nu este P-256' {
        $key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP384)
        { Assert-P256 $key } | Should -Throw '*P-256*'
        $key.Dispose()
    }
}
