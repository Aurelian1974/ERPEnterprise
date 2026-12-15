# Bune practici · Frontend React: structură și comportamentul componentelor (`UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: componente și ecrane din `src/Web/erp-web/src`, organizarea pe module, reîncărcarea datelor, lucrul din tastatură.
- Versiune țintă: React 19, TypeScript 5.9, Syncfusion pentru React
- Reguli legate: [date de pe server](State_DataFetching.md), [formulare](Forms_Validation.md), [temă](UI_DesignSystem.md), tiparul ecranelor (`UI-08`, în [documente validate](../05_ERP_Domain/Posting_Immutability.md)).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „10” = [Interfață și temă vizuală](../../10-interfata-tema/INTERFATA_TEMA.md). Regulile au fost mutate pe 15.12.2026 din `FRONTEND_REACT.md`, cu textul neschimbat în „Detalii”; confruntarea cu sursele: [raportul bibliografiei React](../RAPORT-BIBLIOGRAFIE-REACT.md).

## UI-02 — Organizare pe module și funcționalități, oglindă a backend-ului; un modul nelicențiat nu apare în meniu și nu se încarcă
- Nivel: O
- Detalii: Organizare pe module și funcționalități, oglindă a backend-ului: un folder per modul sau zonă în `src/` (`src/purchasing`, `src/partners`, `src/items`); componentele comune (câmpuri, notificări, gardă de modificări) în `src/components`, clientul API în `src/api`, formatarea în `src/format`. Un modul nelicențiat nu apare în meniu și nu se încarcă (lazy loading pe modul).
- Motiv: Codul unui modul se găsește în același loc în interfață și în backend, iar clientul nu descarcă ce nu a licențiat.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Verificare: manual la revizuire

## UI-09 — Ecranele de introducere masivă se folosesc complet din tastatură
- Nivel: R
- Detalii: Utilizabil complet din tastatură pe ecranele de introducere masivă (facturi, recepții, note contabile): Enter/Tab între câmpuri, scurtături pentru salvare și linie nouă; etichete asociate fiecărui câmp. Contrastul: `UI-16`.
- Motiv: Cine introduce zeci de documente pe zi lucrează din tastatură, nu cu mouse-ul.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## UI-12 — Fără flicker la reîncărcarea datelor
- Nivel: O
- Detalii: Fără flicker la reîncărcarea datelor (interzis, decizia lui Aurelian, 15.11.2026): după o salvare sau o reîncărcare, ecranul nu se golește, nu trece prin „Se încarcă…” și nu redesenează componentele ale căror date nu s-au schimbat. Componentele Syncfusion primesc proprietăți stabile (date memorate, șabloane și handler-e create o singură dată); selecția, nodurile strânse și poziția rămân după reîncărcare. Efectele unei alegeri dintr-un DropDownList care re-randează componenta se aplică după ce lista a fost scoasă din pagină, nu în `select`/`close`, altfel lista rămâne blocată deschisă (precizare, 15.12.2026).
- Motiv: Un ecran care se golește la fiecare salvare obosește și îl face pe utilizator să-și piardă locul.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 15.11.2026, precizată pe 15.12.2026 (DropDownList)
- Corect: Date memorate (`useMemo`), șabloane și handler-e create o singură dată; la refetch se păstrează datele vechi pe ecran
- Greșit: „Se încarcă…” la fiecare refetch; un șablon de coloană creat la fiecare randare
- Verificare: manual la revizuire

## UI-19 — Un efect se scrie numai pentru sincronizarea cu ceva din afara React
- Nivel: R
- Detalii: `useEffect` se folosește pentru DOM, temporizatoare, evenimente ale browserului sau o componentă Syncfusion. Valorile care se pot calcula din proprietăți și stare se calculează la randare (cu `useMemo` dacă sunt scumpe); ce urmează unei acțiuni a utilizatorului stă în handler-ul ei; un câmp care depinde de altul se ajustează în handler-ul câmpului schimbat. Repornirea unui formular la altă înregistrare trece prin hook-ul comun `useFormReset`, nu printr-un `key` nou, care ar redesena fișa (`UI-12`). Efectele existente care ajustează câmpuri rămân până la prima modificare a formularului lor.
- Motiv: Un efect care schimbă starea adaugă o randare cu valoarea veche și leagă logica de afișare, nu de ce a făcut utilizatorul.
- Sursă: REACT-EFFECT
- Corect: `const total = useMemo(() => sumAmounts(lines), [lines])`; `useFormReset(form, defaults, [item?.id, item?.rowVersion])`
- Greșit: `useEffect(() => setTotal(sumAmounts(lines)), [lines])`; o salvare pornită dintr-un efect
- Verificare: manual la revizuire
