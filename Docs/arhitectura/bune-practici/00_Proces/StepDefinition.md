# Bune practici · Cerința unui pas

Parte din [Bune practici](../BUNE_PRACTICI.md). Se citește înainte de a începe un pas de lucru cu cod. Stare: propusă de Aurelian pe 15.12.2026 (forma), aplicată de la pasul T9 din [planul restructurării](../PLAN-STANDARDE.md), când există agentul de revizuire.

## 1. De ce

[Revizuirea](CodeReview.md) compară schimbarea cu o cerință scrisă dinainte, nu cu ce spune autorul că a vrut să facă. Fără cerință, „nimic în plus” nu se poate verifica.

## 2. Forma

```text
# Pas <identificator> — <titlu>
Ce se face: <2–5 propoziții>
Criterii de acceptare:
  - <verificabil: un test, o comandă, un comportament observabil>
În afara scopului:
  - <ce NU se atinge>
Fișiere/zone vizate: <orientativ>
```

## 3. Reguli

- Cerința se scrie înaintea codului și nu se rescrie după, ca să se potrivească cu ce a ieșit. Dacă lucrul arată că cerința era greșită, se corectează cerința și se spune în raportul pasului.
- Criteriile sunt verificabile. Unde pasul atinge un criteriu dintr-un document de modul, îl numește (`02.01-A2`, `TST-01`).
- „În afara scopului” numește ce ar fi tentant de atins: refactorizări, fișiere vecine, alte module.
- Identificatorul e cel din tabelul de pași al părții (`T3`, `N5.4`, `A7.3`); rândul din tabel e forma scurtă, cerința îl detaliază.
- Cerința stă în `artifacts/review/<pas>/cerinta.md`, lângă diff, jurnalul verificărilor și raport; folderul nu intră în Git (decizia DS11). În lucrul autonom, pașii sunt cei din `.claude/work/PLAN.md` ([erp-autonomous](../../../../.github/skills/erp-autonomous/SKILL.md)).
- Un pas numai de documentație nu are nevoie de cerință separată: rândul din tabelul de pași ajunge.
