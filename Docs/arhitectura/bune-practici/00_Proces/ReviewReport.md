# Bune practici · Raportul de revizuire

Parte din [Bune practici](../BUNE_PRACTICI.md). Forma textului pe care îl întoarce [agentul de revizuire](CodeReview.md); se salvează ca `artifacts/review/<pas>/review.md`. Stare: forma e cerută de Aurelian (15.12.2026); secțiunile „Constatările rundei 1”, „Dovedite după push” și „Note pentru apelant” au fost adăugate după [proba cu defecte plantate](../RAPORT-PROBA-REVIZUIRE.md) (decizia DS26).

```text
Verdict: APROBAT | RESPINS
Runda: 1 | 2
Pas: <identificator>

## Constatări
- [BLOCANT] <fișier>:<linie> — <ID regulă sau „defect”> — <ce e greșit> (<R-SQL-nr, R-CS-nr sau R-UI-nr, dacă vine de la un specialist>) — <corecție propusă>
- [MAJOR]   ...
- [MINOR]   ...

## Constatările rundei 1
- <constatarea, pe scurt> — rezolvat | nerezolvat — <fișier>:<linie>

## Excepții acceptate
- <fișier>:<linie> — <ID regulă> — <motivul scris în cod>

## Dovedite după push
- <criteriul de acceptare> — <testul de integrare care îl acoperă>

## În afara pasului
- defect — <fișier>:<linie> — <exemplul concret în care apare>
- observație — <orice altceva; cel mult 5 rânduri>

## Note pentru apelant
- neverificat — <ce nu s-a putut verifica din citire> — <ce ar lămuri-o sau ce trebuie urmărit la rulare>
- respins — <constatarea specialistului, cu identificatorul ei> — <demonstrația>
```

- `Verdict: RESPINS` dacă există cel puțin o constatare `BLOCANT` sau `MAJOR` ([severități](ReviewSeverity.md)).
- Fără constatări, secțiunea spune „Nicio constatare.”; secțiunile goale se păstrează, cu „Niciuna.”. „Constatările rundei 1” apare numai în runda 2, iar „Note pentru apelant” numai când are conținut; alte secțiuni nu se adaugă.
- „Dovedite după push” numește criteriile care cer test de integrare: testul a fost citit, nu rulat ([revizuire](CodeReview.md), secțiunea 4). Un test care ar trece și fără schimbarea verificată nu se trece aici; e constatare.
- „În afara pasului” privește codul neatins de pas și nu schimbă verdictul. Numai rândurile „defect” (sumă greșită, date pierdute sau văzute de cine nu trebuie, eroare pentru utilizator) devin puncte în „Rămase de făcut”.
- Notele pentru apelant nu sunt constatări și nu schimbă verdictul; ce e defect sau regulă încălcată stă la „Constatări”. Un defect demonstrat nu se coboară la note.
- Apelantul scrie rezultatul fiecărei note „neverificat” înainte de commit sau, dacă cere test de integrare, imediat după push.
- Fiecare constatare are fișier și linie din `diff.patch`, identificatorul regulii (`SP-25`) sau cuvântul „defect” urmat de demonstrație, și o corecție propusă. Raportul nu conține cod rescris.
- O omisiune (apelant neactualizat, migrare sau test absent) se raportează la linia din diff care o face necesară, cu numele fișierului în care lipsește schimbarea.
- Excepție de la linie: constatarea despre pachetul de revizuire (fișier lipsă, `verificari.log` fără `REZULTAT: TRECUT`, raport de specialist lipsă sau incomplet) numește fișierul din pachet, fără linie.
- Prefixul `R-` deosebește constatările specialiștilor de identificatorii regulilor. O problemă găsită de doi specialiști apare o singură dată, cu ambii identificatori.
- În runda 2 se verifică întâi constatările rundei 1, fiecare cu starea ei în secțiunea proprie, apoi schimbările făcute pentru ele; „Constatări” cuprinde numai ce e încă deschis sau nou. „Rezolvat” cere dovada în cod, la linia indicată.
