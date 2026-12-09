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

<#
.SYNOPSIS
    Imaginea SQL Server de test cu colatia deja schimbata (docker commit), ca fiecare container sa porneasca in cateva secunde, fara
    repornirea pentru MSSQL_COLLATION. Se creeaza o data pentru o imagine de baza si o colatie; imaginile vechi ale aceluiasi nume se sterg.
    Parola sa e generata la creare si tinuta in eticheta imaginii (containere locale de test, de unica folosinta); MSSQL_SA_PASSWORD nu mai
    are efect pe un master existent. Folderul /var/opt/mssql/erp-template e al contului mssql: acolo se monteaza volumul bazelor-sablon.
    Intoarce Image si Password.
#>
function Initialize-ErpTestSqlImage {
    param(
        [Parameter(Mandatory)][string] $Name,
        [Parameter(Mandatory)][string] $BaseImage,
        [Parameter(Mandatory)][string] $Collation
    )
    $id = docker image inspect $BaseImage --format '{{.Id}}' 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $id) { throw "Imaginea $BaseImage lipseste." }
    $tag = "erp-test-sql:$Name-" + ($id -replace '^sha256:', '').Substring(0, 12)
    $password = docker image inspect $tag --format '{{ index .Config.Labels "erp.test.sa" }}' 2>$null
    if ($LASTEXITCODE -eq 0 -and $password) { return [pscustomobject]@{ Image = $tag; Password = $password } }

    Write-Host "Pregatesc imaginea $tag (colatia $Collation), o singura data..." -ForegroundColor Cyan
    $password = 'Erp#' + [guid]::NewGuid().ToString('N') + 'aA1'
    $container = "erp-test-sql-bake-$Name"
    docker rm -f $container *> $null
    docker run -d --name $container -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=$password" -e "MSSQL_COLLATION=$Collation" -e MSSQL_AGENT_ENABLED=true $BaseImage | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Containerul de pregatire a imaginii $tag nu a pornit." }
    try {
        # Gata = colatia ceruta la 6 verificari la rand (serverul raspunde o data, apoi se reporneste pentru colatie).
        $stable = 0
        $deadline = (Get-Date).AddMinutes(5)
        while ($stable -lt 6) {
            if ((Get-Date) -gt $deadline) { throw "Serverul din $container nu a ajuns la colatia $Collation in 5 minute." }
            Start-Sleep -Seconds 2
            $current = docker exec $container /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P $password -h -1 -W -Q "SET NOCOUNT ON; SELECT CAST(SERVERPROPERTY('Collation') AS varchar(128));" 2>$null | Select-Object -First 1
            $stable = if ("$current".Trim() -eq $Collation) { $stable + 1 } else { 0 }
        }
        docker exec -u root $container sh -c 'mkdir -p /var/opt/mssql/erp-template && chown mssql /var/opt/mssql/erp-template' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Folderul sabloanelor nu s-a creat in $container." }
        docker stop -t 60 $container | Out-Null
        docker commit --change "LABEL erp.test.sa=$password" $container $tag | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Imaginea $tag nu s-a salvat." }
    }
    finally {
        docker rm -f $container *> $null
    }
    # Imaginile pregatite din alta imagine de baza (o versiune mai veche a serverului) nu mai sunt folosite.
    docker images 'erp-test-sql' --format '{{.Repository}}:{{.Tag}}' | Where-Object { $_ -like "erp-test-sql:$Name-*" -and $_ -ne $tag } | ForEach-Object { docker rmi $_ *> $null }
    [pscustomobject]@{ Image = $tag; Password = $password }
}

Export-ModuleMember -Function Start-ErpDocker, Stop-ErpDocker, Initialize-ErpTestSqlImage
