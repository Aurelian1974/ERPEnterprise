# Bune practici · Severitățile constatărilor de revizuire

Parte din [Bune practici](../BUNE_PRACTICI.md). Folosit de [revizuire](CodeReview.md) și de [raport](ReviewReport.md). Stare: cele trei trepte și regula verdictului sunt cerute de Aurelian (15.12.2026); încadrările de mai jos sunt propuse de Claude și se ajustează după proba cu defecte plantate (pasul T10).

| Severitate | Când | Efect |
| --- | --- | --- |
| `BLOCANT` | Verificările nu trec. Schimbarea poate pierde sau strica date, calculează greșit bani, rupe izolarea pe firmă, expune un secret sau o dată personală, modifică o migrare livrată (`MIG-02`) ori încalcă o invariantă din `AGENTS.md`. | `RESPINS` |
| `MAJOR` | Încălcarea unei reguli obligatorii (**O**) fără excepție marcată. Un criteriu de acceptare neîndeplinit. O schimbare în afara scopului cerinței. Comportament schimbat fără test (`TST-01`, `TST-03`). | `RESPINS` |
| `MINOR` | Încălcarea unei reguli recomandate (**R**). O excepție corect marcată, listată informativ. Claritate, denumiri, comentarii. | Nu schimbă verdictul |

- O constatare care se potrivește la două trepte o ia pe cea mai gravă.
- Un defect demonstrat fără regulă corespunzătoare se încadrează după efect, nu după lipsa regulii; dacă revine, se propune o regulă nouă (prin revizuire, nu de către agentul de revizuire).
- Codul existent, neatins de pas, nu produce constatări, chiar dacă încalcă o regulă: se notează separat, ca punct pentru „Rămase de făcut”.
