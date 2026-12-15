# Bune practici · Frontend React: formulare, salvare și permisiuni (`UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: fișe și formulare: validare, salvare, feedback, modificări nesalvate, acțiuni după permisiuni.
- Versiune țintă: React 19, TypeScript 5.9, Syncfusion pentru React
- Reguli legate: validarea de pe server (`NET-11`), erorile ProblemDetails (`NET-10`), permisiunile verificate pe server (`NET-04`, `SEC-07`), fără flicker (`UI-12`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „10” = [Interfață și temă vizuală](../../10-interfata-tema/INTERFATA_TEMA.md). Regulile au fost mutate pe 15.12.2026 din `FRONTEND_REACT.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie se adaugă la a doua parte a pasului T6 din [plan](../PLAN-STANDARDE.md).

## UI-04 — Formulare cu React Hook Form și Zod; regula adevărată e pe server
- Nivel: O
- Detalii: Formulare cu React Hook Form și Zod. Validarea din interfață e doar pentru confort; regula adevărată e pe server (`NET-11`), iar erorile 400 de la server se afișează pe câmpul corespunzător.
- Motiv: Validarea din browser poate fi ocolită, deci ea ajută utilizatorul, nu apără datele.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## UI-07 — Butoanele de acțiune se ascund sau se dezactivează după permisiuni, dar serverul verifică oricum
- Nivel: O
- Detalii: Fiecare buton de acțiune se ascunde sau se dezactivează după permisiunile utilizatorului (din `/api/me/permissions`), dar serverul verifică oricum (02.01, pipeline).
- Motiv: Utilizatorul nu trebuie să vadă acțiuni pe care nu le poate face, iar ascunderea lor nu e securitate.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## UI-11 — Fiecare salvare, în orice ecran, dă feedback vizibil
- Nivel: O
- Detalii: Fiecare salvare, în orice ecran, dă feedback vizibil: notificare de succes după reușită (componenta comună `Notifier`, Toast Syncfusion, anunțată și prin `role="status"`); la eșec, notificare de eroare plus erorile pe câmp (`UI-04`). Nicio salvare nu se termină „în tăcere” (decizia lui Aurelian, 15.11.2026).
- Motiv: Fără confirmare, utilizatorul nu știe dacă a salvat și apasă din nou.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 15.11.2026
- Corect: `useNotifier` la reușită și la eșec, plus erorile pe câmp
- Greșit: O mutație fără notificare la reușită
- Verificare: manual la revizuire

## UI-18 — Modificările nesalvate dintr-o fișă nu se pierd fără confirmare
- Nivel: O
- Detalii: Modificările nesalvate dintr-o fișă nu se pierd fără confirmare (decizia lui Aurelian, 20.11.2026): nici la schimbarea tab-ului, a înregistrării alese, a ecranului sau a firmei curente, nici la reîmprospătarea sau închiderea paginii. Tab-urile unei fișe nu se demontează la schimbare, iar orice altă ieșire trece prin garda comună `UnsavedChanges` („Rămân” e alegerea implicită). După o salvare reușită formularul nu mai are modificări, deci garda nu se declanșează.
- Motiv: O schimbare de tab, de înregistrare sau de firmă făcută din greșeală nu trebuie să șteargă ce s-a introdus.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 20.11.2026
- Verificare: testele Vitest ale gărzii `UnsavedChanges` (`TST-10`); restul manual la revizuire
