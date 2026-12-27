#Requires -Version 7.4
Set-StrictMode -Version Latest

# Functiile folosite de package-kit.ps1 (INSTALARE_ACTUALIZARE.md, 4 si 8.5), testate cu Pester in build/tests.

# Ordinea de dependenta a modulelor (8.5); aceeasi lista va fi in Erp.Setup.Sql/ModuleOrder.cs (T7).
$script:ModuleOrder = @('core', 'ids', 'hangfire', 'intg', 'fin', 'inv', 'sales', 'purch', 'fa', 'wms', 'tms', 'mfg', 'hr', 'pos', 'cons', 'crm', 'rpt')

# src/Modules/<Modul> -> folderul din kit (= schema).
$script:ModuleSchemas = [ordered]@{
    Core = 'core'; Finance = 'fin'; Sales = 'sales'; Purchasing = 'purch'; Inventory = 'inv'; Integrations = 'intg'; FixedAssets = 'fa'
    Wms = 'wms'; Tms = 'tms'; Manufacturing = 'mfg'; Hr = 'hr'; Pos = 'pos'; Construction = 'cons'; Crm = 'crm'; Reporting = 'rpt'
}

$script:MigrationNamePattern = '^\d{4}\.\d{2}\.\d{3}_[A-Za-z0-9_]+\.sql$'

function Get-KitModuleOrder { , $script:ModuleOrder }

function Get-KitDatabaseSources {
    <# Folderele Database/ din depozit, cu schema corespunzatoare; erori pentru module necunoscute. #>
    param([Parameter(Mandatory)][string]$RepoRoot)

    $sources = [System.Collections.Generic.List[object]]::new()
    $errors = [System.Collections.Generic.List[string]]::new()

    $modulesRoot = Join-Path $RepoRoot 'src/Modules'
    if (Test-Path $modulesRoot) {
        foreach ($module in Get-ChildItem $modulesRoot -Directory | Sort-Object Name) {
            $database = Join-Path $module.FullName "Erp.$($module.Name).Infrastructure/Database"
            if (-not $script:ModuleSchemas.Contains($module.Name)) {
                if (Test-Path $database) { $errors.Add("Modul necunoscut pentru kit: src/Modules/$($module.Name) (adăugați-l în maparea modul -> schemă).") }
                continue
            }
            if (Test-Path $database) { $sources.Add([pscustomobject]@{ Schema = $script:ModuleSchemas[$module.Name]; Path = $database }) }
        }
    }

    foreach ($special in @(@{ Schema = 'ids'; Path = 'src/Auth/Erp.Auth/Database' }, @{ Schema = 'hangfire'; Path = 'src/Worker/Erp.Worker/Database' })) {
        $database = Join-Path $RepoRoot $special.Path
        if (Test-Path $database) { $sources.Add([pscustomobject]@{ Schema = $special.Schema; Path = $database }) }
    }

    [pscustomobject]@{ Sources = $sources; Errors = $errors }
}

function Remove-SqlComments {
    param([string]$Sql)
    $withoutBlocks = [regex]::Replace($Sql, '/\*.*?\*/', ' ', 'Singleline')
    [regex]::Replace($withoutBlocks, '--[^\r\n]*', ' ')
}

function Get-ThrowMessageProblem {
    <#
    SP-04: mesajul dat lui THROW prin variabila. Sunt permise numai doua forme, iar orice altceva e refuzat, ca o scriere neprevazuta sa nu treaca:
      1. fiecare atribuire este = core.fn_ThrowMessage(...) (sau = NULL), fara alta scriere;
      2. SET @M = core.fn_ThrowMessage(@M); chiar inainte de fiecare THROW, neconditionat, cu textul nedublat pana acolo (OUTPUT, parametru, mesaj comun).
         Instructiunea dinaintea lui SET se incheie cu ; (dupa END nu se poate sti daca inchide un bloc sau un CASE dintr-o conditie).
    Variabila e nvarchar(2048). Sirurile si comentariile sunt mascate, deci pozitiile din text raman.
    #>
    param([Parameter(Mandatory)][string]$Sql)

    $code = [regex]::Replace($Sql, "(?s)'(?:[^']|'')*'|--[^\r\n]*|/\*.*?\*/", {
            param($m) if ($m.Value[0] -eq "'") { "'" + ('x' * ($m.Length - 2)) + "'" } else { ' ' * $m.Length } })
    $body = [regex]::Match($code, '(?i)\bAS\s+(?=(?:BEGIN|SET|DECLARE|IF|THROW|SELECT|EXEC(?:UTE)?)\b)')
    $bodyStart = if ($body.Success) { $body.Index } else { 0 }
    $call = 'core\.fn_ThrowMessage\s*'

    foreach ($name in [regex]::Matches($code, '(?i)\bTHROW\s+@?\w+\s*,\s*(@\w+)').ForEach({ $_.Groups[1].Value }) | Sort-Object -Unique) {
        $variable = [regex]::Escape($name) + '\b'
        $type = $null; $isParameter = $false; $plain = 0; $wrapped = 0; $raw = 0; $stray = 0

        foreach ($use in [regex]::Matches($code, "(?i)(?<!\w)$variable")) {
            $before = $code.Substring(0, $use.Index)
            $after = $code.Substring($use.Index + $use.Length)

            # Instructiunea dinaintea variabilei, fara parantezele inchise: ultimul cuvant-cheie spune daca e declaratie, argument de EXEC sau atribuire.
            $statement = $before.Substring($before.LastIndexOf(';') + 1)
            do { $length = $statement.Length; $statement = [regex]::Replace($statement, '\([^()]*\)', ' ') } while ($statement.Length -ne $length)
            $keyword = [regex]::Match($statement, '(?i)\b(DECLARE|SET|SELECT|EXEC(?:UTE)?|FETCH|IF|WHERE|THROW)\b', 'RightToLeft').Value

            $declaration = [regex]::Match($after, '(?i)^\s+(?:AS\s+)?(\[?\w+\]?(?:\s*\([^()]*\))?)')
            if ($use.Index -lt $bodyStart) {
                $isParameter = $true
                $type = $declaration.Groups[1].Value
                continue
            }
            $value = $after
            if ($keyword -eq 'DECLARE' -and $statement -match '(?i)(?:\bDECLARE|,)\s*$' -and $declaration.Success) {
                $type = $declaration.Groups[1].Value
                $value = $after.Substring($declaration.Length)
            }

            if ($statement -match '(?i)\bTHROW\s+@?\w+\s*,\s*$') {
                if ($before -notmatch "(?i)(?:;|\bBEGIN)\s*SET\s+$variable\s*=\s*$call\(\s*$variable\s*\)\s*;\s*THROW\s+@?\w+\s*,\s*$") { $plain++ }
                continue
            }
            if ($after -match '(?i)^\s+OUT(?:PUT)?\b' -or $statement -match '(?i)\bINTO\s+(?:@\w+\s*,\s*)*$') { $raw++; continue }

            $assignment = [regex]::Match($value, '^\s*((?:\|\||[-+*/%&|^])?=)\s*')
            if (-not $assignment.Success -or $keyword -in 'EXEC', 'EXECUTE' -or $statement -match '(?i)(?:\b(?:IF|AND|OR|WHERE|WHEN|ON|NOT|HAVING|WHILE)|\()\s*$') { continue }
            if ($assignment.Groups[1].Value -ne '=') { $raw++; continue }

            $end = '\s*(?:;|,|$|\b(?:FROM|WHERE|ORDER|END|ELSE|IF|THROW)\b)'
            $expression = $value.Substring($assignment.Length)
            if ($expression -match "(?i)^NULL$end") { continue }
            $function = [regex]::Match($expression, "(?i)^$call(?<arguments>\((?:[^()]|(?<open>\()|(?<-open>\)))*(?(open)(?!))\))$end")
            if (-not $function.Success) { $raw++ }
            elseif ($function.Groups['arguments'].Value -notmatch "(?i)$variable") { $wrapped++ }
            elseif ($expression -notmatch "(?i)^$call\(\s*$variable\s*\)\s*;\s*THROW\s+@?\w+\s*,\s*$variable") { $stray++ }
        }

        if ($type -notmatch '(?i)^\[?nvarchar\]?\s*\(\s*2048\s*\)$') {
            "variabila $name din THROW se declară nvarchar(2048), cât întoarce core.fn_ThrowMessage"
        }
        $escapedAtAssignment = $wrapped -gt 0 -and $raw -eq 0 -and $stray -eq 0 -and -not $isParameter -and
            $code -notmatch "(?i)$variable\s*=\s*$call\(\s*$variable\s*\)"
        $escapedAtThrow = $plain -eq 0 -and $wrapped -eq 0 -and $stray -eq 0
        if (-not $escapedAtAssignment -and -not $escapedAtThrow) {
            "mesajul $name din THROW trece o singură dată prin core.fn_ThrowMessage: ori la fiecare atribuire ($name = core.fn_ThrowMessage(...)), ori cu SET $name = core.fn_ThrowMessage($name); chiar înainte de fiecare THROW, necondiționat"
        }
    }
}

# SP-25: expresiile analizei pe text a firmei. Firma curenta, si cu valoarea implicita: @CompanyId, @ContextCompanyId, ISNULL(@CompanyId, 0).
$script:CurrentCompany = '(?:(?:ISNULL|NULLIF)\s*\(\s*@(?:Context)?CompanyId\s*,\s*\w+\s*\)|@(?:Context)?CompanyId\b)'
$script:CompareOperator = '\s*(?:=|<>|!=|IS\s+(?:NOT\s+)?DISTINCT\s+FROM)\s*'
$script:CompanyColumn = '(?<![@\w.\]])(?:(?<{0}>\w+)\.)?\[?CompanyId\b\]?'
$script:IdColumn = '(?<![@\w.\]])(?:(?<{0}>\w+)\.)?\[?Id\b\]?'
$script:TableSource = '(?i)\b(?:FROM|(?:(?<outer>LEFT)\s+(?:OUTER\s+)?)?JOIN|APPLY|USING|UPDATE|MERGE(?:\s+INTO)?)\s+\[?(\w+)\]?\.\[?(\w+)\]?(?:\s+WITH\s*\([^)]*\))?(?:\s+(?:AS\s+)?(?!(?:WHERE|ON|SET|WITH|JOIN|INNER|LEFT|RIGHT|FULL|CROSS|OUTER|USING|WHEN|ORDER|GROUP|HAVING|OPTION|OUTPUT|VALUES|SELECT|THROW|BEGIN|END|ELSE|AND|OR|FOR|IF)\b)(\w+))?'

function Get-SqlQueryPart {
    <#
    O instructiune impartita pe interogari: fiecare subinterogare „(SELECT ...” si fiecare ramura UNION/EXCEPT/INTERSECT e o parte, cu tabelele ei.
    In textul partii, o subinterogare e inlocuita cu ~numar~, iar lista SET a unui UPDATE e scoasa (atribuirile nu sunt verificari).
    #>
    param([Parameter(Mandatory)][string]$Statement)

    $texts = [Collections.Generic.List[Text.StringBuilder]]::new()
    $parents = [Collections.Generic.List[int]]::new()
    $texts.Add([Text.StringBuilder]::new()); $parents.Add(-1)
    $open = [Collections.Generic.Stack[int]]::new()
    $current = 0; $position = 0
    foreach ($token in [regex]::Matches($Statement, '(?i)\((?=\s*(?<query>(?:SELECT|WITH)\b)?)|\)')) {
        [void]$texts[$current].Append($Statement, $position, $token.Index - $position)
        $position = $token.Index + 1
        if ($token.Value -eq ')') {
            $previous = if ($open.Count -gt 0) { $open.Pop() } else { $current }
            if ($previous -eq $current) { [void]$texts[$current].Append(')') }
            $current = $previous
            continue
        }
        $open.Push($current)
        if ($token.Groups['query'].Success) {
            $texts.Add([Text.StringBuilder]::new()); $parents.Add($current)
            [void]$texts[$current].Append(" ~$($texts.Count - 1)~ ")
            $current = $texts.Count - 1
        }
        else { [void]$texts[$current].Append('(') }
    }
    [void]$texts[$current].Append($Statement, $position, $Statement.Length - $position)

    $owner = @{}
    for ($index = 0; $index -lt $texts.Count; $index++) {
        foreach ($branch in [regex]::Split($texts[$index].ToString(), '(?i)\b(?:UNION(?:\s+ALL)?|EXCEPT|INTERSECT)\b')) {
            $part = [pscustomobject]@{ Query = $index; Parent = $owner[$index]; Text = $branch; Conditions = ''; Tables = [Collections.Generic.List[object]]::new() }
            foreach ($child in [regex]::Matches($branch, '~(\d+)~')) { $owner[[int]$child.Groups[1].Value] = $part }
            foreach ($match in [regex]::Matches($branch, $script:TableSource)) {
                $alias = if ($match.Groups[3].Success) { $match.Groups[3].Value } else { $match.Groups[2].Value }
                $part.Tables.Add([pscustomobject]@{ Name = "$($match.Groups[1].Value).$($match.Groups[2].Value)"; Alias = $alias; Query = $index; Optional = $match.Groups['outer'].Success; Checked = $false })
            }
            $part.Conditions = [regex]::Replace($branch, '(?is)\bSET\b.*?(?=(?<!\bDISTINCT\s+)\bFROM\b|\b(?:WHERE|OUTPUT)\b|\bWHEN\s+(?:NOT\s+)?MATCHED\b|$)', ' ')
            $part
        }
    }
}

function Resolve-SqlTable {
    <# Tabela unei coloane: dupa alias, cautat si in interogarile din afara; fara alias, prima tabela a interogarii, la CompanyId prima pe firma. #>
    param($Part, [string]$Alias, [Collections.Generic.HashSet[string]]$CompanyTables)

    if (-not $Alias) {
        foreach ($table in $Part.Tables) { if ($null -eq $CompanyTables -or $CompanyTables.Contains($table.Name)) { return $table } }
        return
    }
    for ($scope = $Part; $null -ne $scope; $scope = $scope.Parent) {
        foreach ($table in $scope.Tables) { if ($table.Alias -ceq $Alias) { return $table } }
    }
}

function Get-CompanyUncheckedParameter {
    <#
    SP-25: parametrii dupa care o procedura citeste sau scrie o tabela pe firma (Id = @Param, Id IN (..., @Param)) fara ca vreo instructiune
    a ei sa ii verifice firma. Verificarea tine de tabela pe care sta Id = @Param, nu de instructiune: CompanyId al ei comparat cu @CompanyId
    (sau @ContextCompanyId), ori egal cu CompanyId al unei tabele verificate, ori citit intr-o variabila pe care procedura o compara cu
    @CompanyId. Analiza e pe text: nu vede identificatorii din JSON sau din tipuri tabel si nici coloanele cu alt nume decat Id.
    #>
    param([Parameter(Mandatory)][string]$Code, [Parameter(Mandatory)][AllowEmptyCollection()][Collections.Generic.HashSet[string]]$CompanyTables)

    $start = [regex]::Match($Code, '(?i)\bAS\s+BEGIN\b')
    if (-not $start.Success) { return }
    $body = [regex]::Replace($Code.Substring($start.Index + $start.Length), "'(?:[^']|'')*'", "''")

    $parameters = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($match in [regex]::Matches($Code.Substring(0, $start.Index), '@\w+')) {
        if ($match.Value -cnotmatch 'CompanyId$') { [void]$parameters.Add($match.Value) }
    }

    $current = $script:CurrentCompany
    $operator = $script:CompareOperator
    $column = $script:CompanyColumn -f 'a'
    $other = $script:CompanyColumn -f 'b'
    $id = $script:IdColumn -f 'a'
    $otherId = $script:IdColumn -f 'b'
    # Variabilele comparate cu firma curenta: IF @Owner <> @CompanyId, IF @CompanyId <> @Owner.
    $owners = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($match in [regex]::Matches($body, "(@\w+)$operator$current|$current$operator(@\w+)")) {
        [void]$owners.Add($match.Groups[1].Value + $match.Groups[2].Value)
    }
    [void]$owners.Remove('@CompanyId')

    $found = [ordered]@{}
    $checked = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($statement in $body.Split(';')) {
        if ($statement -cnotmatch '\bId\b\]?\s*(?:=|IN\b)|=\s*(?:\w+\.)?\[?Id\b') { continue }
        $parts = @(Get-SqlQueryPart -Statement $statement)

        $links = [Collections.Generic.List[object]]::new()
        foreach ($part in $parts) {
            foreach ($match in [regex]::Matches($part.Conditions, "$column$operator$current|$current$operator$column")) {
                $table = Resolve-SqlTable $part $match.Groups['a'].Value $CompanyTables
                if ($table -and $table.Query -eq $part.Query) { $table.Checked = $true }
            }
            # x.CompanyId = y.CompanyId: verificarea trece numai spre o tabela a interogarii care are conditia (o subinterogare nu filtreaza
            # tabela din afara) si nu porneste de la o tabela alaturata cu LEFT JOIN (care nu filtreaza celelalte tabele).
            foreach ($match in [regex]::Matches($part.Conditions, "$column\s*=\s*$other")) {
                $left = Resolve-SqlTable $part $match.Groups['a'].Value $CompanyTables
                $right = Resolve-SqlTable $part $match.Groups['b'].Value $CompanyTables
                if ($null -eq $left -or $null -eq $right) { continue }
                foreach ($link in @(@{ From = $left; To = $right }, @{ From = $right; To = $left })) {
                    if ($link.To.Query -eq $part.Query -and -not ($link.From.Optional -and $link.From.Query -eq $part.Query)) { $links.Add($link) }
                }
            }
            # SELECT @Owner = CompanyId FROM ...
            foreach ($match in [regex]::Matches($part.Text, "(?<owner>@\w+)\s*=\s*$column")) {
                $table = Resolve-SqlTable $part $match.Groups['a'].Value $CompanyTables
                if ($table -and $owners.Contains($match.Groups['owner'].Value)) { $table.Checked = $true }
            }
            # @Owner = (SELECT CompanyId FROM ...) si (SELECT CompanyId FROM ...) <> @CompanyId
            $selected = [regex]::Match($part.Text, "(?i)^\s*SELECT\s+(?:TOP\s*\(\s*1\s*\)\s*)?$column\s+FROM\b")
            if ($part.Parent -and $selected.Success) {
                $place = [regex]::Match($part.Parent.Text, "(?:(?<owner>@\w+)(?:\s+\w+)?\s*=\s*)?~$($part.Query)~(?<compared>$operator$current)?")
                if ($place.Groups['compared'].Success -or $owners.Contains($place.Groups['owner'].Value)) {
                    $table = Resolve-SqlTable $part $selected.Groups['a'].Value $CompanyTables
                    if ($table) { $table.Checked = $true }
                }
            }
        }
        do {
            $changed = $false
            foreach ($link in $links) {
                if ($link.From.Checked -and -not $link.To.Checked) { $link.To.Checked = $true; $changed = $true }
            }
        } while ($changed)

        # Mai multi parametri verificati impreuna: FROM (VALUES (@A), (@B)) AS v (Id) ... w.Id = v.Id AND w.CompanyId = @CompanyId.
        $lists = @{}
        foreach ($match in [regex]::Matches($statement, '(?i)\(\s*VALUES\s*((?:\(\s*@\w+\s*\)\s*,?\s*)+)\)\s*AS\s+(\w+)\s*\(\s*Id\s*\)')) {
            $lists[$match.Groups[2].Value] = @([regex]::Matches($match.Groups[1].Value, '@\w+').Value)
        }

        foreach ($part in $parts) {
            foreach ($match in [regex]::Matches($part.Conditions, "$id\s*(?:=\s*(?<p>@\w+)|IN\s*\(\s*(?<p>@\w+(?:\s*,\s*@\w+)*)\s*\)|=\s*$otherId)")) {
                $table = Resolve-SqlTable $part $match.Groups['a'].Value
                if ($null -eq $table -or -not $CompanyTables.Contains($table.Name)) { continue }
                $names = if ($match.Groups['p'].Success) { [regex]::Matches($match.Groups['p'].Value, '@\w+').Value }
                elseif ($lists.ContainsKey($match.Groups['b'].Value)) { $lists[$match.Groups['b'].Value] }
                foreach ($name in $names) {
                    if (-not $parameters.Contains($name)) { continue }
                    if ($table.Checked) { [void]$checked.Add($name) }
                    elseif (-not $found.Contains($name)) { $found[$name] = $table.Name }
                }
            }
        }
    }
    foreach ($name in $found.Keys) {
        if (-not $checked.Contains($name)) { [pscustomobject]@{ Parameter = $name; Table = $found[$name] } }
    }
}

function Read-StrictUtf8 {
    <# Intoarce textul sau $null daca fisierul are BOM ori nu e UTF-8 valid (8.5: UTF-8 fara BOM). #>
    param([Parameter(Mandatory)][string]$Path, [ref]$Problem)
    $bytes = [IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        $Problem.Value = 'are BOM (se cere UTF-8 fără BOM)'
        return $null
    }
    try {
        return [Text.UTF8Encoding]::new($false, $true).GetString($bytes)
    }
    catch [Text.DecoderFallbackException] {
        $Problem.Value = 'nu este UTF-8 valid'
        return $null
    }
}

function Test-KitScripts {
    <#
    Verificarile de build pentru scripturi (8.5): nume MIG-01, prefixe unice per modul, CREATE OR ALTER in Programmability,
    fara dbo. in afara msdb.dbo./master.dbo., UTF-8 fara BOM si, daca exista un tag anterior, MIG-02 (migratii nemodificate).
    Intoarce lista erorilor; goala = scripturi valide.
    #>
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [string]$PreviousTag
    )

    $found = Get-KitDatabaseSources -RepoRoot $RepoRoot
    $errors = [System.Collections.Generic.List[string]]::new()
    $found.Errors | ForEach-Object { $errors.Add($_) }

    $scripts = [System.Collections.Generic.List[object]]::new()
    $bootstrap = Join-Path $RepoRoot 'src/Setup/Erp.Setup.Sql/Database/Bootstrap'
    if (Test-Path $bootstrap) {
        Get-ChildItem $bootstrap -Filter *.sql -File | ForEach-Object { $scripts.Add([pscustomobject]@{ Kind = 'Bootstrap'; Schema = $null; File = $_ }) }
    }
    foreach ($source in $found.Sources) {
        foreach ($kind in 'Migrations', 'Programmability', 'Seed') {
            $folder = Join-Path $source.Path $kind
            if (-not (Test-Path $folder)) { continue }
            $recurse = $kind -eq 'Programmability'
            Get-ChildItem $folder -Filter *.sql -File -Recurse:$recurse | ForEach-Object {
                $scripts.Add([pscustomobject]@{ Kind = $kind; Schema = $source.Schema; File = $_ })
            }
        }
    }

    # Tabelele pe firma (SP-25): cele create sau completate cu CompanyId in migratii.
    $companyTables = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($item in $scripts) {
        if ($item.Kind -ne 'Migrations') { continue }
        $ignored = $null
        $migration = Read-StrictUtf8 -Path $item.File.FullName -Problem ([ref]$ignored)
        if ($null -eq $migration) { continue }
        $migration = Remove-SqlComments $migration
        foreach ($match in [regex]::Matches($migration, '(?is)CREATE\s+TABLE\s+\[?(\w+)\]?\.\[?(\w+)\]?\s*\((.*?)\n\)\s*;')) {
            if ($match.Groups[3].Value -match '(?m)^\s*\[?CompanyId\]?\s') { [void]$companyTables.Add("$($match.Groups[1].Value).$($match.Groups[2].Value)") }
        }
        foreach ($match in [regex]::Matches($migration, '(?i)ALTER\s+TABLE\s+\[?(\w+)\]?\.\[?(\w+)\]?\s+ADD\s+\[?CompanyId\]?\s')) {
            [void]$companyTables.Add("$($match.Groups[1].Value).$($match.Groups[2].Value)")
        }
    }

    $prefixes = @{}
    foreach ($item in $scripts) {
        $relative = [IO.Path]::GetRelativePath($RepoRoot, $item.File.FullName).Replace('\', '/')
        $problem = $null
        $text = Read-StrictUtf8 -Path $item.File.FullName -Problem ([ref]$problem)
        if ($null -eq $text) { $errors.Add("${relative}: $problem."); continue }
        $code = Remove-SqlComments $text

        if ($item.Kind -eq 'Migrations') {
            if ($item.File.Name -cnotmatch $script:MigrationNamePattern) {
                $errors.Add("${relative}: numele nu respectă MIG-01 (AAAA.LL.NNN_Descriere.sql).")
            }
            else {
                $key = "$($item.Schema)|$($item.File.Name.Substring(0, 11))"
                if ($prefixes.ContainsKey($key)) {
                    $errors.Add("${relative}: prefixul $($item.File.Name.Substring(0, 11)) este folosit și de $($prefixes[$key]) în modulul $($item.Schema).")
                }
                else { $prefixes[$key] = $item.File.Name }
            }
        }

        if ($item.Kind -eq 'Programmability' -and $code -notmatch '^\s*CREATE\s+OR\s+ALTER\s') {
            $errors.Add("${relative}: un obiect programabil începe cu CREATE OR ALTER (MIG-04).")
        }

        if ($item.Kind -eq 'Programmability' -and $item.File.Directory.Name -ceq 'Procedures' -and
            ($code -notmatch '(?i)\bSET\s+NOCOUNT\s+ON\b' -or $code -notmatch '(?i)\bSET\s+XACT_ABORT\s+ON\b')) {
            $errors.Add("${relative}: o procedură începe cu SET NOCOUNT ON; SET XACT_ABORT ON; (SP-02).")
        }

        # SP-26: THROW nu e cuvant rezervat; dupa o instructiune neincheiata, retrimiterea (THROW fara argumente) e citita ca parte a ei si se pierde.
        if ($item.Kind -eq 'Programmability') {
            foreach ($match in [regex]::Matches($code, '(?i)(\S+)\s+THROW(?=\s*(;|END\b|$))')) {
                $previous = $match.Groups[1].Value
                if (-not $previous.EndsWith(';') -and $previous -notmatch '(?i)^(BEGIN|CATCH|ELSE)$') {
                    $errors.Add("${relative}: THROW fără argumente vine după o instrucțiune neîncheiată cu ';' (SP-26).")
                    break
                }
            }
        }

        # SP-04: THROW citeste % din mesaj ca inceput de format; nedublat, semnul se pierde sau mesajul ajunge gol.
        if ($item.Kind -eq 'Programmability') {
            foreach ($match in [regex]::Matches($code, "(?i)\bTHROW\s+@?\w+\s*,\s*N?'((?:[^']|'')*)'")) {
                if ($match.Groups[1].Value.Replace('%%', '').Contains('%')) {
                    $errors.Add("${relative}: mesajul «$($match.Groups[1].Value)» din THROW are % nedublat; se scrie %% (SP-04).")
                }
            }

            foreach ($problem in Get-ThrowMessageProblem -Sql $text) { $errors.Add("${relative}: $problem (SP-04).") }
        }

        if ($item.Kind -eq 'Programmability' -and $item.File.Directory.Name -ceq 'Procedures' -and $companyTables.Count -gt 0 -and
            $code -notmatch '@CompanyId\b' -and $text -notmatch 'SP-25, exceptie') {
            foreach ($match in [regex]::Matches($code, '\b(\w+)\.\[?(\w+)\]?')) {
                $table = "$($match.Groups[1].Value).$($match.Groups[2].Value)"
                if ($companyTables.Contains($table)) {
                    $errors.Add("${relative}: folosește tabela pe firmă $table fără parametrul @CompanyId și fără comentariul '-- SP-25, exceptie: <motiv>' (SP-25).")
                    break
                }
            }
        }

        if ($item.Kind -eq 'Programmability' -and $item.File.Directory.Name -ceq 'Procedures' -and $companyTables.Count -gt 0 -and
            $code -match '@CompanyId\b' -and $text -notmatch 'SP-25, exceptie') {
            foreach ($unchecked in Get-CompanyUncheckedParameter -Code $code -CompanyTables $companyTables) {
                $errors.Add("${relative}: $($unchecked.Table) este căutată după $($unchecked.Parameter), dar nicio instrucțiune nu verifică firma acestui identificator (Id = $($unchecked.Parameter) AND CompanyId = @CompanyId, SP-25).")
            }
        }

        foreach ($match in [regex]::Matches($code, '(?i)(?:\[?(?<db>[A-Za-z0-9_]+)\]?\s*\.\s*)?\[?\bdbo\]?\s*\.')) {
            $db = $match.Groups['db'].Value
            if ($db -notin @('msdb', 'master')) {
                $errors.Add("${relative}: referință la dbo. (SQL-01; permis doar msdb.dbo. și master.dbo.).")
                break
            }
        }
    }

    if ($PreviousTag) {
        $changes = & git -C $RepoRoot diff --name-status $PreviousTag -- ':(glob)**/Migrations/*.sql' 2>&1
        if ($LASTEXITCODE -ne 0) { $errors.Add("git diff față de $PreviousTag a eșuat: $changes") }
        foreach ($line in $changes) {
            if ("$line" -match '^(M|D|R\d*)\s+(.+)$') {
                $errors.Add("$($Matches[2]): migrare deja livrată în $PreviousTag a fost modificată sau ștearsă (MIG-02).")
            }
        }
    }

    , $errors
}

function Get-KitMigrations {
    <# Migratiile in ordinea de executie (8.5): prefixul AAAA.LL.NNN, apoi ordinea modulelor. #>
    param([Parameter(Mandatory)][string]$RepoRoot)

    $found = Get-KitDatabaseSources -RepoRoot $RepoRoot
    $items = foreach ($source in $found.Sources) {
        $folder = Join-Path $source.Path 'Migrations'
        if (-not (Test-Path $folder)) { continue }
        Get-ChildItem $folder -Filter *.sql -File | ForEach-Object {
            [pscustomobject]@{
                Schema      = $source.Schema
                Prefix      = $_.Name.Substring(0, [Math]::Min(11, $_.Name.Length))
                ModuleIndex = $script:ModuleOrder.IndexOf($source.Schema)
                Name        = "$($source.Schema)/$($_.Name)"
                File        = $_
            }
        }
    }
    , @($items | Sort-Object -Property @{ Expression = 'Prefix'; Ascending = $true }, @{ Expression = 'ModuleIndex'; Ascending = $true } -CaseSensitive)
}

function Copy-KitDatabaseScripts {
    param([Parameter(Mandatory)][string]$RepoRoot, [Parameter(Mandatory)][string]$KitRoot)

    $bootstrap = Join-Path $RepoRoot 'src/Setup/Erp.Setup.Sql/Database/Bootstrap'
    if (Test-Path $bootstrap) {
        $target = New-Item -ItemType Directory -Force (Join-Path $KitRoot 'database/bootstrap')
        Get-ChildItem $bootstrap -Filter *.sql -File | Copy-Item -Destination $target
    }

    foreach ($source in (Get-KitDatabaseSources -RepoRoot $RepoRoot).Sources) {
        foreach ($kind in @(@{ From = 'Migrations'; To = 'migrations' }, @{ From = 'Programmability'; To = 'programmability' }, @{ From = 'Seed'; To = 'seed' })) {
            $folder = Join-Path $source.Path $kind.From
            if (-not (Test-Path $folder)) { continue }
            foreach ($file in Get-ChildItem $folder -Filter *.sql -File -Recurse) {
                $relative = [IO.Path]::GetRelativePath($folder, $file.FullName)
                $destination = Join-Path $KitRoot "database/$($kind.To)/$($source.Schema)/$relative"
                New-Item -ItemType Directory -Force (Split-Path $destination) | Out-Null
                Copy-Item $file.FullName $destination
            }
        }
    }
}

function Get-KitScriptVersions {
    <#
    Versiunea fiecarui script SQL din kit (INSTALARE_ACTUALIZARE.md 5.9): de cate ori s-a schimbat fisierul in istoricul Git,
    urmarind redenumirile, plus 1 daca are modificari necomise (un fisier nou necomis are versiunea 1). Cheia e numele din
    jurnal, ca in KitScripts: <schema>/<fisier> pentru migratii si date livrate, <schema>/<Folder>/<fisier> pentru obiectele
    programabile. Aceeasi regula o aplica baza de dezvoltare (src/Tools/Erp.DevDatabase.Sync/GitScriptVersions.cs).
    Cere istoricul complet (checkout cu fetch-depth: 0); intr-un depozit superficial versiunile ar fi prea mici.
    #>
    param([Parameter(Mandatory)][string]$RepoRoot)

    # Un depozit fara niciun commit nu are istoric: git log ar esua, deci toate fisierele au 0 commit-uri.
    & git -C $RepoRoot rev-parse --verify -q HEAD 2>$null | Out-Null
    $hasCommits = $LASTEXITCODE -eq 0
    $scripts = [System.Collections.Generic.List[object]]::new()
    foreach ($source in (Get-KitDatabaseSources -RepoRoot $RepoRoot).Sources) {
        foreach ($kind in 'Migrations', 'Programmability', 'Seed') {
            $folder = Join-Path $source.Path $kind
            if (-not (Test-Path $folder)) { continue }
            foreach ($file in Get-ChildItem $folder -Filter *.sql -File -Recurse | Sort-Object FullName) {
                $scripts.Add([pscustomobject]@{
                    Name = "$($source.Schema)/" + [IO.Path]::GetRelativePath($folder, $file.FullName).Replace('\', '/')
                    Path = [IO.Path]::GetRelativePath($RepoRoot, $file.FullName).Replace('\', '/')
                })
            }
        }
    }

    # Modificarile necomise dintr-o singura comanda (nu una pe fisier): caile din git status -z, si cea noua si cea veche la redenumiri.
    $pending = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $status = (& git -C $RepoRoot status --porcelain=v1 -z -uall 2>$null) -join ''
    if ($LASTEXITCODE -ne 0) { throw 'Starea depozitului Git nu poate fi citita.' }
    $entries = $status.Split([char]0)
    for ($k = 0; $k -lt $entries.Count; $k++) {
        $entry = $entries[$k]
        if ($entry.Length -lt 4) { continue }
        [void]$pending.Add($entry.Substring(3))
        if ($entry[0] -in 'R', 'C') { $k++; if ($k -lt $entries.Count) { [void]$pending.Add($entries[$k]) } }
    }

    # git log --follow ramane unul pe fisier (regula versiunii, aceeasi ca in GitScriptVersions.cs), dar in paralel:
    # cu ~1100 de scripturi, secvential dura cateva minute.
    $counts = @{}
    if ($hasCommits -and $scripts.Count -gt 0) {
        $results = $scripts | ForEach-Object -ThrottleLimit ([Math]::Max(4, [Environment]::ProcessorCount)) -Parallel {
            $commits = @(& git -C $using:RepoRoot log --follow --format=%H -- $_.Path 2>$null | Where-Object { $_ })
            [pscustomobject]@{ Path = $_.Path; Count = $commits.Count; Failed = $LASTEXITCODE -ne 0 }
        }
        foreach ($result in $results) {
            if ($result.Failed) { throw "Istoricul Git al fișierului $($result.Path) nu poate fi citit." }
            $counts[$result.Path] = $result.Count
        }
    }

    $versions = [ordered]@{}
    foreach ($script in $scripts) {
        $versions[$script.Name] = $(if ($counts.ContainsKey($script.Path)) { $counts[$script.Path] } else { 0 }) + $(if ($pending.Contains($script.Path)) { 1 } else { 0 })
    }
    $versions
}

function Compare-ProductVersion {
    <# Comparatie numerica AAAA.LL.Major.Release.ServicePack (GIT-05); formele mai scurte se completeaza cu zero. #>
    param([Parameter(Mandatory)][string]$Left, [Parameter(Mandatory)][string]$Right)
    $l = @(ConvertTo-VersionParts $Left); $r = @(ConvertTo-VersionParts $Right)
    for ($i = 0; $i -lt 5; $i++) {
        if ($l[$i] -ne $r[$i]) { return [Math]::Sign($l[$i] - $r[$i]) }
    }
    0
}

function ConvertTo-VersionParts {
    param([Parameter(Mandatory)][string]$Version)
    $p = @($Version.Split('.') | ForEach-Object { [int]$_ })
    if ($p.Count -gt 5) { throw "Versiunea '$Version' are mai mult de 5 componente." }
    while ($p.Count -lt 5) { $p += 0 }
    $p
}

function Get-VersionSortKey {
    param([Parameter(Mandatory)][string]$Version)
    (ConvertTo-VersionParts $Version | ForEach-Object { $_.ToString('D9') }) -join '.'
}

function Get-KitVersionTags {
    param([Parameter(Mandatory)][string]$RepoRoot)
    $lines = & git -C $RepoRoot for-each-ref refs/tags --format='%(refname:short)|%(creatordate:short)' 2>$null
    foreach ($line in $lines) {
        $name, $date = "$line".Split('|')
        if ($name -match '^v?(\d{4}\.\d+\.\d+(?:\.\d+){0,2})$') {
            [pscustomobject]@{ Tag = $name; Version = $Matches[1]; Date = [datetime]::ParseExact($date, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture) }
        }
    }
}

function Get-KitMinUpgradeFrom {
    <# Cea mai veche versiune livrata in ultimele 12 luni, mai mica decat versiunea curenta; altfel versiunea curenta. #>
    param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][datetime]$ReleaseDate, [object[]]$Tags = @())
    $candidates = @($Tags | Where-Object { $_.Date -ge $ReleaseDate.AddMonths(-12) -and (Compare-ProductVersion $_.Version $Version) -lt 0 } |
        Sort-Object { Get-VersionSortKey $_.Version })
    if ($candidates.Count -gt 0) { $candidates[0].Version } else { $Version }
}

function Get-KitPreviousTag {
    param([Parameter(Mandatory)][string]$Version, [object[]]$Tags = @())
    $previous = @($Tags | Where-Object { (Compare-ProductVersion $_.Version $Version) -lt 0 } | Sort-Object { Get-VersionSortKey $_.Version } -Descending)
    if ($previous.Count -gt 0) { $previous[0].Tag } else { $null }
}

function Import-KitSigningKey {
    <# Cheia privata ECDSA P-256 (PEM PKCS#8). Daca e criptata, parola se ia din ERP_KIT_SIGNING_KEY_PASSWORD. #>
    param([Parameter(Mandatory)][string]$Path)
    $pem = Get-Content -Raw -LiteralPath $Path
    $key = [Security.Cryptography.ECDsa]::Create()
    if ($pem -match 'ENCRYPTED PRIVATE KEY') {
        if (-not $env:ERP_KIT_SIGNING_KEY_PASSWORD) { throw 'Cheia de semnare este criptată; setați ERP_KIT_SIGNING_KEY_PASSWORD în sesiunea curentă.' }
        $key.ImportFromEncryptedPem($pem, $env:ERP_KIT_SIGNING_KEY_PASSWORD)
    }
    else {
        $key.ImportFromPem($pem)
    }
    Assert-P256 $key
    $key
}

function Assert-P256 {
    param([Parameter(Mandatory)][Security.Cryptography.ECDsa]$Key)
    if ($Key.KeySize -ne 256 -or $Key.ExportParameters($false).Curve.Oid.Value -ne '1.2.840.10045.3.1.7') {
        throw 'Cheia kitului trebuie să fie ECDSA P-256.'
    }
}

function New-KitManifest {
    <# Scrie manifest.json (4.2) cu toate fisierele kitului, apoi manifest.sig (Base64 al semnaturii IEEE P1363). #>
    param(
        [Parameter(Mandatory)][string]$KitRoot,
        [Parameter(Mandatory)][hashtable]$Metadata,
        [Parameter(Mandatory)][Security.Cryptography.ECDsa]$SigningKey
    )

    $root = (Resolve-Path $KitRoot).Path
    $files = Get-ChildItem $root -File -Recurse |
        ForEach-Object { [IO.Path]::GetRelativePath($root, $_.FullName).Replace('\', '/') } |
        Where-Object { $_ -cnotin @('manifest.json', 'manifest.sig') } |
        Sort-Object -CaseSensitive |
        ForEach-Object {
            $full = Join-Path $root $_
            [ordered]@{ path = $_; sha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $full).Hash.ToLowerInvariant(); size = (Get-Item -LiteralPath $full).Length }
        }

    $manifest = [ordered]@{
        product                  = 'ERP'
        version                  = $Metadata.Version
        releaseDate              = $Metadata.ReleaseDate
        minUpgradeFrom           = $Metadata.MinUpgradeFrom
        minSqlServerMajorVersion = 16
        sqlCompatibilityLevel    = 160
        databaseCollation        = 'Latin1_General_100_CS_AS_SC_UTF8'
        hostingBundleVersion     = $Metadata.HostingBundleVersion
        lastMigration            = $Metadata.LastMigration
        kitKeyId                 = if ($Metadata.ContainsKey('KitKeyId')) { [int]$Metadata.KitKeyId } else { 1 }
        scriptVersions           = if ($Metadata.ContainsKey('ScriptVersions')) { $Metadata.ScriptVersions } else { $null }
        files                    = @($files)
    }

    $bytes = [Text.UTF8Encoding]::new($false).GetBytes(($manifest | ConvertTo-Json -Depth 5))
    [IO.File]::WriteAllBytes((Join-Path $root 'manifest.json'), $bytes)
    $signature = $SigningKey.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256,
        [Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
    [IO.File]::WriteAllText((Join-Path $root 'manifest.sig'), [Convert]::ToBase64String($signature))
}

Export-ModuleMember -Function Get-KitModuleOrder, Get-KitDatabaseSources, Test-KitScripts, Get-KitMigrations, Copy-KitDatabaseScripts,
    Get-KitScriptVersions, Compare-ProductVersion, Get-VersionSortKey, Get-KitVersionTags, Get-KitMinUpgradeFrom, Get-KitPreviousTag, Import-KitSigningKey, Assert-P256, New-KitManifest
