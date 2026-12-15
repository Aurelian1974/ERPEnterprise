<#
.SYNOPSIS
    Verifica concordanta Bunelor practici cu configurarea agentilor (planul revizuirii din 15.12.2026, pasul R7).
.DESCRIPTION
    Ruleaza in cateva secunde, din .githooks/pre-commit la orice .md din zonele verificate, sau manual: ./build/check-docs.ps1
    1. linkurile locale din Docs/arhitectura/bune-practici, .github, .claude, AGENTS.md si CLAUDE.md duc la fisiere existente;
    2. intervalele din tabelul de parti al indexului (BUNE_PRACTICI.md) corespund regulilor definite in fiecare parte: 01..NN, fara
       goluri si fara dubluri;
    3. orice identificator de regula citat in aceste fisiere e definit;
    4. limitele de cuvinte din .github/README.md (AGENTS.md + copilot-instructions.md, CLAUDE.md, instructiuni, agenti, skill-uri);
    5. puntile din .claude: globurile `paths` egale cu `applyTo`, numele skill-ului egal cu folderul, aceeasi descriere in ambele parti.
    Iese cu 1 si lista problemelor daca gaseste ceva.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$practices = Join-Path $root 'Docs/arhitectura/bune-practici'
$problems = [System.Collections.Generic.List[string]]::new()

function Get-Relative([string] $Path) { [System.IO.Path]::GetRelativePath($root, $Path).Replace('\', '/') }
function Get-WordCount([string] $Path) { @((Get-Content $Path -Raw) -split '\s+' | Where-Object { $_ }).Count }
function Get-FrontMatterValue([string] $Path, [string] $Key) {
    $match = [regex]::Match((Get-Content $Path -Raw), "(?m)^${Key}:\s*'?(.*?)'?\s*$")
    if ($match.Success) { $match.Groups[1].Value }
}

$files = @(
    Get-ChildItem $practices -Filter *.md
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

# 2. Intervalele din index fata de regulile definite in fiecare parte.
$defined = [System.Collections.Generic.HashSet[string]]::new()
$index = Get-Content (Join-Path $practices 'BUNE_PRACTICI.md') -Raw
$parts = [regex]::Matches($index, '(?m)^\| \[[^\]]+\]\(([A-Z_]+\.md)\) \| `([A-Z]+)-01`–`\2-(\d+)` \|')
if ($parts.Count -eq 0) { $problems.Add('Tabelul de parti din BUNE_PRACTICI.md nu a putut fi citit.') }
foreach ($part in $parts) {
    $name = $part.Groups[1].Value
    $prefix = $part.Groups[2].Value
    $last = [int] $part.Groups[3].Value
    $ids = @([regex]::Matches((Get-Content (Join-Path $practices $name) -Raw), "(?m)^\| ``($prefix-(\d+))`` \| [OR] \|") |
        ForEach-Object { $_.Groups[1].Value })
    foreach ($duplicate in $ids | Group-Object | Where-Object Count -gt 1) { $problems.Add("${name}: regula $($duplicate.Name) e definita de $($duplicate.Count) ori.") }
    foreach ($number in 1..$last) {
        $id = '{0}-{1:00}' -f $prefix, $number
        if ($ids -notcontains $id) { $problems.Add("${name}: lipseste $id, desi indexul spune $prefix-01–$prefix-$('{0:00}' -f $last).") }
    }
    foreach ($id in $ids) {
        [void] $defined.Add($id)
        if ([int] ($id -split '-')[1] -gt $last) { $problems.Add("${name}: $id e definita, dar indexul se opreste la $prefix-$('{0:00}' -f $last).") }
    }
}

# 3. Identificatorii citati sunt definiti.
$prefixes = @($parts | ForEach-Object { $_.Groups[2].Value }) -join '|'
if ($prefixes) {
    foreach ($file in $files) {
        $cited = [regex]::Matches((Get-Content $file.FullName -Raw), "(?<![A-Za-z0-9-])(($prefixes)-\d{2})(?!\d)") |
            ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
        foreach ($id in $cited) {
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

if ($problems.Count -gt 0) {
    Write-Host "check-docs: $($problems.Count) probleme" -ForegroundColor Red
    $problems | ForEach-Object { Write-Host "  - $_" }
    exit 1
}
Write-Host "check-docs: in regula ($($files.Count) fisiere, $($defined.Count) reguli)."
