#Requires -Version 7.4
# Secretele puse in commit (build/SecretRules.psm1, folosit de build/check-secrets.ps1). Exemplele se compun din bucati, ca verificarea sa nu se opreasca la ele.

BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '..' 'SecretRules.psm1') -Force
    $script:Quote = [string][char]34

    function New-Repository([hashtable] $Files) {
        $folder = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Force $folder | Out-Null
        & git -C $folder init --quiet
        foreach ($name in $Files.Keys) {
            $path = Join-Path $folder $name
            New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
            Set-Content -Path $path -Value $Files[$name] -Encoding utf8
        }
        & git -C $folder -c core.autocrlf=false add --all --force
        $folder
    }
    function Find([hashtable] $Files) { @(Find-ErpSecrets -Root (New-Repository $Files) | ForEach-Object { "$($_.File):$($_.Line) $($_.Rule)" }) }
}

Describe 'Find-ErpSecrets' {
    It 'gaseste un secret dupa forma lui, oriunde, si in teste' -ForEach @(
        @{ Rule = 'cheie privată'; Text = '-----BEGIN RSA ' + 'PRIVATE KEY-----' }
        @{ Rule = 'jeton de serviciu'; Text = 'ghp_' + ('a1B2' * 10) }
        @{ Rule = 'jeton de serviciu'; Text = 'eyJhbGciOiJI' + 'UzI1NiJ9.eyJzdWIiOiIx' + 'MjM0NTY3ODkwIn0.abc_DEF-123' }
        @{ Rule = 'cheie de licență Syncfusion'; Text = 'Ngo9BigBO' + ('gjHTQxAR8' * 3) }
        @{ Rule = 'parolă în șirul de conectare'; Text = 'Server=db;Database=ERP;User Id=sa;Pass' + 'word=Abcd1234;TrustServerCertificate=True' }
        @{ Rule = 'parolă în șirul de conectare'; Text = 'Pwd' + '=Abcd1234;Data Source=db;Uid=sa' }
    ) {
        Find @{ 'src/A/a.cs' = "// primul rand`n$Text"; 'src/A.Tests/a.cs' = $Text } | Should -Be @("src/A.Tests/a.cs:1 $Rule", "src/A/a.cs:2 $Rule")
    }

    It 'gaseste o parola scrisa in cod sau in configurare, dar nu parolele inventate ale testelor' {
        $value = $Quote + 'Contabil#2026x' + $Quote
        $files = @{
            'src/A/a.cs' = "const string Password = $value;"; 'src/A/appsettings.json' = "{ ${Quote}ApiKey$Quote`: $value }"
            'src/A.Tests/a.cs' = "const string Password = $value;"; 'src/Web/erp-web/src/a.test.tsx' = "password: $value"
        }
        Find $files | Should -Be @('src/A/a.cs:1 parolă sau cheie scrisă în fișier', 'src/A/appsettings.json:1 parolă sau cheie scrisă în fișier')
    }

    It 'gaseste o parola fara ghilimele intr-un fisier YAML, nu si o variabila, un nume sau acelasi text din alt fisier' {
        $line = 'MSSQL_SA_PASS' + 'WORD: Abcd1234x'
        $item = '- SA_PASS' + 'WORD=Abcd1234x'
        $quoted = '- ' + $Quote + 'SA_PASS' + 'WORD=Abcd1234x' + $Quote
        $variable = '- ' + $Quote + 'SA_PASSWORD=${SQL_PASSWORD2}' + $Quote
        Find @{
            'docker-compose.yml' = "services:`n  db:`n    $line # numai aici`n    $item`n    $quoted # la fel"; '.github/workflows/ci.yaml' = "env:`n  $line"; 'src/A.Tests/a.yml' = $line; 'a.txt' = $line
            'curat.yml' = "PASSWORD: `${{ secrets.SQL_PASSWORD2 }}`nSECRET: `${SECRET_12345}`nTOKEN_PASSWORD: fara-cifre`nPASSWORD: &ancora12`npassword-policy: sha256-minim`n$variable"
        } | Should -Be @('.github/workflows/ci.yaml:2 parolă sau cheie scrisă în fișier', 'docker-compose.yml:3 parolă sau cheie scrisă în fișier',
            'docker-compose.yml:4 parolă sau cheie scrisă în fișier', 'docker-compose.yml:5 parolă sau cheie scrisă în fișier')
    }

    It 'nu se opreste la nume, adrese, variabile si parole citite din alta parte' {
        Find @{ 'src/A/a.cs' = @(
                'public const string WrongPassword = "IDS_PASSWORD_WRONG";', 'Redirect(change ? "/account/password" : "/account/2fa");',
                'Password = string.Empty;', 'builder.Password = password;', 'var s = $"Server={server};User Id={user};Password={password}";')
        } | Should -BeNullOrEmpty
    }

    It 'lasa linia marcata cu motiv, nu si pe cea marcata fara motiv' {
        $line = 'Password = ' + $Quote + 'Contabil#2026x' + $Quote + '; // secret-fals:'
        Find @{ 'src/a.cs' = "$line exemplu din documentatie`n$line" } | Should -Be @('src/a.cs:2 parolă sau cheie scrisă în fișier')
    }

    It 'refuza fisierele de secrete, dupa nume' {
        Find @{ 'certificat.pfx' = 'x'; '.env' = 'x'; 'src/keys.ts' = 'x'; 'a/initial-admin.txt' = 'x' } |
            Should -Be @('.env:0 fișier de secrete', 'a/initial-admin.txt:0 fișier de secrete', 'certificat.pfx:0 fișier de secrete')
    }

    It 'cauta in ce e pus in commit, nu in fisierele nepuse' {
        $folder = New-Repository @{ 'a.txt' = 'x' }
        Set-Content -Path (Join-Path $folder 'a.txt') -Value ('ghp_' + ('a1B2' * 10))
        Find-ErpSecrets -Root $folder | Should -BeNullOrEmpty
    }

    It 'opreste cand nu poate cauta' {
        { Find-ErpSecrets -Root $TestDrive } | Should -Throw
    }
}

Describe 'check-secrets.ps1' {
    It 'iese cu 1 si spune locul, fara secret; cu 0 cand nu e nimic' {
        $secret = 'ghp_' + ('a1B2' * 10)
        $script = Join-Path $PSScriptRoot '..' 'check-secrets.ps1'
        $output = & pwsh -NoProfile -File $script -Root (New-Repository @{ 'a.txt' = $secret }) 2>&1 | Out-String
        $LASTEXITCODE | Should -Be 1
        $output | Should -Match 'a\.txt:1'
        $output | Should -Not -Match $secret
        & pwsh -NoProfile -File $script -Root (New-Repository @{ 'a.txt' = 'x' }) | Out-Null
        $LASTEXITCODE | Should -Be 0
    }
}
