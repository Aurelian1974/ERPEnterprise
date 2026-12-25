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

## REPORT.md

Rescris la fiecare livrare, ca sesiunea sa poata fi oprita oricand. Ordinea:

1. **De confirmat de Aurelian**: toate deciziile cu `de confirmat: da`, numerotate, fiecare cu alegerea facuta si efectul ei; apoi blocajele, cu decizia ceruta.
2. Livrarea: pas, commit, runda, integrare.
3. Scripturile SQL in ordine si riscurile la actualizarea clientilor.
4. Verificarile rulate, cu rezultatul; ce nu s-a putut verifica.
5. Observatii (cel mult 5 randuri pe pas) si pasii urmatori.
