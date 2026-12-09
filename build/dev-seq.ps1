#Requires -Version 7.4
<#
.SYNOPSIS
    Seq local (jurnalele si urmele Erp.Host si Erp.Worker in dezvoltare): http://localhost:5341.

.DESCRIPTION
    Implicit Seq e serviciul Windows „Seq” (09.12.2026), cu pornire automata, legat doar de localhost, fara autentificare: Docker nu mai
    trebuie sa ruleze permanent (masina virtuala Hyper-V a Docker Desktop tine rezervata memoria cat ruleaza). Instalarea, o data, ca
    administrator: winget install Datalust.Seq; Seq.exe service install --storage=C:\ProgramData\Seq --listen=http://localhost:5341 --setup;
    Seq.exe config set -k firstRun.noAuthentication -v true --storage=C:\ProgramData\Seq; Seq.exe service restart.
    Pe o masina fara serviciu, scriptul porneste ca inainte containerul erp-seq (datalust/seq), daca Docker ruleaza.
    Host-ul si Worker-ul trimit acolo prin OTLP doar cu Telemetry:OtlpEndpoint din appsettings.Development.json (Erp.Hosting.Telemetry).
    Fara Seq, scriptul doar avertizeaza: aplicatia merge si fara el (exportul esuat nu o opreste).
#>
[CmdletBinding()]
param()

$service = Get-Service -Name Seq -ErrorAction SilentlyContinue
if ($service) {
    if ($service.Status -ne 'Running') {
        try { Start-Service -Name Seq -ErrorAction Stop }
        catch { Write-Warning "Serviciul Seq e oprit și nu a putut fi pornit fără drepturi de administrator ($($_.Exception.Message))."; return }
    }
    Write-Host "Seq rulează (serviciu Windows): http://localhost:5341"
    return
}

$name = 'erp-seq'
docker info --format '{{.ServerVersion}}' *> $null
if ($LASTEXITCODE -ne 0) {
    Write-Warning 'Seq nu e instalat ca serviciu, iar Docker nu rulează: jurnalele de dezvoltare nu pornesc; aplicația merge și fără ele.'
    return
}

$state = docker inspect -f '{{.State.Running}}' $name 2>$null
if ($state -eq 'true') { Write-Host "Seq rulează (container): http://localhost:5341"; return }
if ($LASTEXITCODE -eq 0) {
    docker start $name | Out-Null
}
else {
    docker run -d --name $name --restart unless-stopped --memory 1g -p 127.0.0.1:5341:80 -v erp-seq-data:/data `
        -e ACCEPT_EULA=Y -e SEQ_FIRSTRUN_NOAUTHENTICATION=true datalust/seq | Out-Null
}
if ($LASTEXITCODE -ne 0) { Write-Warning "Containerul $name nu a pornit; vezi docker logs $name."; return }
Write-Host "Seq pornit (container): http://localhost:5341"
