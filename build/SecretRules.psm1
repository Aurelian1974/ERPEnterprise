#Requires -Version 7.4
# Secretele ajunse in depozit (SEC-02): tiparele cautate de build/check-secrets.ps1, din hook-ul pre-commit si din build/eod.ps1.
# Se cauta in tot ce e pus in commit (indexul Git), nu numai in fisierele schimbate: dureaza sub doua secunde.

Set-StrictMode -Version Latest

# Fisierele de test au parole inventate, scrise pe fata; pentru ele raman tiparele care recunosc un secret adevarat dupa forma lui.
$script:TestFiles = @('*.Tests/*', 'src/Tests/*', '*.test.ts', '*.test.tsx', 'src/Web/erp-web/e2e/*', 'build/tests/*', 'build/e2e-sim/*')

$script:Rules = @(
    @{ Name = 'cheie privată'; Pattern = '-----BEGIN [A-Z ]*PRIVATE KEY-----' }
    @{ Name = 'jeton de serviciu'; Pattern = '\b(gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{50,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{35}|xox[baprs]-[A-Za-z0-9-]{10,}|sk-[A-Za-z0-9_-]{20,}|eyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]+)' }
    @{ Name = 'cheie de licență Syncfusion'; Pattern = '\b(Mgo\+DSM|Ngo9BigBO|ORg4AjUWIQA)[A-Za-z0-9+/=]{10,}' }
    @{ Name = 'parolă în șirul de conectare'; Pattern = '(?i)(\b(server|data source|user id|uid)\s*=[^"'']*;\s*(password|pwd)\s*=\s*[^;"''{}$<>%()\s]{4,}|\b(password|pwd)\s*=\s*[^;"''{}$<>%()\s]{4,};[^"'']*\b(server|data source|user id|uid)\s*=)' }
    @{ Name = 'parolă sau cheie scrisă în fișier'; Pattern = '(?i)(password|passwd|pwd|parola|secret|api_?key|access_?token|refresh_?token|licen[sc]e_?key)["'']?\s*[:=]\s*["''](?!/)(?=[^"'']*\d)(?=[^"'']*[a-z])[^"''{}$<>\s]{8,}["'']'; SkipTests = $true }
    # In YAML valoarea poate sta fara ghilimele sau cu tot elementul intre ghilimele (- "NUME=valoare"); o variabila (${...}) nu e secret.
    @{ Name = 'parolă sau cheie scrisă în fișier'; Pattern = '(?i)(password|passwd|pwd|parola|secret|api_?key|access_?token|refresh_?token|licen[sc]e_?key)\s*[:=]\s*(?![#&*!|>"''])(?=\S*\d)(?=\S*[a-z])[^"''{}$<>\s]{8,}["'']?\s*(#.*)?$'; SkipTests = $true; Files = @('*.yml', '*.yaml') }
)

$script:SecretFiles = '(?i)(\.(pfx|p12|key|pem|snk|jks|kdbx|ppk)|(^|/)(id_rsa|id_ed25519|\.env(\.[^/]+)?|initial-admin\.txt|credentials\.json|settings\.local\.json|syncfusion-license\.txt))$'

function Find-ErpSecrets {
    <#
    .SYNOPSIS
        Cauta secrete in fisierele din indexul Git al folderului dat.
    .DESCRIPTION
        Intoarce cate un obiect pe loc gasit (File, Line, Rule), fara textul lui: rezultatul ajunge in jurnale. O linie care numai seamana cu un secret se
        lasa cu marcajul „secret-fals: <motiv>” pe ea.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)] [string] $Root)

    $files = @(& git -C $Root -c core.quotepath=false ls-files)
    if ($LASTEXITCODE -ne 0) { throw 'git ls-files a esuat.' }
    foreach ($file in $files) {
        if ($file -match $script:SecretFiles) { [pscustomobject]@{ File = $file; Line = 0; Rule = 'fișier de secrete' } }
    }

    foreach ($rule in $script:Rules) {
        $paths = @($rule.ContainsKey('Files') ? $rule.Files : '.')
        if ($rule.ContainsKey('SkipTests')) { $paths += $script:TestFiles | ForEach-Object { ":(exclude)$_" } }
        $found = @(& git -C $Root -c core.quotepath=false grep --cached -nIP -e $rule.Pattern -- @paths)
        # 0 = gasit, 1 = nimic; orice altceva inseamna ca nu s-a cautat.
        if ($LASTEXITCODE -gt 1) { throw "git grep a esuat la tiparul '$($rule.Name)'." }
        foreach ($line in $found) {
            if ($line -match 'secret-fals:\s*\S' -or $line -notmatch '^(?<file>.+?):(?<line>\d+):') { continue }
            [pscustomobject]@{ File = $Matches['file']; Line = [int] $Matches['line']; Rule = $rule.Name }
        }
    }
}

Export-ModuleMember -Function Find-ErpSecrets
