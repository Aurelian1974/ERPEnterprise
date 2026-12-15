# Bune practici · Raportul de revizuire

Parte din [Bune practici](../BUNE_PRACTICI.md). Forma textului pe care îl întoarce [agentul de revizuire](CodeReview.md); se salvează ca `artifacts/review/<pas>/review.md`. Stare: forma e cerută de Aurelian (15.12.2026).

```text
Verdict: APROBAT | RESPINS
Runda: 1 | 2
Pas: <identificator>

## Constatări
- [BLOCANT] <fișier>:<linie> — <ID regulă sau „defect”> — <ce e greșit> — <corecție propusă>
- [MAJOR]   ...
- [MINOR]   ...

## Excepții acceptate
- <fișier>:<linie> — <ID regulă> — <motivul scris în cod>

## În afara pasului
- <ce s-a observat în cod neatins de pas; nu schimbă verdictul>
```

- `Verdict: RESPINS` dacă există cel puțin o constatare `BLOCANT` sau `MAJOR` ([severități](ReviewSeverity.md)).
- Fără constatări, secțiunea spune „Nicio constatare.”; secțiunile goale se păstrează, cu „Niciuna.”.
- Fiecare constatare are fișier și linie din `diff.patch`, identificatorul regulii (`SP-25`) sau cuvântul „defect” urmat de demonstrație, și o corecție propusă. Raportul nu conține cod rescris.
- În runda 2 se verifică întâi constatările rundei 1, apoi schimbările făcute pentru ele.
