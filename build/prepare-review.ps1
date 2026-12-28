#Requires -Version 7.4
<#
.SYNOPSIS
    Pregateste revizuirea unui pas cu cod (Docs/arhitectura/bune-practici/00_Proces/CodeReview.md, sectiunea 3).
.DESCRIPTION
    Scrie in artifacts/review/<pas>/ (in afara Git, decizia DS11):
      - diff.patch      schimbarile pasului fata de -Base (implicit HEAD), cu fisierele noi neurmarite;
      - verificari.log  compilarea, testele si lint-ul cerute de fisierele atinse, fiecare cu codul de iesire,
                        plus runda si amprenta fisierelor revizuite.
    cerinta.md se scrie inaintea codului: -Init creeaza sablonul (00_Proces/StepDefinition.md) si iese.
    -Runda <n> (de la 2) pastreaza intai diff-ul, jurnalul si rapoartele rundei dinainte cu sufixul -runda<n-1>. O runda se incheie cu verdict sau,
    daca o constatare a specialistilor schimba deja pachetul, numai cu rapoartele lor (CodeReview.md, sectiunea 5).
    -TesteSql ruleaza si build/test-sql.ps1 pe proiectele date (cere Docker), daca restul verificarilor a trecut.
    -Verifica nu scrie nimic: confirma, inainte de commit, ca review.md e APROBAT si ca fisierele sunt cele revizuite.
    Scriptul nu repara nimic si nu face commit. Un Host pornit blocheaza compilarea: ./build/dev-stop-backend.ps1.
    Iese cu 0 daca toate verificarile au trecut, cu 1 daca una a picat, cu 2 la folosire gresita.
.EXAMPLE
    ./build/prepare-review.ps1 -Pas N5.4 -Init
    ./build/prepare-review.ps1 -Pas N5.4
    ./build/prepare-review.ps1 -Pas N5.4 -Runda 2
    ./build/prepare-review.ps1 -Pas G93 -TesteSql Sales,Purchasing
    ./build/prepare-review.ps1 -Pas N5.4 -Verifica
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')][string] $Pas,
    [switch] $Init,
    [string] $Base = 'HEAD',
    [ValidateRange(1, 10)][int] $Runda = 1,
    [string[]] $TesteSql = @(),
    [switch] $Verifica
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false   # codurile de iesire se verifica explicit
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Import-Module (Join-Path $PSScriptRoot 'ReviewChecks.psm1') -Force

# Fisierele schimbate fata de $Base. core.quotepath=false: altfel git pune intre ghilimele numele cu diacritice.
function Get-StepFiles {
    $tracked = @(& git -c core.quotepath=false diff --no-ext-diff --name-only $Base 2>$null)
    if ($LASTEXITCODE -ne 0) { throw "git diff fata de '$Base' a esuat." }
    $new = @(& git -c core.quotepath=false ls-files --others --exclude-standard)
    if ($LASTEXITCODE -ne 0) { throw 'git ls-files a esuat.' }
    [pscustomobject]@{
        Untracked = $new
        All       = @($tracked + $new | Where-Object { $_ } | Sort-Object -Unique)
    }
}

# Amprenta continutului: baza, numele si SHA-256 al fiecarui fisier. Nu depinde de git add.
function Get-StepFingerprint([string[]] $Files) {
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add([string] (& git rev-parse $Base))
    foreach ($file in $Files) {
        $path = Join-Path $root $file
        $hash = if (Test-Path -LiteralPath $path -PathType Leaf) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash } else { 'sters' }
        $lines.Add("$hash $file")
    }
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($lines -join "`n")
    [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($bytes))
}

$folder = Join-Path $root "artifacts/review/$Pas"
$requirement = Join-Path $folder 'cerinta.md'
$logPath = Join-Path $folder 'verificari.log'
$reviewPath = Join-Path $folder 'review.md'
if ($Init -and $Verifica) { Write-Host 'prepare-review: -Init si -Verifica nu se folosesc impreuna.' -ForegroundColor Red; exit 2 }

if ($Verifica) {
    foreach ($path in $logPath, $reviewPath) {
        if (-not (Test-Path $path)) { Write-Host "prepare-review: lipseste $path." -ForegroundColor Red; exit 1 }
    }
    $oldEncoding = [Console]::OutputEncoding
    [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
    Push-Location $root
    try { $current = Get-StepFingerprint (Get-StepFiles).All }
    catch { Write-Host "prepare-review: $($_.Exception.Message)" -ForegroundColor Red; exit 2 }
    finally { Pop-Location; [Console]::OutputEncoding = $oldEncoding }

    $logLines = @(Get-Content $logPath -Encoding utf8)
    $reviewLines = @(Get-Content $reviewPath -Encoding utf8 | ForEach-Object { $_.TrimEnd() })
    $round = @($logLines | Where-Object { $_ -cmatch '^Runda: \d+$' } | Select-Object -First 1)
    $problems = [System.Collections.Generic.List[string]]::new()
    if ($logLines.Count -eq 0 -or $logLines[-1] -cne 'REZULTAT: TRECUT') { $problems.Add('verificari.log nu se termina cu REZULTAT: TRECUT') }
    if ($reviewLines -cnotcontains 'Verdict: APROBAT') { $problems.Add('review.md nu are Verdict: APROBAT') }
    if ($round.Count -eq 0 -or $reviewLines -cnotcontains $round[0]) { $problems.Add('review.md nu e pentru runda din verificari.log') }
    if ((Get-Item $reviewPath).LastWriteTimeUtc -lt (Get-Item $logPath).LastWriteTimeUtc) { $problems.Add('review.md e mai vechi decat verificari.log') }
    if ($logLines -cnotcontains "Amprenta: $current") { $problems.Add('fisierele nu mai sunt cele revizuite') }
    if ($problems.Count -gt 0) {
        $problems | ForEach-Object { Write-Host "prepare-review: $_." -ForegroundColor Red }
        exit 1
    }
    Write-Host "prepare-review: pasul $Pas e aprobat si neschimbat de la revizuire."
    exit 0
}

New-Item -ItemType Directory -Force $folder | Out-Null

if ($Init) {
    if (Test-Path $requirement) { Write-Host "prepare-review: $requirement exista deja; nu il rescriu."; exit 0 }
    @(
        "# Pas $Pas — <titlu>"
        'Ce se face: <2–5 propoziții>'
        'Criterii de acceptare:'
        '  - <verificabil: un test, o comandă, un comportament observabil>'
        'În afara scopului:'
        '  - <ce NU se atinge>'
        'Fișiere/zone vizate: <orientativ>'
    ) | Set-Content $requirement -Encoding utf8
    Write-Host "prepare-review: completeaza $requirement inaintea codului."
    exit 0
}

if (-not (Test-Path $requirement)) {
    Write-Host "prepare-review: lipseste $requirement. Cerinta se scrie inaintea codului: ruleaza cu -Init." -ForegroundColor Red
    exit 2
}
$template = '<titlu>', '<2–5 propoziții>', '<verificabil: un test', '<ce NU se atinge>'
$requirementText = Get-Content $requirement -Raw -Encoding utf8
if (@($template | Where-Object { "$requirementText".Contains($_) }).Count -gt 0) {
    Write-Host "prepare-review: $requirement are inca text din sablon. Completeaz-o intai." -ForegroundColor Red
    exit 2
}

if ($Runda -gt 1) {
    $previous = $Runda - 1
    # Jurnalul se copiaza ultimul: daca exista, arhiva e completa si o rulare repetata nu o atinge.
    if (-not (Test-Path (Join-Path $folder "verificari-runda$previous.log"))) {
        # Un raport ramas dintr-o runda mai veche (stratul lui n-a mai fost atins) nu tine de runda dinainte.
        $reports = @('review-sql.md', 'review-csharp.md', 'review-ui.md', 'review.md' | Where-Object {
                $path = Join-Path $folder $_
                (Test-Path $path) -and @(Get-Content $path -Encoding utf8 -TotalCount 10) -cmatch "\bRunda: $previous\s*$"
            })
        $isPrevious = (Test-Path $logPath) -and @(Get-Content $logPath -Encoding utf8) -ccontains "Runda: $previous"
        if ($reports.Count -eq 0 -or -not $isPrevious) {
            Write-Host "prepare-review: runda $Runda cere pachetul si rapoartele rundei $previous in $folder." -ForegroundColor Red
            exit 2
        }
        foreach ($name in @('diff.patch') + $reports + @('verificari.log')) {
            $target = [System.IO.Path]::GetFileNameWithoutExtension($name) + "-runda$previous" + [System.IO.Path]::GetExtension($name)
            Copy-Item (Join-Path $folder $name) (Join-Path $folder $target) -Force
        }
    }
}
elseif (Test-Path $reviewPath) {
    Write-Host "prepare-review: exista deja $reviewPath. Pentru runda urmatoare foloseste -Runda <n>." -ForegroundColor Yellow
}

# git, dotnet si npm scriu UTF-8: fara asta diacriticele din diff si din jurnal ies stricate.
$consoleEncoding = [Console]::OutputEncoding
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$patch = Join-Path $folder 'diff.patch'
Remove-Item $logPath, $patch -ErrorAction SilentlyContinue   # un jurnal vechi nu ramane langa un diff nou
Push-Location $root
try {
    try { $step = Get-StepFiles }
    catch { Write-Host "prepare-review: $($_.Exception.Message)" -ForegroundColor Red; exit 2 }
    $files = $step.All
    if ($files.Count -eq 0) { Write-Host "prepare-review: nicio schimbare fata de '$Base'." -ForegroundColor Red; exit 2 }

    # Diff-ul: fisierele urmarite, apoi cele noi (git diff --no-index iese cu 1 cand exista diferente).
    $fingerprint = Get-StepFingerprint $files
    $gitDiff = '-c', 'core.quotepath=false', 'diff', '--no-ext-diff', '--no-color'
    $diff = [System.Collections.Generic.List[string]]::new()
    $diff.AddRange([string[]] @(& git @gitDiff $Base 2>$null))
    if ($LASTEXITCODE -ne 0) { Write-Host 'prepare-review: diff-ul nu a putut fi scris.' -ForegroundColor Red; exit 2 }
    foreach ($file in $step.Untracked) {
        $part = @(& git @gitDiff --no-index -- /dev/null $file 2>$null)
        if ($LASTEXITCODE -gt 1 -or $part.Count -eq 0) {
            Write-Host "prepare-review: fisierul nou '$file' nu a putut fi trecut in diff." -ForegroundColor Red
            exit 2
        }
        $diff.AddRange([string[]] $part)
    }
    [System.IO.File]::WriteAllLines($patch, $diff, [System.Text.UTF8Encoding]::new($false))

    $log = [System.Collections.Generic.List[string]]::new()
    $log.Add("Pas: $Pas")
    $log.Add("Runda: $Runda")
    $log.Add("Baza: $Base ($(& git rev-parse --short $Base))")
    $log.Add("Rulat la: $((Get-Date).ToString('yyyy-MM-dd HH:mm:ss'))")
    $log.Add("Amprenta: $fingerprint")
    $log.Add("Fisiere atinse ($($files.Count)):")
    $files | ForEach-Object { $log.Add("  $_") }

    $failed = [System.Collections.Generic.List[string]]::new()
    $found = Get-ErpReviewChecks -Files $files
    $checks = @($found | Where-Object { $_ })   # tablou si cand functia intoarce o verificare sau niciuna
    if ($checks.Count -eq 0) { $log.Add(''); $log.Add('Nicio verificare mecanica pentru aceste fisiere.') }
    foreach ($check in $checks) {
        $log.Add('')
        $log.Add("== $($check.Name): $($check.Exe) $($check.Arguments -join ' ')$(if ($check.WorkDir) { "  (in $($check.WorkDir))" })")
        if ($check.Name -ceq 'teste-unitare' -and $failed.Contains('compilare')) {
            $log.Add('cod de iesire: sarit (compilarea a picat)')
            $failed.Add($check.Name)
            continue
        }
        Write-Host "prepare-review: $($check.Name)..."
        if ($check.WorkDir) { Push-Location (Join-Path $root $check.WorkDir) }
        try {
            $output = @(& $check.Exe @($check.Arguments) 2>&1 | ForEach-Object { "$_" })
            $code = $LASTEXITCODE
        }
        catch {
            # Executabil lipsa sau eroare la pornire: verificarea e picata, nu sarita.
            $output = @("nu a putut fi pornita: $($_.Exception.Message)")
            $code = -1
        }
        finally { if ($check.WorkDir) { Pop-Location } }
        $log.Add("cod de iesire: $code")
        if ($code -ne 0) { $failed.Add($check.Name) }
        $keep = if ($code -ne 0) { 300 } else { 40 }
        if ($output.Count -gt $keep) { $log.Add("(ultimele $keep din $($output.Count) linii)") }
        $output | Select-Object -Last $keep | ForEach-Object { $log.Add("  $_") }
    }

    if ($TesteSql.Count -gt 0) {
        $log.Add('')
        $log.Add("== teste-sql: build/test-sql.ps1 -Project $($TesteSql -join ',')")
        if ($failed.Count -gt 0) {
            $log.Add('cod de iesire: sarit (alta verificare a picat)')
            $failed.Add('teste-sql')
        }
        else {
            Write-Host 'prepare-review: teste-sql...'
            $global:LASTEXITCODE = 0
            try {
                $output = @(& (Join-Path $PSScriptRoot 'test-sql.ps1') -Project $TesteSql *>&1 | ForEach-Object { "$_" })
                $code = $global:LASTEXITCODE
            }
            catch {
                $output = @("oprit cu eroare: $($_.Exception.Message)")
                $code = -1
            }
            $log.Add("cod de iesire: $code")
            if ($code -ne 0) { $failed.Add('teste-sql') }
            $keep = if ($code -ne 0) { 300 } else { 40 }
            if ($output.Count -gt $keep) { $log.Add("(ultimele $keep din $($output.Count) linii)") }
            $output | Select-Object -Last $keep | ForEach-Object { $log.Add("  $_") }
        }
    }

    # Diff-ul a fost scris inaintea verificarilor: daca fisierele s-au schimbat intre timp, pachetul nu mai e valabil.
    if ((Get-StepFingerprint (Get-StepFiles).All) -cne $fingerprint) {
        $log.Add('')
        $log.Add('Fisierele s-au schimbat in timpul verificarilor. Ruleaza din nou scriptul.')
        $failed.Add('fisiere-schimbate')
    }

    $log.Add('')
    $log.Add($(if ($failed.Count -eq 0) { 'REZULTAT: TRECUT' } else { "REZULTAT: PICAT ($($failed -join ', '))" }))
    [System.IO.File]::WriteAllLines($logPath, $log, [System.Text.UTF8Encoding]::new($false))
}
finally {
    Pop-Location
    [Console]::OutputEncoding = $consoleEncoding
}

Write-Host "prepare-review: $folder (cerinta.md, diff.patch, verificari.log) - $($log[-1])"
exit $(if ($failed.Count -eq 0) { 0 } else { 1 })
