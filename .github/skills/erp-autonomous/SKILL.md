---
name: erp-autonomous
description: 'Lucru autonom pe mai multi pasi, fara intrebari in timpul sesiunii („lucreaza autonom de la pasul 1 la 10”): recunoastere, plan, pasi livrati separat, blocaje si raport final; nu pentru un task cu un singur pas.'
---
# Lucru autonom

Cererea da obiectivul, criteriile, eventual limita (pasi sau ora). Aplica [AGENTS.md](../../../AGENTS.md); fiecare pas urmeaza skill-ul potrivit ([erp-vertical-slice](../erp-vertical-slice/SKILL.md), [erp-module-spec](../erp-module-spec/SKILL.md), [erp-installer](../erp-installer/SKILL.md)). Fisierele sesiunii stau in `.claude/work/` (ignorat de Git, fara secrete), in forma din [sesiune.md](sesiune.md). La reluare citeste-le, cu `git log`.

## 0. Recunoastere

1. `git pull --ff-only origin main`; lucrul necomis al utilizatorului ramane.
2. `artifacts/test-sql/integrare.json`: daca e `failed`, repararea e primul pas. `dotnet build Erp.slnx -c Release` trece.
3. Citeste sectiunile atinse din specificatie, codul similar si schema SQL din `Database/`.

## 1. Plan si intrebari

Pasi mici, livrabili independent: criterii, verificare, dependente, riscuri. Ordinea: schema, store, handler, API, UI, documentatie; testele, cu codul lor.

Un singur mesaj: planul pe scurt si deciziile de business previzibile, cu recomandari; asteapta raspunsul. Fara el numai la cererea de pornire directa sau fara intrebari. Apoi nu mai intrebi.

## 2. Fiecare pas

1. La cod, cerinta inainte (`./build/prepare-review.ps1 -Pas <id> -Init`); implementeaza minimul.
2. Tiparul gresit se cauta in tot codul: in modul se repara, restul devine un singur punct, cu lista.
3. Verificari ieftine intai: criteriu -> test (pica testul fara schimbare?); testele claselor atinse, inclusiv SQL; `npm run api` la contract schimbat; E2E la flux schimbat (`TST-08`).
4. [Revizuire](../../../Docs/arhitectura/bune-practici/00_Proces/CodeReview.md): `./build/prepare-review.ps1 -Pas <id>`, fara `-TesteSql`, apoi [erp-review](../erp-review/SKILL.md). Fara `APROBAT` nu livrezi; doua `RESPINS` = `BLOCAT`. La documente: `./build/check-docs.ps1`.
5. Commit local (`GIT-02`, cu verdictul si runda), apoi `./build/eod.ps1 -Message "<rezumat>"`; `-WaitSql` numai la migrari riscante.
6. Cat ruleaza integrarea, citesti si scrii cerinta pasului urmator, fara compilari, teste sau editari in `src` si `build`. La `failed` repari intai; la a doua picare din aceeasi cauza retragi pasul ([sesiune.md](sesiune.md), „Retragerea”) si continui cu pasii care nu depind de el.
7. Actualizeaza fisierele sesiunii si „Ramase de facut”. Punctul se inchide complet: punct nou numai la defect real; restul in raport, maximum 5 randuri.

Dupa 3 abordari esuate: pasul e `BLOCAT`, modificarile lui in `git stash`, continui cu urmatorul independent.

## 3. Blocaje si oprire

Deciziile tehnice le iei si le notezi; cele de arhitectura intra in `Docs` ca propuneri. `BLOCAT`: contradictie Docs-cod; regula fiscala/comerciala nespecificata; comportament schimbat in afara obiectivului; abatere de la o regula `O`; legislatie fara sursa oficiala; pachet cu licenta comerciala/necunoscuta sau versiune fixata schimbata.

Sesiunea se opreste, cu raport, la: limita ceruta (pasul inceput se termina); doi pasi `BLOCAT` la rand; integrarea picata si dupa retragere; pas de retras cu migrare; nevoia de server real (`-Server valeria`, `-SqlTests`, instalare/IIS/servicii), secrete, chei, siruri de conexiune sau licente, stergerea fisierelor necreate in sesiune, editarea unei migrari livrate (`MIG-02`), `push --force`, rescrierea istoricului, `--no-verify`, kit sau tag necerut.

## 4. Final

Gata cand: criterii indeplinite sau `BLOCAT` cu motiv, ultima integrare `passed`, working tree curat, documentele la zi. Kit numai cerut, cu `-Kit`. `REPORT.md`, concis, si in chat.
