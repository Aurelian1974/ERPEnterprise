# Fisierele sesiunii autonome

Forma fisierelor din `.claude/work/`, pentru [erp-autonomous](SKILL.md). La o sesiune noua, cele vechi se muta in `arhiva-<data>`.

## PLAN.md

Obiectivul, limita ceruta, commitul de pornire, raspunsurile primite inainte de pornire, apoi:

| Pas | Continut | Criterii | Verificare | Depinde de |
| --- | --- | --- | --- | --- |

## PROGRESS.md

Numai tabelul, un rand pe pas, actualizat pe loc; detaliile stau in commit si in `artifacts/review/<pas>`.

| Pas | Stare (`IN LUCRU`, `FACUT`, `BLOCAT`) | Commit | Revizuire (verdict, runda) | Integrare SQL | Motivul blocajului sau punctul nou |
| --- | --- | --- | --- | --- | --- |

## DECISIONS.md

O intrare pe decizie: pasul, contextul, variantele, alegerea, motivul si `de confirmat: da/nu`.

## Retragerea unui pas

Cand integrarea pica a doua oara din aceeasi cauza, iar pasul nu are migrare:

1. `git branch blocat/<pas>`: pastreaza local codul si reparatiile lui.
2. `git revert --no-edit` pe commiturile pasului (cod, reparatii, documentatie), de la cel mai nou; fara `reset`. O retragere curata nu trece prin revizuire; cu conflicte rezolvate de mana, trece.
3. In „Ramase de facut”, `PROGRESS.md` si `REPORT.md`: pasul e `BLOCAT`, cu cauza, ce s-a incercat, ramura si decizia ceruta.
4. `./build/eod.ps1 -Message "..."`: compara cu ultimul commit verificat si, daca difera ceva din ce ating testele SQL, ruleaza integrarea inainte de push. Daca livrarea trece, continui cu pasii care nu depind de el; cei dependenti devin `BLOCAT`, fara sa conteze la „doi pasi la rand”. Daca pica, sesiunea se opreste.

Cu migrare nu se retrage: scriptul e deja aplicat pe baza de dezvoltare (`MIG-02`), deci sesiunea se opreste cu raport.

## REPORT.md

Rescris la fiecare livrare, ca sesiunea sa poata fi oprita oricand. Ordinea:

1. **De confirmat de Aurelian**: toate deciziile cu `de confirmat: da`, numerotate, fiecare cu alegerea facuta si efectul ei; apoi blocajele, cu decizia ceruta.
2. Livrarea: pas, commit, runda, integrare.
3. Scripturile SQL in ordine si riscurile la actualizarea clientilor.
4. Verificarile rulate, cu rezultatul; ce nu s-a putut verifica.
5. Observatii (cel mult 5 randuri pe pas) si pasii urmatori.
