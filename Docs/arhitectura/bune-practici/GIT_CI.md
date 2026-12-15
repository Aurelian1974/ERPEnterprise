# Bune practici · Git, revizuire și integrare continuă (`GIT-`)

Parte din [Bune practici](BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo. Se citește la commit, pull request, CI (`.github/workflows`) și livrare. Reguli legate: [teste](TESTE.md), [checklist de revizuire](CHECKLIST_REVIZUIRE.md).

## 1. Reguli

| ID | Nivel | Regulă |
| --- | --- | --- |
| `GIT-01` | O | Un singur depozit (monorepo) pentru backend, frontend, migrații, installer și documentație. Ramura principală `main` e mereu livrabilă. Schimbările mici, verificate local, se pot face direct pe `main` (echipa e un om plus Claude); cele mari sau riscante se fac pe ramuri scurte (`feat/sales-invoice-validate`, `claude/…`), unite prin pull request. |
| `GIT-02` | O | Mesajele de commit, în română, încep cu modulul și partea atinsă, apoi spun ce s-a făcut: `Achizitii A7.3: evaluarea furnizorilor…`, `Nucleu: gol în serie la rollback`. Codurile de eroare, regulile și criteriile atinse se pot cita prin ID. Din ele se alcătuiește nota de versiune pentru clienți. |
| `GIT-03` | O | Orice schimbare trece prin revizuire (și în echipa de un om plus Claude: Claude revizuiește codul scris de om și invers), folosind [checklist-ul de revizuire](CHECKLIST_REVIZUIRE.md). |
| `GIT-04` | O | Nicio schimbare nu rămâne pe `main` neverificată, iar un `main` roșu se repară înaintea oricărei alte lucrări. Verificările backend rulează local, la fiecare livrare, din `build/eod.ps1`: înainte de commit, compilarea Release fără avertismente, testele unitare și de arhitectură, testele Pester ale build-ului de kit și scanarea dependențelor vulnerabile (`SEC-04`); integrarea SQL pe SQL Server real (cu migrațiile pe bază goală și pe baza din versiunea anterioară, `MIG-07`) după push, în fundal, iar la kit înainte de commit, cu toate proiectele. Orice eșec oprește commitul sau tagul. Pe GitHub rulează automat doar `ci-web.yml` (lint, formatare, tipuri, Vitest), la schimbările de UI; `ci.yml` rulează doar la cerere, iar fără CI verde nu se unește un pull request. Hook-ul `.githooks/pre-commit` prinde înainte de commit ce ar pica mai târziu și nu se ocolește cu `--no-verify`. Cum rulează fiecare: secțiunea 2. |
| `GIT-05` | O | Versiunea produsului are 5 componente: `AAAA.LL.Major.Release.ServicePack` (de exemplu `2026.11.8.2.3`); fiecare versiune livrată are tag în Git și pachet de instalare reproductibil. Formele mai scurte se compară completate cu zero. |
| `GIT-06` | O | Kitul se construiește la cerere, când lucrul e gata de testare, nu la fiecare commit. Livrarea obișnuită a unui task (`build/eod.ps1`) face numai commit și push, fără kit și fără tag. Livrarea cu kit (`build/eod.ps1 -Kit`), numai la cererea responsabilului proiectului, rulează înainte de commit integrarea SQL cu toate proiectele, apoi construiește kitul din commitul trimis, îl verifică și pune pe commit tagul cu versiunea kitului; instalarea de test se actualizează manual din kit. Un kit primește întotdeauna tag, iar un tag de versiune există numai pentru un kit. Procedura: [ghidul de instalare, 3.2 și 3.5](../08-instalare-actualizare/GHID_INSTALARE_ACTUALIZARE.md). |

## 2. Cum rulează verificările (`GIT-04`)

Descrie ce fac scripturile acum; la o schimbare a lor se actualizează această secțiune, nu textul regulii. Serverele și categoriile de teste: [teste, secțiunea 2](TESTE.md#2-serverul-de-test-și-rularea-integrării-tst-03).

### 2.1 Livrarea: `build/eod.ps1 -Message "<rezumat>"`

| Fel de livrare | Înainte de commit | După push |
| --- | --- | --- |
| Obișnuită (fără comutatoare) | Compilare Release, teste unitare, teste Pester ale build-ului de kit, scanarea dependențelor vulnerabile (`build/check-vulnerabilities.ps1`) | Integrarea SQL în fundal (`build/eod-sql.ps1`): SQL Server 2022, numai proiectele de teste atinse, fără testele de volum |
| `-WaitSql` | În plus, integrarea SQL a proiectelor atinse; un eșec oprește livrarea | — |
| `-AllSql` | Ca la livrarea obișnuită | Integrarea cu toate proiectele și cu testele de volum, în fundal |
| `-FullSql` | În plus, integrarea cu toate proiectele și cu testele de volum, pe SQL Server 2022 și pe SQL Server 2025 (copia serverului de dezvoltare); o dată pe zi | — |
| `-Kit` (`GIT-06`) | În plus, integrarea cu toate proiectele și cu testele de volum | Kitul din commitul trimis, verificarea lui (`PackagedKitTests`) și tagul |
| Kit pentru client (cu cheile de semnare) | Activează singur `-Kit` și `-FullSql`; refuză `-SkipTests` și `-SkipDockerSql` | Ca la `-Kit` |
| `-SqlTests` | În plus, integrarea pe serverul real al mașinii (`-Server valeria`); numai la cerere | — |

`-SkipDockerSql` sare integrarea din Docker (de exemplu la o schimbare numai de scripturi de build); `-SkipTests` sare toate testele. Niciunul nu se folosește la un kit pentru client.

### 2.2 Integrarea SQL de după push

- **Starea** e în `artifacts/test-sql/integrare.json` (`running`, `passed`, `failed`), jurnalul în `integrare.log`. Un eșec afișează un mesaj, iar livrarea următoare rulează integrarea înainte de commit până trece. O integrare încă în curs e înlocuită de cea a livrării următoare.
- **Serverul:** implicit SQL Server 2022, versiunea minimă suportată (`build/test-sql.ps1 -Server ci`); cu `-FullSql` și SQL Server 2025 (`-Server dev`).
- **Selecția proiectelor** (`build/SqlTestSelection.psm1`), față de ultima integrare trecută: o schimbare într-un modul rulează testele lui și ale modulelor care depind de el în cod; Nucleul și fișierele comune de build le rulează pe toate; un script `.sql` adaugă testele installer-ului; documentația, interfața React, configurările și scripturile de livrare nu rulează nimic.
- **Limita selecției:** nu vede efectul unei schimbări SQL asupra testelor unui modul care nu depinde în cod de cel schimbat (aceeași bază, vederile `rpt`, evenimente). De aceea toate proiectele rulează obligatoriu la orice kit și, la cerere, cu `-AllSql` sau `-FullSql`.
- **Testele de volum** (`Category=Volume`: luna de 2 milioane de linii `02.02-C1-A10`, importul a 10.000 de parteneri `02.01-A18`, importul a 50.000 de facturi `02.02-F3-A13`) rulează la orice kit, cu `-AllSql` și cu `-FullSql`, nu la livrarea obișnuită. Criteriile și pragurile lor rămân neschimbate.
- **Durate orientative:** 1–3 minute pentru un modul, ~8 minute pentru toate proiectele.
- **Testele cu praguri de timp strânse** (`Category=Performance`, de exemplu `02.02-C1-A10` sub 100 ms) rulează la final, pe rând, nu în paralel cu celelalte containere.

### 2.3 GitHub și verificările dinaintea commitului

- `ci-web.yml` rulează automat la schimbările de UI (`npm audit` pentru vulnerabilități critice, lint, formatare Prettier, tipuri, folosirile greșite ale zecimalelor text (`npm run check:decimal`, `UI-05`), Vitest). O schimbare numai de documentație nu rulează CI.
- `ci.yml` (backend, installer, integrare SQL) rulează doar la cerere (`workflow_dispatch`).
- Dependabot (`.github/dependabot.yml`) deschide săptămânal PR-uri grupate pentru NuGet și npm și lunar pentru acțiunile GitHub (`SEC-04`). MediatR rămâne la 12.x (licența); Hangfire se actualizează manual, cu scriptul lui.
- Scanarea dependențelor vulnerabile (`SEC-04`): `build/check-vulnerabilities.ps1` rulează din `eod.ps1` înainte de commit, pe toate pachetele NuGet (directe și tranzitive) și npm. O vulnerabilitate critică oprește livrarea; cele mai mici se afișează ca avertisment. O scanare care nu poate rula (fără rețea) oprește și ea livrarea.
- `.githooks/pre-commit` rulează ESLint și Prettier pe fișierele UI din commit, verificările scripturilor SQL (`build/check-sql-scripts.ps1`: `MIG-01`, `MIG-02`) la orice `.sql` și verifică concordanța documentelor (`build/check-docs.ps1`: linkuri, intervalele de reguli din index, limitele de cuvinte și punțile din `.claude`) la orice `.md` din Bune practici, `.github`, `.claude`, `AGENTS.md` sau `CLAUDE.md`. Se activează o dată pe clonă: `git config core.hooksPath .githooks`.

## 3. Deciziile din spatele regulilor

| Dată | Decizie (Aurelian) | Regulă |
| --- | --- | --- |
| 20.11.2026 | Kit și tag la fiecare commit trimis pe GitHub; înlocuită pe 09.12.2026 | `GIT-06` |
| 29.11.2026 | CI împărțit după zonele atinse: `ci.yml` și `ci-web.yml`; documentația nu rulează CI | `GIT-04` |
| 05.12.2026 | Hook-ul `.githooks/pre-commit` | `GIT-04` |
| 09.12.2026 | Verificările backend rulează local, din `build/eod.ps1`, nu pe GitHub; `ci.yml` doar la cerere | `GIT-04` |
| 09.12.2026 | Livrarea obișnuită durează câteva minute, nu 20: integrarea SQL după push, în fundal, numai pe proiectele atinse | `GIT-04` |
| 09.12.2026 | Testele `Category=Performance` rulează la final, pe rând | `GIT-04` |
| 09.12.2026 | Kitul numai la cerere, cu integrarea completă înainte de commit și cu tag | `GIT-06` |
| 13.12.2026 | Testele de volum rulează la orice kit, cu `-AllSql` și cu `-FullSql`, nu la livrarea obișnuită (D7 din [planul Nucleului](../02-module-principale/01-nucleu/PLAN-NUCLEU.md); înlocuiește decizia din 09.12.2026) | `GIT-04` |
