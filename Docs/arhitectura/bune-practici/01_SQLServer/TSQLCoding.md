# Bune practici · SQL Server: scrierea interogărilor (`SP-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: corpul procedurilor, funcțiilor și vederilor; SQL parametrizat scris în C# (`*.Infrastructure`).
- Versiune țintă: SQL Server 2022+
- Reguli legate: [proceduri](StoredProcedures.md), [tranzacții și erori](Transactions_ErrorHandling.md), [indecși](IndexingStandard.md), intrările nesigure (`SEC-01`), accesul la date din C# (`NET-07`, `NET-08`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „07” = [Stack tehnologic](../../07-stack-tehnologic/STACK_TEHNOLOGIC.md); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `SQL_PROCEDURI.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie au fost adăugate la pasul T4, unde confirmă regula ([raport](../RAPORT-BIBLIOGRAFIE-SQL.md)).

## SP-05 — Fără `SELECT *`: coloanele se listează explicit, în ordinea așteptată de DTO
- Nivel: O
- Motiv: O coloană adăugată sau mutată în tabelă ar schimba pe tăcute rezultatul și maparea din C#.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `SELECT Id, Number, Status, RowVersion FROM sales.Invoice …`
- Greșit: `SELECT * FROM sales.Invoice …`
- Verificare: manual la revizuire

## SP-06 — SQL dinamic numai cu `sp_executesql` și parametri; niciodată valori concatenate în text
- Nivel: O
- Detalii: SQL dinamic doar cu `sp_executesql` și parametri; niciodată valori concatenate în text. Numele de obiecte dinamice (rar) trec prin `QUOTENAME` și o listă permisă.
- Motiv: Valorile concatenate în text sunt calea injecției SQL (`SEC-01`).
- Sursă: OWASP-SQLI, MS-SQLSEC
- Corect: `EXEC sys.sp_executesql @Sql, N'@CompanyId int, @Code nvarchar(50)', @CompanyId, @Code;`
- Greșit: `EXEC (N'… WHERE Code = ''' + @Code + N'''');`
- Verificare: manual la revizuire

## SP-08 — Fără cursoare și bucle `WHILE` pe rânduri; se lucrează pe seturi
- Nivel: O
- Detalii: Fără cursoare și bucle `WHILE` pe rânduri pentru prelucrări de date; se lucrează pe seturi. Excepție scrisă: algoritmi care chiar sunt secvențiali (de exemplu descărcarea FIFO, dacă nu se poate pe seturi).
- Motiv: Prelucrarea rând cu rând e mult mai lentă și ține blocările mai mult timp.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## SP-09 — Condiții SARGable: fără funcții pe coloana filtrată și fără conversii implicite
- Nivel: O
- Detalii: Condiții SARGable: fără funcții pe coloana filtrată (`WHERE DocumentDate >= @From AND DocumentDate < @To`, nu `YEAR(DocumentDate) = 2026`); tipul parametrului egal cu tipul coloanei (fără conversii implicite `nvarchar`/`varchar`).
- Motiv: O funcție sau o conversie aplicată coloanei împiedică folosirea indexului.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `WHERE DocumentDate >= @From AND DocumentDate < @To`
- Greșit: `WHERE YEAR(DocumentDate) = 2026`; parametru `varchar` pentru o coloană `nvarchar`
- Verificare: manual la revizuire

## SP-10 — Paginare keyset pentru liste mari și exporturi; `OFFSET/FETCH` numai pentru ecrane, cu cel mult 500 de rânduri pe pagină
- Nivel: O
- Detalii: Paginare: keyset (`WHERE Id > @AfterId ORDER BY Id`) pentru liste mari și exporturi; `OFFSET/FETCH` doar pentru ecrane cu număr de pagină, cu limită maximă de 500 de rânduri pe pagină.
- Motiv: `OFFSET` citește și aruncă toate rândurile dinaintea paginii cerute.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `WHERE Id > @AfterId ORDER BY Id`
- Greșit: `OFFSET 500000 ROWS FETCH NEXT 1000 ROWS ONLY` într-un export
- Verificare: manual la revizuire

## SP-11 — Căutările cu multe filtre opționale folosesc `OPTION (RECOMPILE)` sau SQL dinamic parametrizat
- Nivel: R
- Detalii: Procedurile de căutare cu multe filtre opționale folosesc `OPTION (RECOMPILE)` sau SQL dinamic parametrizat (`SP-06`), ca să evite planuri proaste din parameter sniffing.
- Motiv: Un singur plan păstrat pentru toate combinațiile de filtre e prost pentru cele mai multe dintre ele (parameter sniffing).
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## SP-12 — O procedură face un singur lucru; fără funcții scalare în interogări pe multe rânduri
- Nivel: R
- Detalii: O procedură face un singur lucru. Logica reutilizată din mai multe proceduri stă într-o procedură internă sau o funcție inline (`RETURNS TABLE`); fără funcții scalare în interogări pe multe rânduri.
- Motiv: O funcție scalară se execută pentru fiecare rând, iar o procedură cu mai multe roluri nu se poate testa și refolosi pe bucăți.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## SP-23 — CTE-urile recursive pe date au gardă de adâncime explicită
- Nivel: R
- Detalii: CTE-urile recursive pe date (lanțuri `MergedIntoId`, ierarhii) au gardă de adâncime explicită (`Depth < 50`), ca un ciclu în date să nu ducă la eroarea 530 sau la o interogare fără sfârșit. Fără gardă numai unde salvarea refuză ciclurile sau numărul de niveluri e fix (lunile unui an), spus într-un comentariu.
- Motiv: Un ciclu în date ar duce la eroarea 530 sau la o interogare fără sfârșit.
- Sursă: DECIZIE-PROPRIE: revizuirea din 15.12.2026, validată de Aurelian
- Corect: `WHERE c.Depth < 50` în ramura recursivă
- Greșit: Recursie pe `MergedIntoId` fără limită și fără comentariul care spune de ce nu e nevoie
- Verificare: manual la revizuire

## SP-24 — Rapoartele, soldurile și căutările pe partener sau articol citesc înregistrarea efectivă după unificare
- Nivel: O
- Detalii: Rapoartele, soldurile și căutările pe partener sau articol citesc înregistrarea efectivă după unificare (D6, NUCLEU §5 și §7): filtrul pe grup prin `core.fn_PartnerMembers` / `core.fn_ItemMembers`, gruparea prin `core.v_PartnerEffective`, `core.v_ItemEffective` și `core.v_ItemVariantEffective`, cu `LEFT JOIN` și `COALESCE`. Documentele validate nu se rescriu.
- Motiv: După unificarea dublurilor documentele rămân pe înregistrarea veche, iar raportul trebuie să le adune pe cea păstrată (decizia D6, 13.12.2026).
- Sursă: DECIZIE-PROPRIE: revizuirea din 15.12.2026, validată de Aurelian
- Verificare: manual la revizuire

## SP-28 — Curățările și completările în masă din joburi lucrează în loturi
- Nivel: R
- Detalii: Ștergerile după retenție, arhivările și completările de coloane din joburi și migrații (`MIG-05`) lucrează în loturi de cel mult câteva mii de rânduri, fiecare în tranzacția lui. Nu se aplică operațiilor care trebuie să fie atomice (validarea unui document, un import „totul sau nimic”).
- Motiv: O instrucțiune care ia în jur de 5.000 de blocări pe o tabelă escaladează la blocarea întregii tabele și îi oprește pe ceilalți care scriu acolo.
- Sursă: MS-LOCKING
- Corect: `DELETE TOP (2000) FROM … WHERE …` repetat până nu mai șterge nimic
- Greșit: Un singur `DELETE` peste milioane de rânduri, într-un job care rulează în timpul programului
- Verificare: manual la revizuire
