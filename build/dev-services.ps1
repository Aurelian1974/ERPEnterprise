#Requires -Version 7.4
<#
.SYNOPSIS
    Porneste/opreste manual Erp.Host (BE), Erp.Worker (serviciul de fundal) si Vite (FE) pentru dezvoltare locala.

.DESCRIPTION
    PID-urile si jurnalele sunt in artifacts/dev-run (ignorat de Git). Oprirea inchide procesul inregistrat si copiii lui, dupa PID.
    BE: https://localhost:7180 (profilul Erp.Host, Development). FE: http://localhost:5173 (proxy catre BE).
    Worker: fara port; outbox-ul (contarea automata, emailul, consumatorii modulelor) si joburile. Gata cand jurnalul spune „Application started”.
    In productie Worker-ul e serviciul Windows ErpWorker-<Instanta>, pornit automat de installer.

.EXAMPLE
    ./build/dev-services.ps1 -Action Start -Target Backend
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Start', 'Stop')][string]$Action,
    [Parameter(Mandatory)][ValidateSet('Backend', 'Worker', 'Frontend')][string]$Target
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$runDir = Join-Path $root 'artifacts/dev-run'
$pidFile = Join-Path $runDir "$Target.pid"
New-Item $runDir -ItemType Directory -Force | Out-Null

function Stop-Tree([int]$ProcessId) {
    Get-CimInstance Win32_Process -Filter "ParentProcessId=$ProcessId" | ForEach-Object { Stop-Tree $_.ProcessId }
    Stop-Process -Id $ProcessId -Force -ErrorAction SilentlyContinue
}

function Get-Running {
    if (-not (Test-Path $pidFile)) { return $null }
    $recorded = [int](Get-Content $pidFile -Raw)
    Get-Process -Id $recorded -ErrorAction SilentlyContinue
}

$running = Get-Running
if ($Action -eq 'Stop') {
    if ($running) { Stop-Tree $running.Id; Write-Host "$Target oprit (PID $($running.Id))." }
    else { Write-Host "$Target nu ruleaza." }
    Remove-Item $pidFile -ErrorAction SilentlyContinue
    return
}

if ($running) { Write-Host "$Target ruleaza deja (PID $($running.Id))."; return }

$port = switch ($Target) { 'Backend' { 7180 } 'Frontend' { 5173 } default { $null } }
$owner = if ($port) { Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1 }
if ($owner) {
    $name = (Get-Process -Id $owner.OwningProcess -ErrorAction SilentlyContinue)?.ProcessName
    throw "Portul $port e ocupat de $name (PID $($owner.OwningProcess)); opreste-l sau foloseste dev-stop-*.ps1."
}

if ($Target -eq 'Backend') {
    $file = 'dotnet'
    $arguments = 'run --project src/Host/Erp.Host/Erp.Host.csproj --launch-profile Erp.Host'
    $workDir = $root
    $url = 'https://localhost:7180/health'
}
elseif ($Target -eq 'Worker') {
    $file = 'dotnet'
    $arguments = 'run --project src/Worker/Erp.Worker/Erp.Worker.csproj --launch-profile Erp.Worker'
    $workDir = $root
    $url = $null
}
else {
    $file = 'cmd.exe'
    $arguments = '/c npm run dev'
    $workDir = Join-Path $root 'src/Web/erp-web'
    $url = 'http://localhost:5173'
}

$process = Start-Process $file -ArgumentList $arguments -WorkingDirectory $workDir -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput (Join-Path $runDir "$Target.log") -RedirectStandardError (Join-Path $runDir "$Target.err.log")
$process.Id | Set-Content $pidFile
Write-Host "$Target pornit (PID $($process.Id)); asteptare $(if ($url) { $url } else { 'pornirea' }) ..."
$log = Join-Path $runDir "$Target.log"

for ($i = 0; $i -lt 90; $i++) {
    Start-Sleep 1
    if ($process.HasExited) {
        # Ultimele randuri ale jurnalelor, ca motivul opririi sa se vada direct in consola.
        foreach ($file in @("$Target.err.log", "$Target.log")) {
            $path = Join-Path $runDir $file
            if ((Test-Path $path) -and (Get-Item $path).Length -gt 0) { Write-Host "--- $file ---"; Get-Content $path -Tail 40 | Write-Host }
        }
        throw "$Target s-a oprit; jurnalele complete: artifacts/dev-run/$Target.err.log si $Target.log."
    }
    if (-not $url) {
        if ((Test-Path $log) -and (Select-String -Path $log -Pattern 'Application started' -SimpleMatch -Quiet)) { Write-Host "$Target gata."; return }
        continue
    }
    try {
        if ((Invoke-WebRequest $url -SkipCertificateCheck -TimeoutSec 2 -ErrorAction Stop).StatusCode -eq 200) { Write-Host "$Target gata: $url"; return }
    }
    catch { }
}
throw "$Target nu e gata in 90 s; vezi jurnalele din artifacts/dev-run."
