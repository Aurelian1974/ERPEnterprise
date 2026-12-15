#Requires -Version 7.4
# Verificarile mecanice ale unui pas, alese dupa fisierele atinse (folosit de build/prepare-review.ps1;
# Docs/arhitectura/bune-practici/00_Proces/CodeReview.md, sectiunea 3).

Set-StrictMode -Version Latest

function New-Check([string] $Name, [string] $Exe, [string[]] $Arguments, [string] $WorkDir = '') {
    [pscustomobject]@{ Name = $Name; Exe = $Exe; Arguments = $Arguments; WorkDir = $WorkDir }
}

function Get-ErpReviewChecks {
    <#
    .SYNOPSIS
        Intoarce, in ordinea rularii, verificarile cerute de fisierele atinse de un pas (cai relative la radacina, cu /).
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][AllowEmptyCollection()][string[]] $Files)

    $files = @($Files | ForEach-Object { $_.Replace('\', '/') })
    $web = 'src/Web/erp-web'
    $isWeb = { param($f) $f.StartsWith("$web/", [StringComparison]::Ordinal) }
    $dotnet = @($files | Where-Object { -not (& $isWeb $_) -and ($_ -match '\.(cs|csproj|props|targets|cshtml|razor|slnx|sql)$' -or $_ -ceq 'build/BannedSymbols.txt' -or $_ -ceq 'global.json') })
    $checks = [System.Collections.Generic.List[object]]::new()

    if ($dotnet.Count -gt 0) {
        $checks.Add((New-Check 'compilare' 'dotnet' @('build', 'Erp.slnx', '-c', 'Release', '-v', 'q', '--nologo')))
        $checks.Add((New-Check 'teste-unitare' 'dotnet' @('test', '--solution', 'Erp.slnx', '-c', 'Release', '--no-build', '--filter-not-trait', 'Category=Integration')))
    }
    if (@($files | Where-Object { $_ -match '\.sql$' }).Count -gt 0) {
        $checks.Add((New-Check 'scripturi-sql' 'pwsh' @('-NoProfile', '-File', 'build/check-sql-scripts.ps1')))
    }
    if (@($files | Where-Object { & $isWeb $_ }).Count -gt 0) {
        foreach ($script in 'lint', 'format:check', 'typecheck', 'check:decimal', 'check:disable', 'test') {
            $checks.Add((New-Check "ui-$($script.Replace(':', '-'))" 'npm' @('run', $script) $web))
        }
    }
    if (@($files | Where-Object { $_ -match '^build/.*\.(ps1|psm1)$' }).Count -gt 0) {
        $checks.Add((New-Check 'pester' 'pwsh' @('-NoProfile', '-Command', '$r = Invoke-Pester -Path build/tests -PassThru -Output None; if ($null -eq $r -or $r.Result -cne ''Passed'') { exit 1 }; exit 0')))
    }
    if (@($files | Where-Object { $_ -match '\.md$' -or $_ -match '^\.(claude|github)/' }).Count -gt 0) {
        $checks.Add((New-Check 'documente' 'pwsh' @('-NoProfile', '-File', 'build/check-docs.ps1')))
    }
    return , $checks.ToArray()
}

Export-ModuleMember -Function Get-ErpReviewChecks
