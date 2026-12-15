# Bune practici · Frontend React: datele de pe server (`UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: citirea și invalidarea datelor de pe server, liste și grile mari.
- Versiune țintă: React 19, TypeScript 5.9, Syncfusion pentru React
- Reguli legate: [tipurile generate din OpenAPI](../04_TypeScript/ApiContracts.md) (`UI-03b`), paginarea pe server (`SP-10`), fără flicker la reîncărcare (`UI-12`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „10” = [Interfață și temă vizuală](../../10-interfata-tema/INTERFATA_TEMA.md). Regulile au fost mutate pe 15.12.2026 din `FRONTEND_REACT.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie se adaugă la a doua parte a pasului T6 din [plan](../PLAN-STANDARDE.md).

`UI-03` a fost împărțită pe 15.12.2026 în `UI-03a` (aici) și `UI-03b` ([contractul API](../04_TypeScript/ApiContracts.md)); o trimitere la `UI-03` le cuprinde pe amândouă.

## UI-03a — Datele de pe server se citesc prin TanStack Query, fără copii în stare globală
- Nivel: O
- Detalii: Datele de pe server prin TanStack Query (cache, reîncărcare, invalidare după comenzi); fără copii ale datelor de server în stare globală.
- Motiv: O copie ținută separat rămâne în urmă față de server după prima salvare.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Corect: `useQuery` pentru citire, `invalidateQueries` după o comandă reușită
- Greșit: Rezultatul unui apel copiat într-un store global sau în `useState` și actualizat de mână
- Verificare: manual la revizuire

## UI-10 — Grilele mari folosesc paginare pe server sau virtualizare
- Nivel: R
- Detalii: Grilele mari folosesc paginare pe server sau virtualizare; nicio listă nu încarcă toate înregistrările în browser.
- Motiv: O listă descărcată integral încetinește browserul și serverul pe măsură ce datele clientului cresc.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire
