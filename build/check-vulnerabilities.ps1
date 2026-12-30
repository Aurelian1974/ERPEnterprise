<#
.SYNOPSIS
    Scaneaza dependentele NuGet si npm dupa vulnerabilitati cunoscute (SEC-04; planul revizuirii Bunelor practici, pasul R9).
.DESCRIPTION
    Ruleaza din build/eod.ps1 inainte de commit, sau manual: ./build/check-vulnerabilities.ps1
    - NuGet: dotnet list package --vulnerable --include-transitive pe toata solutia;
    - npm: npm audit in src/Web/erp-web (pachetele din package-lock.json).
    O vulnerabilitate critica opreste livrarea (iesire 1). Cele mai mici se afiseaza ca avertisment: se rezolva cu actualizarile
    Dependabot (GIT-04), cel tarziu lunar. Daca scanarea nu poate rula (de exemplu fara retea), scriptul esueaza: o scanare
    care nu a rulat nu e o scanare trecuta.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$critical = [System.Collections.Generic.List[string]]::new()
$other = [System.Collections.Generic.List[string]]::new()

# NuGet: directe si tranzitive, din sursele configurate.
$raw = & dotnet list (Join-Path $root 'Erp.slnx') package --vulnerable --include-transitive --format json 2>&1
if ($LASTEXITCODE -ne 0) { throw "Scanarea NuGet nu a putut rula:`n$($raw -join "`n")" }
$report = ($raw -join "`n") | ConvertFrom-Json
foreach ($project in @($report.projects)) {
    foreach ($framework in @($project.frameworks)) {
        foreach ($package in @($framework.topLevelPackages) + @($framework.transitivePackages) | Where-Object { $_ }) {
            foreach ($vulnerability in @($package.vulnerabilities) | Where-Object { $_ }) {
                $line = "NuGet $($package.id) $($package.resolvedVersion): $($vulnerability.severity), $($vulnerability.advisoryurl)"
                if ($vulnerability.severity -eq 'Critical') { if (-not $critical.Contains($line)) { $critical.Add($line) } }
                elseif (-not $other.Contains($line)) { $other.Add($line) }
            }
        }
    }
}

# npm: npm audit iese cu 1 si cand gaseste ceva, deci raportul JSON se citeste oricum; lipsa lui inseamna ca scanarea nu a rulat.
Push-Location (Join-Path $root 'src/Web/erp-web')
try {
    $raw = & npm audit --json 2>$null
}
finally {
    Pop-Location
}
$audit = try { ($raw -join "`n") | ConvertFrom-Json } catch { $null }
if (-not $audit -or -not $audit.metadata) { throw "Scanarea npm nu a putut rula:`n$($raw -join "`n")" }
foreach ($entry in @($audit.vulnerabilities.PSObject.Properties)) {
    $line = "npm $($entry.Name) $($entry.Value.range): $($entry.Value.severity)"
    if ($entry.Value.severity -eq 'critical') { $critical.Add($line) } else { $other.Add($line) }
}

if ($other.Count -gt 0) {
    Write-Warning "check-vulnerabilities: $($other.Count) vulnerabilitati necritice (se rezolva cu actualizarile Dependabot, SEC-04):"
    $other | ForEach-Object { Write-Host "  - $_" }
}
if ($critical.Count -gt 0) {
    Write-Host "check-vulnerabilities: $($critical.Count) vulnerabilitati critice; livrarea se opreste (SEC-04)" -ForegroundColor Red
    $critical | ForEach-Object { Write-Host "  - $_" }
    exit 1
}
Write-Host 'check-vulnerabilities: nicio vulnerabilitate critica (NuGet si npm).'
# Explicit: altfel ar ramane codul lui npm audit, 1 la orice constatare, iar eod.ps1 ar opri livrarea si pentru una necritica.
exit 0
