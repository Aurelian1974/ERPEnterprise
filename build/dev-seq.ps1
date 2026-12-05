#Requires -Version 7.4
<#
.SYNOPSIS
    Seq local (jurnalele si urmele Erp.Host si Erp.Worker in dezvoltare): http://localhost:5341.

.DESCRIPTION
    Porneste containerul erp-seq (datalust/seq) daca nu ruleaza; il creeaza la prima rulare, cu volumul erp-seq-data (jurnalele raman intre reporniri)
    si --restart unless-stopped (porneste odata cu Docker). Fara autentificare: portul e legat doar de 127.0.0.1.
    Host-ul si Worker-ul trimit acolo prin OTLP doar cu Telemetry:OtlpEndpoint din appsettings.Development.json (Erp.Hosting.Telemetry).
    Fara Docker, scriptul doar avertizeaza: aplicatia merge si fara Seq (exportul esuat nu o opreste).
    Oprire: docker stop erp-seq. Stergerea jurnalelor: docker rm -f erp-seq; docker volume rm erp-seq-data.
#>
[CmdletBinding()]
param()

$name = 'erp-seq'
docker info --format '{{.ServerVersion}}' *> $null
if ($LASTEXITCODE -ne 0) {
    Write-Warning 'Docker nu ruleaza: Seq (jurnalele de dezvoltare) nu pornește; aplicația merge și fără el.'
    return
}

$state = docker inspect -f '{{.State.Running}}' $name 2>$null
if ($state -eq 'true') { Write-Host "Seq rulează: http://localhost:5341"; return }
if ($LASTEXITCODE -eq 0) {
    docker start $name | Out-Null
}
else {
    docker run -d --name $name --restart unless-stopped --memory 1g -p 127.0.0.1:5341:80 -v erp-seq-data:/data `
        -e ACCEPT_EULA=Y -e SEQ_FIRSTRUN_NOAUTHENTICATION=true datalust/seq | Out-Null
}
if ($LASTEXITCODE -ne 0) { Write-Warning "Containerul $name nu a pornit; vezi docker logs $name."; return }
Write-Host "Seq pornit: http://localhost:5341"
