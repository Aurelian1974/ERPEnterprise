#Requires -Version 7.4
# Regulile din Bunele practici: definitii, intervale, blocuri si surse (build/DocsRules.psm1, folosit de build/check-docs.ps1).

BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '..' 'DocsRules.psm1') -Force

    function New-Practices([hashtable] $Files) {
        $folder = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        foreach ($name in $Files.Keys) {
            $path = Join-Path $folder $name
            New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
            Set-Content -Path $path -Value $Files[$name] -Encoding utf8
        }
        $folder
    }

    $script:Index = @'
| Parte | Prefix | Conține |
| --- | --- | --- |
| [SQL](SQL.md) | `SQL-01`–`SQL-03` | Schema |
'@
    $script:Sources = @'
| ID | Titlu |
| --- | --- |
| `MS-INDEX` | Index design guide |
'@
    function New-Block([string] $Id, [string] $Source = 'DECIZIE-PROPRIE: asa lucram') {
        @"
## $Id — Enuntul regulii
- Nivel: O
- Motiv: Un motiv.
- Sursă: $Source
- Corect: ``x``
- Greșit: ``y``
- Verificare: manual la revizuire

"@
    }
    function Get-Problems([hashtable] $Files) { @((Test-ErpPracticeRules -Folder (New-Practices $Files)).Problems) }
}

Describe 'Test-ErpPracticeRules' {
    It 'accepta randurile de tabel ale partilor vechi' {
        $result = Test-ErpPracticeRules -Folder (New-Practices @{
                'BUNE_PRACTICI.md' = $Index
                'SQL.md'           = "| ID | Nivel | Regulă |`n| --- | --- | --- |`n| ``SQL-01`` | O | a |`n| ``SQL-02`` | R | b |`n| ``SQL-03`` | O | c |"
            })
        $result.Problems | Should -BeNullOrEmpty
        $result.Prefixes | Should -Be @('SQL')
        $result.Defined.Contains('SQL-02') | Should -BeTrue
    }

    It 'accepta blocurile din subfoldere, amestecate cu randuri de tabel, si regulile impartite cu litere' {
        $result = Test-ErpPracticeRules -Folder (New-Practices @{
                'BUNE_PRACTICI.md'                 = $Index
                'SURSE.md'                         = $Sources
                'SQL.md'                           = "| ``SQL-01`` | O | a |"
                '01_SQLServer/IndexingStandard.md' = (New-Block 'SQL-02a' 'MS-INDEX') + (New-Block 'SQL-02b') + (New-Block 'SQL-03')
            })
        $result.Problems | Should -BeNullOrEmpty
        $result.Defined.Contains('SQL-02') | Should -BeTrue
        $result.Defined.Contains('SQL-02b') | Should -BeTrue
    }

    It 'semnaleaza regula lipsa din interval' {
        Get-Problems @{ 'BUNE_PRACTICI.md' = $Index; 'SQL.md' = "| ``SQL-01`` | O | a |`n| ``SQL-03`` | O | c |" } |
            Should -Be @('Lipseste SQL-02, desi indexul spune SQL-01–SQL-03.')
    }

    It 'semnaleaza regula definita in doua fisiere' {
        $problems = @(Get-Problems @{
            'BUNE_PRACTICI.md'      = $Index
            'SQL.md'                = "| ``SQL-01`` | O | a |`n| ``SQL-02`` | O | b |`n| ``SQL-03`` | O | c |"
            '01_SQLServer/Naming.md' = (New-Block 'SQL-01')
        })
        $problems | Should -HaveCount 1
        $problems[0] | Should -BeLike 'Regula SQL-01 e definita de 2 ori: 01_SQLServer/Naming.md, SQL.md.'
    }

    It 'semnaleaza regula definita si intreaga, si impartita' {
        Get-Problems @{
            'BUNE_PRACTICI.md'      = $Index
            'SQL.md'                = "| ``SQL-01`` | O | a |`n| ``SQL-02`` | O | b |`n| ``SQL-03`` | O | c |"
            '01_SQLServer/Naming.md' = (New-Block 'SQL-02a')
        } | Should -Contain 'Regula SQL-02 e definita si intreaga, si impartita (SQL-02a).'
    }

    It 'semnaleaza regula peste capatul intervalului si prefixul fara interval' {
        $problems = @(Get-Problems @{
            'BUNE_PRACTICI.md' = $Index
            'SQL.md'           = "| ``SQL-01`` | O | a |`n| ``SQL-02`` | O | b |`n| ``SQL-03`` | O | c |`n| ``SQL-04`` | O | d |`n| ``SP-01`` | O | e |"
        })
        $problems | Should -Contain 'SQL.md: SQL-04 e definita, dar indexul se opreste la SQL-03.'
        $problems | Should -Contain 'SQL.md: SP-01 e definita, dar prefixul SP nu are interval in index.'
    }

    It 'cere campurile blocului si o sursa cunoscuta' {
        $block = "## SQL-03 — Enunt`n- Nivel: X`n- Motiv: m`n- Sursă: NECUNOSCUTA, MS-INDEX`n"
        $problems = @(Get-Problems @{
            'BUNE_PRACTICI.md'      = $Index
            'SURSE.md'              = $Sources
            'SQL.md'                = "| ``SQL-01`` | O | a |`n| ``SQL-02`` | O | b |"
            '01_SQLServer/Naming.md' = $block
        })
        $problems | Should -HaveCount 3
        $problems | Should -Contain "01_SQLServer/Naming.md: SQL-03 nu are '- Nivel: O' sau '- Nivel: R'."
        $problems | Should -Contain "01_SQLServer/Naming.md: SQL-03 nu are campul 'Verificare'."
        $problems | Should -Contain '01_SQLServer/Naming.md: SQL-03 citeaza sursa NECUNOSCUTA, care nu e in SURSE.md.'
    }

    It 'nu ia drept definitii exemplele dintre garduri de cod' {
        Get-Problems @{
            'BUNE_PRACTICI.md' = $Index
            'SQL.md'           = "| ``SQL-01`` | O | a |`n| ``SQL-02`` | O | b |`n| ``SQL-03`` | O | c |"
            '_SABLON.md'       = "``````text`n## SQL-01 — <enunt>`n- Nivel: O | R`n```````n"
        } | Should -BeNullOrEmpty
    }

    It 'limiteaza la 150 de linii numai fisierele pe subiecte' {
        $long = (New-Block 'SQL-03') + ("text`n" * 150)
        $rows = "| ``SQL-01`` | O | a |`n| ``SQL-02`` | O | b |`n" + ("text`n" * 200)
        $problems = @(Get-Problems @{ 'BUNE_PRACTICI.md' = $Index; 'SQL.md' = $rows; '01_SQLServer/Naming.md' = $long })
        $problems | Should -HaveCount 1
        $problems[0] | Should -BeLike '01_SQLServer/Naming.md: * linii, limita e 150.'
    }
}

Describe 'Get-ErpDenyState' {
    BeforeAll {
        $Settings = @'
{
  "permissions": {
    "deny": [
      "Edit(/Docs/arhitectura/bune-practici/00_Proces/**)",
      //"Edit(/Docs/arhitectura/bune-practici/01_SQLServer/**)"
     // "Edit(/Docs/arhitectura/bune-practici/02_CSharp/**)"
    ]
  }
}
'@
    }

    It 'deosebeste refuzul activ, cel suspendat si cel lipsa' {
        Get-ErpDenyState -SettingsText $Settings -Folder '00_Proces' | Should -Be 'Activ'
        Get-ErpDenyState -SettingsText $Settings -Folder '01_SQLServer' | Should -Be 'Suspendat'
        Get-ErpDenyState -SettingsText $Settings -Folder '02_CSharp' | Should -Be 'Suspendat'
        Get-ErpDenyState -SettingsText $Settings -Folder '03_React' | Should -Be 'Lipsa'
    }

    It 'nu ia randul comentat al altui folder drept suspendare' {
        Get-ErpDenyState -SettingsText $Settings -Folder '01_SQL' | Should -Be 'Lipsa'
    }

    It 'nu ia drept suspendare un rand comentat in afara listei deny' {
        $other = @'
{
  "permissions": {
    "allow": [
      // "Edit(/Docs/arhitectura/bune-practici/00_Proces/**)"
    ],
    "deny": [
      "Edit(/Docs/arhitectura/bune-practici/01_SQLServer/**)"
    ]
  }
}
'@
        Get-ErpDenyState -SettingsText $other -Folder '00_Proces' | Should -Be 'Lipsa'
        Get-ErpDenyState -SettingsText $other -Folder '01_SQLServer' | Should -Be 'Activ'
    }

    It 'intoarce Lipsa cand nu exista lista de refuzuri' {
        Get-ErpDenyState -SettingsText '{ "permissions": {} }' -Folder '00_Proces' | Should -Be 'Lipsa'
    }
}

Describe 'Get-ErpCitedRules' {
    It 'gaseste identificatorii cu si fara litera si ignora ce nu e regula' {
        $text = 'Vezi `SQL-16`, `SQL-16a` si SP-04; nu MSSQL-16, nu SQL-161, nu X-SQL-17. SQL-18si ramane SQL-18.'
        Get-ErpCitedRules -Text $text -Prefixes @('SQL', 'SP') | Should -Be @('SP-04', 'SQL-16', 'SQL-16a', 'SQL-18')
    }
}
