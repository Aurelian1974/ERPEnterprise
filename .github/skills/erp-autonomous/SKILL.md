---
name: erp-autonomous
description: 'Lucru autonom pe mai multi pasi, fara intrebari in timpul sesiunii („lucreaza autonom de la pasul 1 la 10”): recunoastere, plan, pasi livrati separat, blocaje si raport final; nu pentru un task cu un singur pas.'
---
# Lucru autonom

## Intrare si cadru

Cererea da obiectivul si criteriile de acceptare. Aplica [AGENTS.md](../../../AGENTS.md); fiecare pas urmeaza skill-ul potrivit ([erp-vertical-slice](../erp-vertical-slice/SKILL.md), [erp-module-spec](../erp-module-spec/SKILL.md), [erp-installer](../erp-installer/SKILL.md)); aici e doar cadrul sesiunii.

Fisierele sesiunii, in `.claude/work/` (ignorat de Git, fara secrete): `PLAN.md`, `PROGRESS.md` (pas, `FACUT`/`BLOCAT`, commit, integrarea SQL, ce a ramas), `DECISIONS.md` (context, variante, alegere, motiv, de revazut). La reluare citeste-le si `git log`. La fiecare pas verifica si actualizeaza lista „Ramase de facut” a partii (regula din `AGENTS.md`, Lucru si verificare).

## Faza 0 - recunoastere

1. `git pull --ff-only origin main`. Lucrul necomis al utilizatorului ramane neatins. Noteaza commitul de pornire in `PROGRESS.md` (punct de revenire; fara tag, `GIT-06`).
2. Referinta: `artifacts/test-sql/integrare.json`; daca e `failed`, repararea e primul pas. `dotnet build Erp.slnx -c Release` trebuie sa treaca (avertismentele sunt erori).
3. Citeste sectiunile atinse din specificatie si codul similar; schema SQL din scripturile `Database/` ale modulului, nu din C#.

## Faza 1 - plan

Pasi mici, livrabili si verificabili independent: fisiere, obiecte SQL, criterii, verificare, dependente, riscuri. Ordinea: schema, store, handler, API, UI, documentatie; testele intra in pasul codului lor. Nu ceri aprobare: incepi executia.

## Faza 2 - fiecare pas

1. Implementeaza minimul necesar.
2. Verificarea tintita: build Release, testele proiectelor atinse; la `.sql` si `./build/check-sql-scripts.ps1`; la UI `npm run lint`, `npm run typecheck`, `npm test`. SQL-ul se valideaza prin integrarea pe SQL Server real.
3. Livrare: `./build/eod.ps1 -Message "<Modul>: ..."` (`GIT-02`), cu `-WaitSql` cand pasul atinge SQL sau store-uri; migrarea intra in commitul codului care depinde de ea.
4. Asteapta integrarea (`integrare.json` diferit de `running`) fara alte compilari sau teste; la `failed` repari intai. Actualizeaza `PROGRESS.md`.

Dupa 3 abordari esuate: notezi incercarile, pasul devine `BLOCAT`, pui deoparte modificarile lui (`git stash`) si treci la pasul independent urmator. Cod rosu nu se livreaza.

## Decizii si blocaje

Deciziile tehnice permise de reguli le iei si le notezi; cele de arhitectura intra in `Docs` ca propuneri, nu validate. Pasul devine `BLOCAT` (continui cu pasii independenti) la: contradictie Docs-cod sau regula fiscala/comerciala nespecificata; schimbarea unui comportament existent in afara obiectivului; abatere de la o regula `O`; legislatie fara sursa oficiala verificata; pachet cu licenta comerciala/necunoscuta sau versiune fixata schimbata.

Sesiunea se opreste, cu motivul in `PROGRESS.md`, daca ar cere: un server real sau de productie (`-Server valeria`, `eod.ps1 -SqlTests`, instalare/IIS/servicii); secrete, chei, siruri de conexiune sau licente; stergerea fisierelor necreate in sesiune; editarea unei migrari livrate (`MIG-02`); `push --force`, rescrierea istoricului, `--no-verify`, kit sau tag necerut.

## Final si raport

Gata cand: criterii indeplinite sau `BLOCAT` cu motiv, pasi livrati, ultima integrare `passed`, working tree curat, documentatia si fisierele sesiunii la zi. Kitul se face numai daca cererea il numeste: o data, la final, cu `-Kit`.

`.claude/work/REPORT.md`, concis si in chat: livrarea (commituri pe pasi), scripturile SQL in ordine, testele si comenzile rulate cu rezultatul, blocajele cu decizia ceruta, riscurile la actualizarea clientilor, pasii urmatori.
