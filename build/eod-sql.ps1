#Requires -Version 7.4
<#
.SYNOPSIS
    Integrarea SQL de dupa livrare: pornita de eod.ps1 in fundal, dupa tag (GIT-04).

.DESCRIPTION
    Ruleaza build/test-sql.ps1 -NoBuild pe serverele cerute (implicit SQL Server 2022, -Server ci) pentru commitul livrat si tine starea in
    artifacts/test-sql/integrare.json: running (cu PID-ul, ca livrarea urmatoare sa o poata opri), passed sau failed. Jurnalul complet:
    artifacts/test-sql/integrare.log. La sfarsit opreste Docker Desktop daca nu mai ruleaza niciun container; la esec afiseaza un mesaj.
    Dupa un esec, eod.ps1 ruleaza integrarea inainte de commit pana trece din nou.

.EXAMPLE
    ./build/eod-sql.ps1 -Commit (git rev-parse HEAD)
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Commit,

    [string] $Version,

    [ValidateSet('dev', 'ci')]
    [string[]] $Server = @('ci'),

    # Proiectele atinse de livrare (eod.ps1), despartite prin virgula; implicit toate.
    [string] $Project,

    # Fara testele de volum (kitul de test).
    [switch] $NoVolume,

    # Fara fereastra de mesaj la esec (rulari automate).
    [switch] $Quiet
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$folder = Join-Path $root 'artifacts/test-sql'
New-Item -ItemType Directory -Force $folder | Out-Null
$statusFile = Join-Path $folder 'integrare.json'
$log = Join-Path $folder 'integrare.log'
$started = Get-Date
$projects = @("$Project" -split ',' | Where-Object { $_ })
# Commitul ultimei integrari trecute: de la el compara livrarea urmatoare ce s-a schimbat. Ramane cel vechi pana trece rularea aceasta.
$verified = if (Test-Path $statusFile) { $old = Get-Content $statusFile -Raw | ConvertFrom-Json; $old.VerifiedCommit ?? $(if ($old.State -eq 'passed') { $old.Commit }) }

function Set-Status([string] $State, [string] $Detail) {
    [ordered]@{
        State        = $State
        Commit       = $Commit
        VerifiedCommit = if ($State -eq 'passed') { $Commit } else { $verified }
        Version      = $Version
        Projects     = $projects
        Servers      = $Server
        Pid          = $PID
        ProcessStart = (Get-Process -Id $PID).StartTime.ToString('o')
        Started      = $started.ToString('o')
        Finished     = if ($State -eq 'running') { $null } else { (Get-Date).ToString('o') }
        Detail       = $Detail
        Log          = $log
    } | ConvertTo-Json | Set-Content $statusFile -Encoding utf8NoBOM
}

Set-Status 'running' ''
"Integrarea SQL dupa livrare: commit $Commit, $(Get-Date -Format 'dd.MM.yyyy HH:mm')" | Set-Content $log -Encoding utf8NoBOM

$state = 'passed'
$detail = ''
try {
    foreach ($name in $Server) {
        $arguments = @{ Server = $name; NoBuild = $true }
        if ($projects) { $arguments.Project = $projects }
        if ($NoVolume) { $arguments.NoVolume = $true }
        & (Join-Path $PSScriptRoot 'test-sql.ps1') @arguments *>> $log
        if ($LASTEXITCODE -ne 0) {
            $state = 'failed'
            $detail = "Server ${name}: " + ((Select-String -Path $log -Pattern 'PICAT\s+\d+ teste' | ForEach-Object { ($_.Line.Trim() -split '\s+')[0] }) -join ', ')
            break
        }
    }
}
catch {
    $state = 'failed'
    $detail = "$_"
    "EROARE: $_" | Add-Content $log
}
Set-Status $state $detail

try {
    Import-Module (Join-Path $PSScriptRoot 'DockerDesktop.psm1') -Force
    Stop-ErpDocker
}
catch { "Docker nu s-a oprit: $_" | Add-Content $log }

if ($state -eq 'failed') {
    if (-not $Quiet) {
        $text = "Integrarea SQL a picat pentru livrarea $Version ($($Commit.Substring(0, 7))).`n$detail`n`nJurnal: $log`nLivrarea urmatoare o ruleaza inainte de commit."
        (New-Object -ComObject WScript.Shell).Popup($text, 0, 'ERP: integrarea SQL a picat', 48) | Out-Null
    }
    exit 1
}
