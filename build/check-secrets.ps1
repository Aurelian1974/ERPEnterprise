<#
.SYNOPSIS
    Refuza un commit sau o livrare cu un secret in depozit (SEC-02).
.DESCRIPTION
    Ruleaza din .githooks/pre-commit la orice commit si din build/eod.ps1 inainte de push, sau manual: ./build/check-secrets.ps1
    Tiparele sunt in build/SecretRules.psm1. Un secret gasit se scoate din fisier si se schimba la sursa lui: ce a ajuns o data intr-un commit se socoteste
    compromis. O linie care numai seamana cu un secret primeste marcajul „secret-fals: <motiv>”.
    Iese cu 1 si lista locurilor, fara textul gasit.
#>
[CmdletBinding()]
param([string] $Root = (Join-Path $PSScriptRoot '..'))

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'SecretRules.psm1') -Force

$found = @(Find-ErpSecrets -Root (Resolve-Path $Root).Path)
if ($found.Count -gt 0) {
    Write-Host "check-secrets: $($found.Count) locuri care arata ca un secret (SEC-02)" -ForegroundColor Red
    foreach ($place in $found) { Write-Host "  $($place.File):$($place.Line) - $($place.Rule)" }
    exit 1
}
Write-Host 'check-secrets: in regula.'
exit 0
