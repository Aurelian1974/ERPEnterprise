# Bune practici · Excepții de la reguli

Parte din [Bune practici](../BUNE_PRACTICI.md). Cum se marchează o abatere de la o regulă obligatorie (**O**), ca [revizuirea](CodeReview.md) să o poată accepta. O regulă recomandată (**R**) se poate ignora cu motiv bun, fără marcaj ([cum se aplică](../BUNE_PRACTICI.md#cum-se-aplică)).

## 1. Forme

| Unde | Forma | Exemplu |
| --- | --- | --- |
| În cod (SQL, C#, TypeScript), pe obiectul sau linia care se abate | Comentariu `<ID>, exceptie: <motiv>` (decizia DS9: forma folosită deja la `SP-25`, generalizată) | `-- SP-25, exceptie: lucrator de sistem, prelucreaza randurile tuturor firmelor` |
| O regulă de analiză .NET, pentru toată soluția | Dezactivare în `.editorconfig`, cu motivul scris lângă ea (`NET-13`) | Regulile dezactivate la pasul R10 |
| O regulă de analiză .NET, într-un singur loc | `[SuppressMessage(…, Justification = "…")]` (`NET-13`) | |
| Schema sau contractele unui modul | Rând în documentul modulului, secțiunea 7 sau 6: „Abatere de la `SQL-xx`: ce, de ce, până când” (sau „Permanentă”) | Nucleu, Finanțe C1–C5 |

## 2. Reguli

- Motivul e concret: spune ce face codul și de ce regula nu se potrivește aici. „Nu e nevoie” sau „temporar” nu sunt motive.
- Excepția stă lângă codul care se abate, nu într-un document separat sau în mesajul de commit.
- Agentul de revizuire acceptă o excepție cu motiv concret și o listează în raport la „Excepții acceptate”; una fără motiv sau cu motiv care nu se potrivește codului e constatare `MAJOR`.
- O excepție care se repetă în multe locuri pentru același motiv arată că regula trebuie precizată; se propune la revizuirea regulilor.
- Regăsire: `Select-String -Path src -Recurse -Include *.sql,*.cs,*.ts,*.tsx -Pattern ', exceptie:'`.

## 3. Starea de azi (15.12.2026)

- 153 de proceduri poartă `-- SP-25, exceptie: …`, pe grupele din [planul revizuirii](../PLAN-REVIZUIRE.md), secțiunea 5.
- `core.usp_ItemVariant_Ensure` și `core.usp_ItemVariant_Generate` poartă `-- SP-27, exceptie: …` (ștergerea variantei implicite e o încercare; `XACT_ABORT` e oprit numai pe durata ei).
- `fin.usp_JournalEntry_Insert` și `fin.usp_JournalEntry_ReverseFromEvent` poartă `-- SP-04, exceptie: …` (motivele de coadă se întorc ca rezultat, ca nota respinsă să poată fi pusă în coadă în tranzacția consumatorului; C2, 4.1).
- 33 de folosiri `SuppressMessage` în `src` și 30 de comentarii `eslint-disable` în interfață (aproape toate `react-hooks/exhaustive-deps`), acestea din urmă fără motiv scris. Forma excepției pentru regulile ESLint se stabilește la pasul T6.
