#Requires -Version 7.4
<#
.SYNOPSIS
    Pregateste revizuirea unui pas cu cod (Docs/arhitectura/bune-practici/00_Proces/CodeReview.md, sectiunea 3).
.DESCRIPTION
    Scrie in artifacts/review/<pas>/ (in afara Git, decizia DS11):
      - diff.patch      schimbarile pasului fata de -Base (implicit HEAD), cu fisierele noi neurmarite;
      - verificari.log  compilarea, testele si lint-ul cerute de fisierele atinse, fiecare cu codul de iesire.
    cerinta.md se scrie inaintea codului: -Init creeaza sablonul (00_Proces/StepDefinition.md) si iese.
    Scriptul nu repara nimic si nu face commit. Un Host pornit blocheaza compilarea: ./build/dev-stop-backend.ps1.
    Iese cu 0 daca toate verificarile au trecut, cu 1 daca una a picat, cu 2 la folosire gresita.
.EXAMPLE
    ./build/prepare-review.ps1 -Pas N5.4 -Init
    ./build/prepare-review.ps1 -Pas N5.4
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')][string] $Pas,
    [switch] $Init,
    [string] $Base = 'HEAD'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Import-Module (Join-Path $PSScriptRoot 'ReviewChecks.psm1') -Force

$folder = Join-Path $root "artifacts/review/$Pas"
$requirement = Join-Path $folder 'cerinta.md'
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

# git, dotnet si npm scriu UTF-8: fara asta diacriticele din diff si din jurnal ies stricate.
$consoleEncoding = [Console]::OutputEncoding
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$logPath = Join-Path $folder 'verificari.log'
Remove-Item $logPath -ErrorAction SilentlyContinue   # un jurnal vechi nu ramane langa un diff nou
Push-Location $root
try {
    $changed = @(& git diff --name-only $Base 2>$null)
    if ($LASTEXITCODE -ne 0) { Write-Host "prepare-review: git diff fata de '$Base' a esuat." -ForegroundColor Red; exit 2 }
    $untracked = @(& git ls-files --others --exclude-standard)
    $files = @($changed + $untracked | Where-Object { $_ } | Sort-Object -Unique)
    if ($files.Count -eq 0) { Write-Host "prepare-review: nicio schimbare fata de '$Base'." -ForegroundColor Red; exit 2 }

    # Diff-ul: fisierele urmarite, apoi cele noi (git diff --no-index iese cu 1 cand exista diferente).
    $patch = Join-Path $folder 'diff.patch'
    $diff = [System.Collections.Generic.List[string]]::new()
    $diff.AddRange([string[]] @(& git diff $Base 2>$null))
    foreach ($file in $untracked) { $diff.AddRange([string[]] @(& git diff --no-index -- /dev/null $file 2>$null)) }
    [System.IO.File]::WriteAllLines($patch, $diff, [System.Text.UTF8Encoding]::new($false))

    $log = [System.Collections.Generic.List[string]]::new()
    $log.Add("Pas: $Pas")
    $log.Add("Baza: $Base ($(& git rev-parse --short $Base))")
    $log.Add("Rulat la: $((Get-Date).ToString('yyyy-MM-dd HH:mm:ss'))")
    $log.Add("Fisiere atinse ($($files.Count)):")
    $files | ForEach-Object { $log.Add("  $_") }

    $failed = [System.Collections.Generic.List[string]]::new()
    $checks = Get-ErpReviewChecks -Files $files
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
