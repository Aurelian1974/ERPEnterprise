#Requires -Version 7.4
# Codul de iesire al scanarii dependentelor (build/check-vulnerabilities.ps1, SEC-04): eod.ps1 opreste livrarea dupa el. In locul lui dotnet si npm ruleaza doua
# programe false, gasite primele in PATH, cu rapoarte pregatite si cu codul de iesire al celor adevarate: npm audit iese cu 1 la orice constatare.

BeforeAll {
    $script:Scan = Join-Path $PSScriptRoot '..' 'check-vulnerabilities.ps1'
    $script:Fake = (New-Item -ItemType Directory (Join-Path $TestDrive 'programe')).FullName
    $script:OldPath = $env:PATH
    $env:PATH = $script:Fake + [IO.Path]::PathSeparator + $env:PATH

    function Set-Program([string] $Name, [string] $Report, [int] $ExitCode) {
        Set-Content (Join-Path $script:Fake "$Name.json") $Report
        Set-Content (Join-Path $script:Fake "$Name.cmd") "@type `"%~dp0$Name.json`"`r`n@exit /b $ExitCode"
    }

    function Set-Reports([string[]] $Npm = @(), [string] $NuGet) {
        $packages = if ($NuGet) { '{"id":"Pachet","resolvedVersion":"1.0.0","vulnerabilities":[{"severity":"' + $NuGet + '","advisoryurl":"x"}]}' }
        Set-Program 'dotnet' ('{"projects":[{"frameworks":[{"topLevelPackages":[],"transitivePackages":[' + $packages + ']}]}]}') 0
        $entries = @($Npm | ForEach-Object { '"pachet-' + $_ + '":{"severity":"' + $_ + '","range":"1.x"}' }) -join ','
        Set-Program 'npm' ('{"metadata":{},"vulnerabilities":{' + $entries + '}}') ([int]($Npm.Count -gt 0))
    }

    # Ce scrie scanarea (cu avertismente) si codul ei de iesire.
    function Invoke-Scan {
        $output = @(& $script:Scan 3>&1 6>&1 | ForEach-Object { "$_" })
        [pscustomobject]@{ Code = $LASTEXITCODE; Output = $output -join "`n" }
    }
}

AfterAll {
    # eod.ps1 ruleaza scanarea adevarata in acelasi proces, dupa teste.
    $env:PATH = $script:OldPath
}

Describe 'check-vulnerabilities.ps1' {
    It 'iese cu 0 fara nicio constatare' {
        Set-Reports
        $result = Invoke-Scan
        $result.Code | Should -Be 0
        $result.Output | Should -Be 'check-vulnerabilities: nicio vulnerabilitate critica (NuGet si npm).'
    }

    It 'iese cu 0 la constatari necritice, cu avertisment, desi npm audit iese cu 1' {
        Set-Reports -Npm 'moderate', 'high'
        $result = Invoke-Scan
        $result.Code | Should -Be 0
        $result.Output | Should -Match '2 vulnerabilitati necritice'
        $result.Output | Should -Match 'npm pachet-moderate 1\.x: moderate'
        $result.Output | Should -Match 'npm pachet-high 1\.x: high'

        Set-Reports -NuGet 'High'
        $result = Invoke-Scan
        $result.Code | Should -Be 0
        $result.Output | Should -Match 'NuGet Pachet 1\.0\.0: High'
    }

    It 'iese cu 1 la o constatare critica: <Line>' -ForEach @(
        @{ Npm = @('moderate', 'critical'); NuGet = ''; Line = 'npm pachet-critical 1.x: critical' }
        @{ Npm = @(); NuGet = 'Critical'; Line = 'NuGet Pachet 1.0.0: Critical' }
    ) {
        Set-Reports -Npm $Npm -NuGet $NuGet
        $result = Invoke-Scan
        $result.Code | Should -Be 1
        $result.Output | Should -Match ([regex]::Escape($Line))
    }

    It 'esueaza cand scanarea npm nu a rulat' {
        Set-Reports
        Set-Program 'npm' '' 1
        { Invoke-Scan } | Should -Throw 'Scanarea npm nu a putut rula*'
    }
}
