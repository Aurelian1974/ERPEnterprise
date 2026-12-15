#Requires -Version 7.4
# Regulile din Bunele practici: unde sunt definite si daca indexul, blocurile si sursele se potrivesc (folosit de build/check-docs.ps1).
# Citeste ambele forme: randul de tabel al partilor vechi (| `SQL-16` | O | ...) si blocul fisierelor pe subiecte
# (## SQL-16a — enunt, apoi lista - Nivel, - Motiv, - Sursă, - Verificare), din tot folderul, inclusiv subfolderele (PLAN-STANDARDE.md, pasul T1).

Set-StrictMode -Version Latest

$script:MaxLines = 150
$script:BlockFields = @('Motiv', 'Sursă', 'Verificare')

function Remove-CodeFence([string] $Text) {
    # Exemplele dintre ``` (sablonul de regula, sablonul de procedura) nu definesc reguli.
    [regex]::Replace($Text, '(?ms)^```.*?^```[^\r\n]*', '')
}

function Test-ErpPracticeRules {
    <#
    .SYNOPSIS
        Verifica regulile definite intr-un folder de Bune practici fata de intervalele din index.
    .OUTPUTS
        Problems (lista de texte), Defined (identificatorii definiti, cu si fara litera), Prefixes (prefixele din index).
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)] [string] $Folder)

    $problems = [System.Collections.Generic.List[string]]::new()
    $defined = [System.Collections.Generic.HashSet[string]]::new()
    $folderPath = (Resolve-Path $Folder).Path
    function Get-Name([string] $Path) { [System.IO.Path]::GetRelativePath($folderPath, $Path).Replace('\', '/') }

    # Intervalele: randurile de index a caror a doua coloana este `PFX-01`–`PFX-NN`.
    $ranges = [ordered]@{}
    $index = Get-Content (Join-Path $folderPath 'BUNE_PRACTICI.md') -Raw
    foreach ($match in [regex]::Matches($index, '(?m)^\| [^|]+ \| `([A-Z]+)-01`–`\1-(\d+)` \|')) {
        $prefix = $match.Groups[1].Value
        if ($ranges.Contains($prefix)) { $problems.Add("BUNE_PRACTICI.md: prefixul $prefix are doua intervale in index.") }
        $ranges[$prefix] = [int] $match.Groups[2].Value
    }
    if ($ranges.Count -eq 0) { $problems.Add('Tabelul de parti din BUNE_PRACTICI.md nu a putut fi citit.') }

    # Sursele: prima coloana a tabelului din SURSE.md.
    $sources = [System.Collections.Generic.HashSet[string]]::new()
    $sourcesFile = Join-Path $folderPath 'SURSE.md'
    if (Test-Path $sourcesFile) {
        foreach ($match in [regex]::Matches((Get-Content $sourcesFile -Raw), '(?m)^\| `([A-Z0-9-]+)` \|')) { [void] $sources.Add($match.Groups[1].Value) }
    }

    # Definitiile: identificatorul complet (cu litera) -> fisierele in care apare.
    $definitions = @{}
    function Add-Definition([string] $Id, [string] $File) {
        if (-not $definitions.ContainsKey($Id)) { $definitions[$Id] = [System.Collections.Generic.List[string]]::new() }
        $definitions[$Id].Add($File)
    }
    foreach ($file in Get-ChildItem $folderPath -Recurse -Filter *.md) {
        $name = Get-Name $file.FullName
        $raw = Get-Content $file.FullName -Raw
        if (-not $raw) { continue }
        $text = Remove-CodeFence $raw

        foreach ($match in [regex]::Matches($text, '(?m)^\| `([A-Z]+-\d{2}[a-z]?)` \| [OR] \|')) {
            Add-Definition $match.Groups[1].Value $name
        }

        $blocks = [regex]::Matches($text, '(?m)^## ([A-Z]+-\d{2}[a-z]?) — \S.*$')
        for ($i = 0; $i -lt $blocks.Count; $i++) {
            $id = $blocks[$i].Groups[1].Value
            Add-Definition $id $name
            $start = $blocks[$i].Index + $blocks[$i].Length
            $next = [regex]::Match($text.Substring($start), '(?m)^## ')
            $body = if ($next.Success) { $text.Substring($start, $next.Index) } else { $text.Substring($start) }
            if ($body -notmatch '(?m)^- Nivel: [OR]\s*$') { $problems.Add("${name}: $id nu are '- Nivel: O' sau '- Nivel: R'.") }
            foreach ($field in $script:BlockFields) {
                if ($body -notmatch "(?m)^- ${field}: +\S") { $problems.Add("${name}: $id nu are campul '${field}'.") }
            }
            $source = [regex]::Match($body, '(?m)^- Sursă: +(.+?)\s*$')
            if ($source.Success -and $source.Groups[1].Value -notmatch '^DECIZIE-PROPRIE') {
                foreach ($sourceId in $source.Groups[1].Value -split '\s*,\s*' | Where-Object { $_ }) {
                    if (-not $sources.Contains($sourceId)) { $problems.Add("${name}: $id citeaza sursa $sourceId, care nu e in SURSE.md.") }
                }
            }
        }

        # Fisierele pe subiecte (folderele NN_...) au cel mult 150 de linii.
        if ($name -match '^\d\d_[^/]+/') {
            $lines = @($raw -split '\r?\n').Count
            if ($raw -match '\r?\n$') { $lines-- }
            if ($lines -gt $script:MaxLines) { $problems.Add("${name}: $lines linii, limita e $($script:MaxLines).") }
        }
    }

    foreach ($id in $definitions.Keys | Sort-Object) {
        $where = @($definitions[$id])
        if ($where.Count -gt 1) { $problems.Add("Regula $id e definita de $($where.Count) ori: $(($where | Sort-Object -Unique) -join ', ').") }
        $base = $id -replace '[a-z]$', ''
        $prefix = ($base -split '-')[0]
        $number = [int] ($base -split '-')[1]
        if ($id -cne $base -and $definitions.ContainsKey($base)) { $problems.Add("Regula $base e definita si intreaga, si impartita ($id).") }
        if (-not $ranges.Contains($prefix)) { $problems.Add("$(@($where)[0]): $id e definita, dar prefixul $prefix nu are interval in index.") }
        elseif ($number -gt $ranges[$prefix]) { $problems.Add("$(@($where)[0]): $id e definita, dar indexul se opreste la $prefix-$('{0:00}' -f $ranges[$prefix]).") }
        [void] $defined.Add($id)
        [void] $defined.Add($base)
    }
    foreach ($prefix in $ranges.Keys) {
        foreach ($number in 1..$ranges[$prefix]) {
            $id = '{0}-{1:00}' -f $prefix, $number
            if (-not $defined.Contains($id)) { $problems.Add("Lipseste $id, desi indexul spune $prefix-01–$prefix-$('{0:00}' -f $ranges[$prefix]).") }
        }
    }

    [pscustomobject]@{ Problems = $problems; Defined = $defined; Prefixes = @($ranges.Keys) }
}

function Get-ErpCitedRules {
    <#
    .SYNOPSIS
        Identificatorii de reguli citati intr-un text: `SQL-16`, iar cu litera (`SQL-16a`) numai cand litera incheie cuvantul.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)] [AllowEmptyString()] [string] $Text, [Parameter(Mandatory)] [string[]] $Prefixes)

    $alternatives = $Prefixes -join '|'
    @([regex]::Matches($Text, "(?<![A-Za-z0-9-])((?:$alternatives)-\d{2}(?:[a-z](?![A-Za-z0-9]))?)(?!\d)") |
        ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
}

function Get-ErpDenyState {
    <#
    .SYNOPSIS
        Starea refuzului de scriere intr-un folder de reguli (decizia DS10), citita din textul .claude/settings.json:
        'Activ' (randul e in permissions.deny), 'Suspendat' (randul exista, comentat cu //) sau 'Lipsa'.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][AllowEmptyString()][string] $SettingsText, [Parameter(Mandatory)][string] $Folder)

    $entry = "Edit(/Docs/arhitectura/bune-practici/$Folder/**)"
    $settings = $SettingsText | ConvertFrom-Json -AsHashtable
    $deny = @()
    if ($settings -and $settings['permissions'] -and $settings['permissions']['deny']) { $deny = @($settings['permissions']['deny']) }
    if ($deny -ccontains $entry) { return 'Activ' }
    # Randul comentat conteaza numai in lista "deny": de la cheia ei pana la prima paranteza dreapta inchisa.
    $block = [regex]::Match($SettingsText, '"deny"\s*:\s*\[(?<body>[^\]]*)\]')
    $commented = '(?m)^\s*//\s*"' + [regex]::Escape($entry) + '"'
    if ($block.Success -and $block.Groups['body'].Value -cmatch $commented) { return 'Suspendat' }
    return 'Lipsa'
}

Export-ModuleMember -Function Test-ErpPracticeRules, Get-ErpCitedRules, Get-ErpDenyState
