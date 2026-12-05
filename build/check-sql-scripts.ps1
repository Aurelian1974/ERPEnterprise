#Requires -Version 7.4
<#
.SYNOPSIS
    Verificarile scripturilor SQL din build-ul kitului (Test-KitScripts, 8.5), fata de ultima versiune livrata: nume MIG-01, prefixe unice,
    CREATE OR ALTER in Programmability, fara dbo., UTF-8 fara BOM si MIG-02 (migratiile livrate nu se modifica). ~1-2 secunde.
    Ruleaza din hook-ul pre-commit (.githooks/pre-commit) cand se schimba scripturi .sql; aceeasi verificare o face si build/package-kit.ps1.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Import-Module (Join-Path $PSScriptRoot 'KitBuilder.psm1') -Force
$previous = Get-KitPreviousTag -Version '9999.0.0' -Tags @(Get-KitVersionTags -RepoRoot $root)
$errors = Test-KitScripts -RepoRoot $root -PreviousTag $previous
if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Host "  EROARE: $_" -ForegroundColor Red }
    Write-Host "Scripturile SQL nu trec verificările kitului (față de $previous)." -ForegroundColor Red
    exit 1
}
