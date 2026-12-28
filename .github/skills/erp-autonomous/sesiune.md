# Fisierele sesiunii autonome

Forma fisierelor din `.claude/work/` (ignorat de Git, fara secrete), pentru [erp-autonomous](SKILL.md). La o sesiune noua, cele vechi se muta in `arhiva-<data>`.

## PLAN.md

Obiectivul, limita ceruta, commitul de pornire, raspunsurile primite inainte de pornire, apoi:

| Pas | Continut | Criterii | Verificare | Depinde de |
| --- | --- | --- | --- | --- |

## PROGRESS.md

Numai tabelul, un rand pe pas, actualizat pe loc dupa fiecare livrare; detaliile stau in commit si in `artifacts/review/<pas>`. Dupa verdict fisierele pasului nu se mai schimba: ce gaseste revizuirea in afara lui se noteaza aici si intra in „Ramase de facut” cu livrarea pasului urmator.

| Pas | Stare (`IN LUCRU`, `FACUT`, `BLOCAT`) | Commit | Revizuire (verdict, runda) | Integrare SQL | Motivul blocajului sau punctul nou |
| --- | --- | --- | --- | --- | --- |

## DECISIONS.md

O intrare pe decizie: pasul, contextul, variantele, alegerea, motivul si `de confirmat: da/nu`.

## Punerea deoparte a unui pas `BLOCAT`

Push-ul vine dupa integrare, deci pe GitHub nu a ajuns nimic din pas.

1. Modificarile necomise: `git stash push -u -m blocat/<pas>`. Fara `-u`, fisierele noi raman pe loc si intra in pasul urmator.
2. Commiturile locale (pasul si reparatiile lui): `git branch blocat/<pas>`, apoi `git reset --keep origin/main`. `--keep` refuza daca ar atinge lucru necomis; `--hard` nu se foloseste. Migrarea pleaca odata cu ele: nu e inca livrata (`MIG-02`), iar baza de dezvoltare, daca o primise, se reconstruieste singura la pornirea Host-ului.
3. In `PROGRESS.md` si `REPORT.md`: cauza, ce s-a incercat, decizia ceruta si ramura sau stash-ul. Se reia cu `git cherry-pick main..blocat/<pas>`, respectiv cu `git stash pop` pe intrarea cu numele pasului. In „Ramase de facut” intra cu livrarea pasului urmator.
4. Pasii care depind de el devin `BLOCAT`. La „doi pasi la rand” se numara numai blocajele tehnice: 3 abordari esuate, doua runde care au cerut corectii sau livrarea picata de doua ori din aceeasi cauza.

O picare de mediu (Docker, disc, retea) nu e a pasului: commitul ramane local, iar sesiunea se opreste cu raport.

## REPORT.md

Rescris la fiecare livrare, ca sesiunea sa poata fi oprita oricand. Ordinea:

1. **De confirmat de Aurelian**: toate deciziile cu `de confirmat: da`, numerotate, fiecare cu alegerea facuta si efectul ei; apoi blocajele, cu decizia ceruta.
2. Livrarea: pas, commit, runda, integrare.
3. Scripturile SQL in ordine si riscurile la actualizarea clientilor.
4. Verificarile rulate, cu rezultatul; ce nu s-a putut verifica.
5. Observatii (cel mult 5 randuri pe pas) si pasii urmatori.
