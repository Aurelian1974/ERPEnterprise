# Bune practici · Frontend React: datele de pe server (`UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: citirea și invalidarea datelor de pe server, liste și grile mari.
- Versiune țintă: React 19, TypeScript 5.9, Syncfusion pentru React
- Reguli legate: [tipurile generate din OpenAPI](../04_TypeScript/ApiContracts.md) (`UI-03b`), paginarea pe server (`SP-10`), fără flicker la reîncărcare (`UI-12`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „10” = [Interfață și temă vizuală](../../10-interfata-tema/INTERFATA_TEMA.md). Regulile au fost mutate pe 15.12.2026 din `FRONTEND_REACT.md`, cu textul neschimbat în „Detalii”; confruntarea cu sursele: [raportul bibliografiei React](../RAPORT-BIBLIOGRAFIE-REACT.md).

`UI-03` a fost împărțită pe 15.12.2026 în `UI-03a` (aici) și `UI-03b` ([contractul API](../04_TypeScript/ApiContracts.md)); o trimitere la `UI-03` le cuprinde pe amândouă.

## UI-03a — Datele de pe server se citesc prin TanStack Query, fără copii în stare globală
- Nivel: O
- Detalii: Datele de pe server prin TanStack Query (cache, reîncărcare, invalidare după comenzi); fără copii ale datelor de server în stare globală. Și listele de căutare (primele rezultate, căutarea după text) trec prin `useQuery`, nu printr-un efect cu stare locală; pentru primele rezultate există hook-ul comun `useFirstResults`.
- Motiv: O copie ținută separat rămâne în urmă față de server după prima salvare.
- Sursă: TKDODO-QUERY
- Corect: `useQuery` pentru citire, `invalidateQueries` după o comandă reușită
- Greșit: Rezultatul unui apel copiat într-un store global sau în `useState` și actualizat de mână
- Verificare: manual la revizuire

## UI-10 — Grilele mari folosesc paginare pe server sau virtualizare
- Nivel: R
- Detalii: Grilele mari folosesc paginare pe server sau virtualizare; nicio listă nu încarcă toate înregistrările în browser.
- Motiv: O listă descărcată integral încetinește browserul și serverul pe măsură ce datele clientului cresc.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## UI-20 — Cheia unei interogări cuprinde toate valorile de care depinde și vine din fabrica de chei a modulului
- Nivel: R
- Detalii: Orice valoare folosită de funcția interogării (firmă, filtru, pagină, text căutat) apare în `queryKey`. Cheile se construiesc din obiectul de chei al modulului (`partnerKeys`, `orgKeys`), ca invalidarea după o comandă să le găsească pe toate.
- Motiv: O valoare care lipsește din cheie face ca schimbarea ei să arate datele vechi din cache, iar o cheie scrisă pe loc scapă de invalidare.
- Sursă: TKDODO-QUERY
- Corect: `queryKey: catalogKeys.partnersByRole(role, text)`
- Greșit: `queryKey: ['partners']` pentru o interogare care depinde de `role` și `text`
- Verificare: manual la revizuire

## UI-21 — `setQueryData` se folosește numai cu răspunsul serverului după o salvare
- Nivel: R
- Detalii: Cache-ul TanStack Query ține numai date venite de la server. `setQueryData` scrie în el răspunsul unei comenzi reușite; starea locală a ecranului (selecții, ciorne, filtre) stă în `useState`, în formular sau în adresă.
- Motiv: Orice reîncărcare în fundal suprascrie ce s-a scris de mână în cache.
- Sursă: TKDODO-QUERY
- Corect: `queryClient.setQueryData(salesKeys.settings, saved)` după `await api.save(…)`
- Greșit: `setQueryData` cu o valoare introdusă de utilizator și nesalvată
- Verificare: manual la revizuire
