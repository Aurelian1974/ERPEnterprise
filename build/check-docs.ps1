<#
.SYNOPSIS
    Verifica concordanta Bunelor practici cu configurarea agentilor (planul revizuirii din 15.12.2026, pasul R7).
.DESCRIPTION
    Ruleaza in cateva secunde, din .githooks/pre-commit la orice .md din zonele verificate, sau manual: ./build/check-docs.ps1
    1. linkurile locale din Docs/arhitectura/bune-practici, .github, .claude, AGENTS.md si CLAUDE.md duc la fisiere existente;
    2. intervalele din indexul BUNE_PRACTICI.md corespund regulilor definite (randuri de tabel in partile vechi, blocuri
       `## SQL-16a — ...` in fisierele pe subiecte, cu subfolderele): 01..NN, fara goluri si fara dubluri; fiecare bloc are Nivel,
       Motiv, Sursă (din SURSE.md sau DECIZIE-PROPRIE) si Verificare; fisierele pe subiecte au cel mult 150 de linii;
    3. orice identificator de regula citat in aceste fisiere e definit;
    4. limitele de cuvinte din .github/README.md (AGENTS.md + copilot-instructions.md, CLAUDE.md, instructiuni, agenti, skill-uri);
    5. puntile din .claude: globurile `paths` egale cu `applyTo`, numele skill-ului egal cu folderul, aceeasi descriere in ambele parti.
    6. rutarea: un singur import in CLAUDE.md, punti cu o singura trimitere, fiecare fisier de reguli in index, refuzul scrierii in folderele de reguli;
    Iese cu 1 si lista problemelor daca gaseste ceva.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$practices = Join-Path $root 'Docs/arhitectura/bune-practici'
$problems = [System.Collections.Generic.List[string]]::new()
Import-Module (Join-Path $PSScriptRoot 'DocsRules.psm1') -Force

function Get-Relative([string] $Path) { [System.IO.Path]::GetRelativePath($root, $Path).Replace('\', '/') }
function Get-WordCount([string] $Path) { @((Get-Content $Path -Raw) -split '\s+' | Where-Object { $_ }).Count }
function Get-FrontMatterValue([string] $Path, [string] $Key) {
    $match = [regex]::Match((Get-Content $Path -Raw), "(?m)^${Key}:\s*'?(.*?)'?\s*$")
    if ($match.Success) { $match.Groups[1].Value }
}

$files = @(
    Get-ChildItem $practices -Recurse -Filter *.md
    Get-ChildItem (Join-Path $root '.github') -Recurse -Filter *.md
    Get-ChildItem (Join-Path $root '.claude') -Recurse -Filter *.md | Where-Object { $_.FullName -notmatch '[\\/]\.claude[\\/]work[\\/]' }
    Get-Item (Join-Path $root 'AGENTS.md'), (Join-Path $root 'CLAUDE.md')
)

# 1. Linkuri locale.
foreach ($file in $files) {
    $text = Get-Content $file.FullName -Raw
    foreach ($match in [regex]::Matches($text, '\]\(([^)#\s]+)(#[^)]*)?\)')) {
        $link = $match.Groups[1].Value
        if ($link -match '^(https?|mailto):') { continue }
        $target = Join-Path $file.DirectoryName ([uri]::UnescapeDataString($link))
        if (-not (Test-Path $target)) { $problems.Add("Link rupt in $(Get-Relative $file.FullName): $link") }
    }
}

# 2. Regulile definite (randuri de tabel si blocuri pe subiecte, cu subfolderele) fata de intervalele din index; campurile blocurilor,
#    sursele din SURSE.md si limita de linii a fisierelor pe subiecte (build/DocsRules.psm1).
$rules = Test-ErpPracticeRules -Folder $practices
$problems.AddRange([string[]] $rules.Problems)
$defined = $rules.Defined

# 3. Identificatorii citati sunt definiti.
if ($rules.Prefixes.Count -gt 0) {
    foreach ($file in $files) {
        foreach ($id in Get-ErpCitedRules -Text ([string] (Get-Content $file.FullName -Raw)) -Prefixes $rules.Prefixes) {
            # Planurile si sablonul numesc si reguli care urmeaza sa fie impartite (SQL-16a): acolo se verifica numai regula de baza.
            if ($file.Name -match '^(PLAN-|_SABLON)') { $id = $id -replace '[a-z]$', '' }
            if (-not $defined.Contains($id)) { $problems.Add("$(Get-Relative $file.FullName) citeaza $id, care nu e definita.") }
        }
    }
}

# 4. Limitele de cuvinte din .github/README.md.
function Test-Limit([string] $Label, [int] $Count, [int] $Limit) {
    if ($Count -gt $Limit) { $problems.Add("${Label}: $Count cuvinte, limita e $Limit.") }
}
$github = Join-Path $root '.github'
Test-Limit 'AGENTS.md + copilot-instructions.md' ((Get-WordCount (Join-Path $root 'AGENTS.md')) + (Get-WordCount (Join-Path $github 'copilot-instructions.md'))) 650
Test-Limit 'CLAUDE.md' (Get-WordCount (Join-Path $root 'CLAUDE.md')) 650
foreach ($file in Get-ChildItem (Join-Path $github 'instructions') -Filter *.md) { Test-Limit (Get-Relative $file.FullName) (Get-WordCount $file.FullName) 400 }
foreach ($file in Get-ChildItem (Join-Path $github 'agents') -Filter *.md) { Test-Limit (Get-Relative $file.FullName) (Get-WordCount $file.FullName) 200 }
foreach ($file in Get-ChildItem (Join-Path $root '.claude/agents') -Filter *.md -ErrorAction SilentlyContinue) { Test-Limit (Get-Relative $file.FullName) (Get-WordCount $file.FullName) 300 }
foreach ($file in Get-ChildItem (Join-Path $github 'skills') -Recurse -Filter SKILL.md) { Test-Limit (Get-Relative $file.FullName) (Get-WordCount $file.FullName) 500 }

# 5. Puntile din .claude.
foreach ($instruction in Get-ChildItem (Join-Path $github 'instructions') -Filter *.instructions.md) {
    $domain = $instruction.Name -replace '\.instructions\.md$', ''
    $rule = Join-Path $root ".claude/rules/$domain.md"
    if (-not (Test-Path $rule)) { $problems.Add("Lipseste puntea .claude/rules/$domain.md pentru $($instruction.Name)."); continue }
    $applyTo = @((Get-FrontMatterValue $instruction.FullName 'applyTo') -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Sort-Object)
    $paths = @([regex]::Matches((Get-Content $rule -Raw), '(?m)^\s+-\s+"([^"]+)"') | ForEach-Object { $_.Groups[1].Value } | Sort-Object)
    if (($applyTo -join '|') -cne ($paths -join '|')) { $problems.Add(".claude/rules/$domain.md: `paths` difera de `applyTo` din $($instruction.Name).") }
}
foreach ($skill in Get-ChildItem (Join-Path $github 'skills') -Recurse -Filter SKILL.md) {
    $folder = $skill.Directory.Name
    if ((Get-FrontMatterValue $skill.FullName 'name') -cne $folder) { $problems.Add(".github/skills/$folder/SKILL.md: numele skill-ului difera de folder.") }
    $bridge = Join-Path $root ".claude/skills/$folder/SKILL.md"
    if (-not (Test-Path $bridge)) { $problems.Add("Lipseste puntea .claude/skills/$folder/SKILL.md."); continue }
    if ((Get-FrontMatterValue $bridge 'description') -cne (Get-FrontMatterValue $skill.FullName 'description')) {
        $problems.Add(".claude/skills/$folder/SKILL.md: descrierea difera de cea din .github/skills/$folder/SKILL.md.")
    }
}

# 6. Rutarea (pasul T8 din planul restructurarii): regulile globale se incarca o singura data, fiecare fisier de reguli e in index,
#    iar scrierea in folderele de reguli e refuzata din permisiuni (decizia DS10). Un refuz comentat de responsabilul proiectului
#    (suspendat pe durata unei revizuiri sau a unei sesiuni) e avertisment, nu problema; un refuz sters e problema.
$imports = @([regex]::Matches((Get-Content (Join-Path $root 'CLAUDE.md') -Raw), '(?m)^@(\S+)\s*$') | ForEach-Object { $_.Groups[1].Value })
if (($imports -join '|') -cne 'AGENTS.md') { $problems.Add("CLAUDE.md: singurul import trebuie sa fie @AGENTS.md (gasit: $($imports -join ', ')).") }
$loaded = @(Get-ChildItem (Join-Path $root '.claude/rules'), (Join-Path $github 'instructions') -Filter *.md) + @(Get-ChildItem (Join-Path $root '.claude/skills') -Recurse -Filter SKILL.md)
foreach ($file in $loaded) {
    $text = Get-Content $file.FullName -Raw
    if ($text -match '(?m)@\S*AGENTS\.md') { $problems.Add("$(Get-Relative $file.FullName): importa AGENTS.md, care se incarca deja prin CLAUDE.md.") }
    if ($file.FullName -like '*.claude*rules*' -and [regex]::Matches($text, '@\.\./\S+').Count -ne 1) { $problems.Add("$(Get-Relative $file.FullName): puntea are exact o trimitere.") }
}
$indexText = Get-Content (Join-Path $practices 'BUNE_PRACTICI.md') -Raw
$settingsText = Get-Content (Join-Path $root '.claude/settings.json') -Raw
$suspended = [System.Collections.Generic.List[string]]::new()
foreach ($folder in Get-ChildItem $practices -Directory | Where-Object { $_.Name -match '^\d{2}_' }) {
    switch (Get-ErpDenyState -SettingsText $settingsText -Folder $folder.Name) {
        'Lipsa' { $problems.Add(".claude/settings.json: lipseste refuzul scrierii in $($folder.Name) (DS10).") }
        'Suspendat' { $suspended.Add($folder.Name) }
    }
    foreach ($file in Get-ChildItem $folder.FullName -Filter *.md) {
        if (-not $indexText.Contains("($($folder.Name)/$($file.Name)")) { $problems.Add("BUNE_PRACTICI.md: $($folder.Name)/$($file.Name) nu e in index.") }
    }
}

if ($problems.Count -gt 0) {
    Write-Host "check-docs: $($problems.Count) probleme" -ForegroundColor Red
    $problems | ForEach-Object { Write-Host "  - $_" }
    exit 1
}
if ($suspended.Count -gt 0) { Write-Host "check-docs: AVERTISMENT - refuzul scrierii e suspendat (comentat) in .claude/settings.json pentru: $($suspended -join ', ') (DS10)." -ForegroundColor Yellow }
Write-Host "check-docs: in regula ($($files.Count) fisiere, $(@($defined | Where-Object { $_ -match '\d$' }).Count) reguli)."
