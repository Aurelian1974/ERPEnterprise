# Bune practici · Raportul de revizuire

Parte din [Bune practici](../BUNE_PRACTICI.md). Forma textului pe care îl întoarce [agentul de revizuire](CodeReview.md); se salvează ca `artifacts/review/<pas>/review.md`. Stare: forma e cerută de Aurelian (15.12.2026); secțiunile „Constatările rundei 1”, „Dovedite după push” și „Note pentru apelant” au fost adăugate după [proba cu defecte plantate](../RAPORT-PROBA-REVIZUIRE.md) (decizia DS26).

```text
Verdict: APROBAT | RESPINS
Runda: 1 | 2
Pas: <identificator>

## Constatări
- [BLOCANT] <fișier>:<linie> — <ID regulă sau „defect”> — <ce e greșit> — <corecție propusă>
- [MAJOR]   ...
- [MINOR]   ...

## Constatările rundei 1
- <constatarea, pe scurt> — rezolvat | nerezolvat — <fișier>:<linie>

## Excepții acceptate
- <fișier>:<linie> — <ID regulă> — <motivul scris în cod>

## Dovedite după push
- <criteriul de acceptare> — <testul de integrare care îl acoperă>

## În afara pasului
- <ce s-a observat în cod neatins de pas; nu schimbă verdictul>

## Note pentru apelant
- <ce nu s-a putut verifica din citire; ce trebuie urmărit la rulare>
```

- `Verdict: RESPINS` dacă există cel puțin o constatare `BLOCANT` sau `MAJOR` ([severități](ReviewSeverity.md)).
- Fără constatări, secțiunea spune „Nicio constatare.”; secțiunile goale se păstrează, cu „Niciuna.”. „Constatările rundei 1” apare numai în runda 2, iar „Note pentru apelant” numai când are conținut; alte secțiuni nu se adaugă.
- „Dovedite după push” numește criteriile care cer test de integrare: testul a fost citit, nu rulat ([revizuire](CodeReview.md), secțiunea 4).
- Notele pentru apelant nu sunt constatări și nu schimbă verdictul; ce e defect sau regulă încălcată stă la „Constatări”.
- Fiecare constatare are fișier și linie din `diff.patch`, identificatorul regulii (`SP-25`) sau cuvântul „defect” urmat de demonstrație, și o corecție propusă. Raportul nu conține cod rescris.
- În runda 2 se verifică întâi constatările rundei 1, fiecare cu starea ei în secțiunea proprie, apoi schimbările făcute pentru ele; „Constatări” cuprinde numai ce e încă deschis sau nou.
