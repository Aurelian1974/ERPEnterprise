---
name: erp-review
description: 'Revizuirea unui pas cu cod inainte de commit, pe specialisti: SQL, C# si UI in paralel, apoi code-reviewer, cu un singur raport si verdict; dupa prepare-review.ps1, nu pentru pasi numai de documentatie.'
---
# Revizuirea pe specialisti

Procedura e [CodeReview.md](../../../Docs/arhitectura/bune-practici/00_Proces/CodeReview.md); aici e numai ordinea pasilor. Nimeni nu scrie cod in revizuire.

## 1. Pachetul

`./build/prepare-review.ps1 -Pas <id>` scrie `diff.patch` si `verificari.log` langa `cerinta.md` (scrisa inaintea codului, `-Init`), in `artifacts/review/<pas>/`; `-TesteSql <proiecte>` adauga integrarea SQL. Daca jurnalul nu se termina cu `REZULTAT: TRECUT`, repara inainte de revizuire.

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

Fiecare raspuns se salveaza **neschimbat** ca `artifacts/review/<id>/review-<domeniu>.md` (`sql`, `csharp`, `ui`). Agentul principal nu filtreaza, nu reformuleaza si nu decide ce constatari conteaza. `code-reviewer` porneste dupa salvarea tuturor rapoartelor, in fiecare runda. Constatarile nu se repara inaintea verdictului, ca `code-reviewer` sa le adune pe toate intr-o singura runda; daca totusi se corecteaza ceva, runda se incheie acolo si urmeaza una noua (sectiunea 6), cu toti specialistii.

## 5. Verdictul

Ruleaza ultimul `code-reviewer` (Copilot: `erp-reviewer`), cu `Pas: <id>. Runda: <n>. Pachetul este in artifacts/review/<id> (cerinta.md, diff.patch, verificari.log, review-*.md[, rapoartele cu sufixul -runda<n-1>]).` El urmeaza [verdict.md](verdict.md) si intoarce raportul unic ([ReviewReport.md](../../../Docs/arhitectura/bune-practici/00_Proces/ReviewReport.md)), salvat ca `review.md`.

## 6. Runda urmatoare

Dupa corectii, facute la verdict sau inaintea lui: `./build/prepare-review.ps1 -Pas <id> -Runda <n>`, care pastreaza runda dinainte cu sufixul `-runda<n-1>` si rescrie `diff.patch` si `verificari.log`. Agentii citesc rapoartele rundei dinainte din fisierele cu sufix. Repornesc specialistii tuturor straturilor atinse de noul diff, nu numai cel care a gasit problema, apoi `code-reviewer`. Doua runde care au cerut corectii opresc pasul si ajung la Aurelian, cu rapoartele ambelor runde.

## 7. Dupa verdict

- Fiecare nota „neverificat” din `review.md` primeste un rezultat scris: inainte de commit sau, la test de integrare, dupa push.
- `APROBAT` e valabil numai pentru fisierele din `diff.patch`. Inainte de commit, `./build/prepare-review.ps1 -Pas <id> -Verifica` iese cu 0.
- Verdictul si runda intra in mesajul de commit (`Revizuire: APROBAT, runda 1`), pentru ca folderul pasului nu intra in Git (DS11).
- Schimbarea agentilor de revizuire sau a acestui skill cere repetarea probei cu defecte plantate (`CodeReview.md`, sectiunea 1).
