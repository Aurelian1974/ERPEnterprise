---
name: erp-review
description: 'Revizuirea unui pas cu cod inainte de commit, pe specialisti: SQL, C# si UI in paralel, apoi code-reviewer, cu un singur raport si verdict; dupa prepare-review.ps1, nu pentru pasi numai de documentatie.'
---
# Revizuirea pe specialisti

Procedura e [CodeReview.md](../../../Docs/arhitectura/bune-practici/00_Proces/CodeReview.md); aici e numai ordinea pasilor. Nimeni nu scrie cod in revizuire.

## 1. Pachetul

`./build/prepare-review.ps1 -Pas <id>` scrie `cerinta.md`, `diff.patch` si `verificari.log` in `artifacts/review/<pas>/`. Daca jurnalul nu se termina cu `REZULTAT: TRECUT`, repara inainte de revizuire.

## 2. Alegerea specialistilor, dupa caile din `diff.patch`

| Specialist | Fisiere | Lista |
| --- | --- | --- |
| `review-sql` | orice `*.sql`; SQL-ul din C# (comenzi Dapper, nume de proceduri, parametri, TVP) din `src/**/Erp.*.Infrastructure/**/*.cs` | [sql.md](sql.md) |
| `review-csharp` | `src/**/*.cs` si `*.csproj` din afara `src/Web`, inclusiv testele | [csharp.md](csharp.md) |
| `review-ui` | `src/Web/erp-web/**` | [ui.md](ui.md) |

Un strat fara fisiere in diff nu primeste specialist. Scripturile, configurarile, documentatia si `build/**` raman la `code-reviewer`.

## 3. Pornirea

- Claude Code: toti specialistii alesi pornesc intr-un singur mesaj, ca sa ruleze in paralel, cu textul `Pas: <id>. Runda: <n>. Pachetul este in artifacts/review/<id>.`
- Copilot: aceiasi agenti (`.github/agents/review-*.agent.md`), ca subagenti; fara subagenti, pe rand, fiecare intr-o conversatie noua cu agentul lui.

## 4. Salvarea

Fiecare raspuns se salveaza **neschimbat** ca `artifacts/review/<id>/review-<domeniu>.md` (`sql`, `csharp`, `ui`). Agentul principal nu filtreaza, nu reformuleaza si nu decide ce constatari conteaza.

## 5. Verdictul

Ruleaza ultimul `code-reviewer` (Copilot: `erp-reviewer`), cu `Pas: <id>. Runda: <n>. Pachetul este in artifacts/review/<id> (cerinta.md, diff.patch, verificari.log, review-*.md[, review.md cu runda 1]).` El verifica fiecare constatare a specialistilor, o preia sau o respinge cu demonstratie, aplica regulile numai fisierelor fara specialist si intoarce raportul unic ([ReviewReport.md](../../../Docs/arhitectura/bune-practici/00_Proces/ReviewReport.md)), salvat ca `review.md`.

## 6. Runda 2

Dupa corectii: `prepare-review.ps1` din nou, apoi repornesc numai specialistii cu constatari inca deschise sau ale caror fisiere s-au schimbat dupa runda 1; ceilalti isi pastreaza fisierul. Apoi `code-reviewer`. Doua runde `RESPINS` opresc pasul si ajung la Aurelian.

## 7. Dupa verdict

Verdictul si runda intra in mesajul de commit (`Revizuire: APROBAT, runda 1`), pentru ca folderul pasului nu intra in Git (DS11).
