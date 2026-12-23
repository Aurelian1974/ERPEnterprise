# Bune practici · Severitățile constatărilor de revizuire

Parte din [Bune practici](../BUNE_PRACTICI.md). Folosit de [revizuire](CodeReview.md) și de [raport](ReviewReport.md). Stare: cele trei trepte și regula verdictului sunt cerute de Aurelian (15.12.2026); încadrările de mai jos, propuse de Claude, au fost confirmate de [proba cu defecte plantate](../RAPORT-PROBA-REVIZUIRE.md) din 15.12.2026 (pasul T10, decizia DS26).

| Severitate | Când | Efect |
| --- | --- | --- |
| `BLOCANT` | Verificările nu trec. Schimbarea poate pierde sau strica date, calculează greșit bani, rupe izolarea pe firmă, expune un secret sau o dată personală, modifică o migrare livrată (`MIG-02`) ori încalcă o invariantă din `AGENTS.md`. | `RESPINS` |
| `MAJOR` | Încălcarea unei reguli obligatorii (**O**) fără excepție marcată. Un criteriu de acceptare neîndeplinit. O schimbare în afara scopului cerinței, în afară de defectul mic corectat pe loc (mai jos). Comportament schimbat fără test (`TST-01`, `TST-03`). Un test adăugat de pas care nu probează criteriul lui. | `RESPINS` |
| `MINOR` | Încălcarea unei reguli recomandate (**R**). O excepție corect marcată, listată informativ. Un defect într-un test adăugat de pas, dacă testul încă probează criteriul (de exemplu o așteptare instabilă). Claritate, denumiri, comentarii. | Nu schimbă verdictul |

- O constatare care se potrivește la două trepte o ia pe cea mai gravă.
- Un defect demonstrat fără regulă corespunzătoare se încadrează după efect, nu după lipsa regulii; dacă revine, se propune o regulă nouă (prin revizuire, nu de către agentul de revizuire).
- Codul existent, neatins de pas, nu produce constatări, chiar dacă încalcă o regulă: se notează separat, la „În afara pasului”. Ajunge punct în „Rămase de făcut” numai dacă e defect real, după regula „Ce se gaseste pe langa un pas” din `AGENTS.md`.
- **Defectul mic corectat pe loc** nu e constatare dacă îndeplinește toate condițiile: defectul se poate demonstra din codul vechi, fișierul era deja modificat de pas pentru cerința lui, corecția are test care pică fără ea și nu schimbă o regulă de business. Dacă lipsește una, e schimbare în afara scopului (`MAJOR`). Ce e numit la „În afara scopului” în cerință rămâne interzis.
