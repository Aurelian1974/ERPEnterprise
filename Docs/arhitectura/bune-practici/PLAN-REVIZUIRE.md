# Bune practici · Planul revizuirii din 15.12.2026

Plan de lucru pentru revizuirea de formă și concordanță a [Bunelor practici](BUNE_PRACTICI.md) și a configurării agenților (`AGENTS.md`, `CLAUDE.md`, `.github`, `.claude`). Cerut de Aurelian pe 15.12.2026. Nu e o parte cu reguli: se citește numai când se lucrează la această revizuire și se retrage când lista din secțiunea 4 e goală.

## 1. Ce s-a constatat

**Încărcarea regulilor.** Lanțul funcționează (`CLAUDE.md` importă `AGENTS.md`; `.claude/rules/<domeniu>.md` importă instrucțiunea din `.github/instructions`, care trimite la partea din Bune practici), fără linkuri rupte și cu globuri identice. Goluri:

- `SECURITATE.md`, `GIT_CI.md` și checklist-ul pentru cod nu sunt trimise de nicio instrucțiune pe domeniu.
- Regulile SQL se încarcă numai la `**/*.sql`, nu și la SQL-ul scris în C# (store-uri și interogări din `Infrastructure`).
- `backend.instructions.md` și `sql.instructions.md` nu cuprind `NET-22`–`NET-24`, `SP-22`–`SP-24` și precizarea `SQL-16`.
- `AGENTS.md` (778 de cuvinte), `CLAUDE.md` (746) și `erp-autonomous` (514) depășesc limitele din [ghidul de configurare](../../../.github/README.md).
- Agentul ERP Implementer interzicea commitul fără autorizare, contrar permisiunii permanente din `AGENTS.md`.
- Detaliul despre DropDownList din `frontend.instructions.md` nu are regulă-sursă în `UI-12`.
- `erp-vertical-slice` nu pomenește livrarea, checklist-ul și lista „Rămase de făcut”.

**Conținutul părților.**

- `GIT-04`, `TST-03` și `TST-08` amestecă regula, procedura de rulare și istoricul deciziilor într-o singură celulă de 400–1000 de cuvinte.
- Contradicții: „CI la fiecare push” față de verificările locale din 09.12.2026 (`GIT-04`, `MIG-07`, `TST-09`); Setup împărțit „în 5 părți” și „în 3 joburi” (`TST-03`); actualizare lunară (`SEC-04`) față de Dependabot săptămânal (`GIT-04`).
- Lipsesc reguli pentru: izolarea pe `CompanyId` în proceduri și interogări; sumele ca string în JSON pe server; convențiile de API; testele de interfață (Vitest) și Pester; antiforgery, chei API și accesul între firme în `SECURITATE.md`.
- Checklist-ul nu acoperă `NET-06`, `NET-07`, `NET-16`, `UI-05`, `UI-07`, `SEC-03`, `SEC-04`, `GIT-02`, `TST-09` și lista „Rămase de făcut”.
- Antetul indexului era un paragraf de istoric; revizuirile din 03.12 și 15.12 erau nevalidate.

## 2. Decizii (Aurelian, 15.12.2026)

| Nr. | Decizie |
| --- | --- |
| DR1 | Planul stă în acest fișier, cu lista „Rămase de făcut”. |
| DR2 | `AGENTS.md` și `CLAUDE.md` se scurtează sub limită; limita nu se ridică. |
| DR3 | `.editorconfig` se creează, într-un pas propriu. |
| DR4 | Revizuirile din 03.12.2026 și 15.12.2026 sunt validate. |
| DR5 | Regulile `SP-25`, `NET-25`, `NET-26`, `TST-10`, `SEC-06`, `SEC-07` și precizarea la `SEC-04` sunt validate. |
| DR6 | `NET-13`: se activează `AnalysisMode` `Recommended` (pasul R10). |
| DR7 | `UI-01`: Prettier se adaugă în `src/Web/erp-web` (pasul R11). |

## 3. Pași

Fiecare pas se livrează separat cu `build/eod.ps1`. Regulile noi sau cu sens schimbat se trec în tabelul reviziei din index; cele din R1 și R4 au fost validate de Aurelian pe 15.12.2026 (DR5).

| Pas | Ce face | Schimbă conținutul regulilor | Stare |
| --- | --- | --- | --- |
| R1 | Concordanță: `MIG-07`, `TST-09`, `SEC-04`, intervalul `NET` din instrucțiuni, agentul Implementer | Numai `SEC-04` (precizare, validată) | Făcut, 15.12.2026 |
| R3 | Indexul: tabel de stare și istoric, validările DR4, nota despre ordinea ID-urilor | Nu | Făcut, 15.12.2026 (livrat cu R1) |
| R2 | `GIT-04`, `TST-03`, `TST-08`: regula în câteva fraze, secțiuni separate „Cum rulează” și istoricul deciziilor | Nu, doar forma | Făcut, 15.12.2026 |
| R4 | Reguli noi sau precizate: `CompanyId`, JSON zecimal pe server, convenții de API, DropDownList în `UI-12`, teste de interfață și Pester, completări `SEC` | Da, validate (DR5) | Făcut, 15.12.2026: `SP-25`, `NET-25`, `NET-26`, `TST-10`, `SEC-06`, `SEC-07`, precizarea `UI-12` |
| R5 | Checklist-ul completat cu regulile obligatorii fără punct de verificare | Nu | Făcut, 15.12.2026 |
| R6 | `.github` și `.claude`: trimiteri la `SECURITATE`, `GIT_CI` și checklist; glob pentru SQL din C#; regulile noi în instrucțiuni; `erp-vertical-slice` completat; `AGENTS.md`, `CLAUDE.md` și `erp-autonomous` sub limită | Nu | Făcut, 15.12.2026 (`AGENTS.md` 627 de cuvinte, `CLAUDE.md` 647, `erp-autonomous` 496) |
| R7 | Verificare automată în pre-commit (`build/check-docs.ps1`): linkuri, intervalele de ID-uri din index față de regulile definite, limitele de cuvinte, paritatea `applyTo` ↔ `paths` | Nu | Făcut, 15.12.2026 |
| R8 | `.editorconfig` comun (`NET-13`, DR3), cu avertismentele de compilare pe care le scoate | Nu | Făcut, 15.12.2026: descrie stilul existent, fără severități ridicate; compilarea Release trece cu 0 avertismente |
| R9 | Scanarea dependențelor vulnerabile la livrare (`dotnet list package --vulnerable`, `npm audit`), cerută de `SEC-04` și de vechiul `GIT-04`, dar nerulată nicăieri (constatat la R2) | Nu | De făcut |
| R10 | `AnalysisMode` `Recommended` în `Directory.Build.props` (`NET-13`, DR6): regulile de denumire și de jurnalizare care contrazic convențiile proiectului se dezactivează în `.editorconfig`, cu motiv; restul avertismentelor se repară | Nu | Făcut, 15.12.2026: din 2.270 de avertismente, 13 reguli dezactivate cu motiv (denumiri, jurnalizare, micro-optimizări; în teste și cultura și `Dispose`), 35 de locuri reparate (`CancellationToken` în pipeline, cultura invariantă, opțiuni JSON refolosite), 3 suprimări locale cu justificare |
| R11 | Prettier în `src/Web/erp-web` (`UI-01`, DR7): configurare, script, verificare în `ci-web.yml` și în pre-commit | Nu | Făcut, 15.12.2026: 517 fișiere reformatate într-un commit mecanic, trecut în `.git-blame-ignore-revs` |

## 4. Rămase de făcut

- R9 (tabelul de mai sus). De confirmat la R9: pachetele NuGet par acoperite deja de auditul de la restaurare (avertismentele `NU190x` devin erori prin `TreatWarningsAsErrors`); `npm ci --no-audit` din `ci-web.yml` sare auditul npm.
- `NET-13` cere și „analizoare .NET la nivel recomandat”, dar `Directory.Build.props` nu setează `AnalysisMode`: de hotărât (Aurelian) dacă se activează `Recommended`, cu avertismentele pe care le scoate, sau se schimbă textul regulii.
- `SP-25` (validată, șablonul de procedură actualizat): inventarul procedurilor pe tabele pe firmă fără `@CompanyId` (331 de proceduri nu îl au; multe sunt pe nomenclatoare comune) și exemplul C# din `BACKEND_NET.md` 5, care nu trimite încă firma la store.
- `NET-25`: de verificat câmpurile `amount: number` din `src/Web/erp-web/src/api/schema.d.ts` (sume ca număr JSON sau alt fel de valoare).
