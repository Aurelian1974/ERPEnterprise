#Requires -Version 7.4
<#
    Docker Desktop pornit doar cat e nevoie (09.12.2026): pe masina de dezvoltare ruleaza pe Hyper-V, iar masina virtuala tine rezervata toata
    memoria data in Settings › Resources cat timp ruleaza. Scripturile care folosesc Docker (test-sql.ps1, test-e2e.ps1) il pornesc singure,
    iar eod.ps1 il opreste la final, daca nu mai ruleaza niciun container. Seq (jurnalele de dezvoltare) e serviciu Windows, nu container.
#>

function Start-ErpDocker {
    [CmdletBinding()]
    param([int] $TimeoutSeconds = 300)

    docker info --format '{{.ServerVersion}}' *> $null
    if ($LASTEXITCODE -eq 0) { return }
    Write-Host 'Pornesc Docker Desktop...' -ForegroundColor Cyan
    docker desktop start --timeout $TimeoutSeconds *> $null
    docker info --format '{{.ServerVersion}}' *> $null
    if ($LASTEXITCODE -ne 0) { throw 'Docker Desktop nu a pornit (porniti-l manual, cu containere Linux).' }
}

function Stop-ErpDocker {
    [CmdletBinding()]
    param()

    docker info --format '{{.ServerVersion}}' *> $null
    if ($LASTEXITCODE -ne 0) { return }
    $running = @(docker ps -q)
    if ($running.Count -gt 0) {
        Write-Host "Docker ramane pornit: ruleaza $($running.Count) container(e)." -ForegroundColor Yellow
        return
    }
    Write-Host 'Opresc Docker Desktop (memoria revine la Windows; scripturile de teste il pornesc singure).' -ForegroundColor Cyan
    docker desktop stop --timeout 120 *> $null
    if ($LASTEXITCODE -ne 0) { Write-Warning 'Docker Desktop nu s-a oprit; opriti-l manual daca vreti memoria inapoi.' }
}

Export-ModuleMember -Function Start-ErpDocker, Stop-ErpDocker
