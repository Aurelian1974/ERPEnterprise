# Bune practici · SQL Server: indecși (`SQL-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: indecși noi sau modificați; orice procedură care filtrează după o coloană fără index.
- Versiune țintă: SQL Server 2022+
- Reguli legate: [chei și constrângeri](DatabaseDesign.md) (`SQL-13`, `SQL-17`), indecșii de căutare (`SQL-24`, `SQL-25`), izolarea pe firmă (`SP-25`), condițiile SARGable (`SP-09`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „07” = [Stack tehnologic](../../07-stack-tehnologic/STACK_TEHNOLOGIC.md); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `SQL_SCHEMA.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie au fost adăugate la pasul T4, unde confirmă regula ([raport](../RAPORT-BIBLIOGRAFIE-SQL.md)).

`SQL-16` a fost împărțită pe 15.12.2026 în `SQL-16a`–`SQL-16d` (patru reguli într-o singură celulă); `SQL-16d` e în [chei și constrângeri](DatabaseDesign.md). O trimitere la `SQL-16` le cuprinde pe toate.

## SQL-16a — Fiecare cheie străină are index sau e prima coloană a unui index
- Nivel: O
- Detalii: Fiecare cheie străină are index (sau e prima coloană a unui index). Excepție: cheile spre nomenclatoarele care nu se șterg, din lista `NeverDeleted` a testului `ForeignKeyIndexTests`, dacă nicio procedură nu ajunge la rânduri după ele. O cheie dintre două documente, una spre rânduri care se șterg (variante, atașamente, roluri) sau una după care o procedură caută (folosirile unui nomenclator, unificare, partener) are index.
- Motiv: SQL Server nu indexează singur cheile străine; fără index, join-urile și verificarea la ștergerea părintelui parcurg tabela. Spre un nomenclator care nu se șterge și după care nu se caută, indexul ar încetini scrierile fără folos (`SQL-18`).
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026; excepția, hotărâtă de Aurelian pe 27.12.2026
- Verificare: automat, testul de integrare `ForeignKeyIndexTests` (cheile fără index și ștergerile din nomenclatoarele din listă); dacă o procedură ajunge la rânduri după o cheie exceptată, manual la revizuire

## SQL-16b — Indexul cuprinde și coloanele de rol și cele spre `core` filtrate de proceduri
- Nivel: O
- Detalii: inclusiv coloanele de rol spre aceeași tabelă (plătitor, transportator, comisionar, furnizor sugerat) și coloanele care trimit la `core` (`PartnerId`, `ItemVariantId`) filtrate de proceduri (unificare, căutare).
- Motiv: Unificarea dublurilor și căutările filtrează după aceste coloane, care nu aveau index (constatarea lui Aurelian la N5.4, 14.12.2026).
- Sursă: DECIZIE-PROPRIE: revizuirea din 15.12.2026, validată de Aurelian
- Verificare: manual la revizuire

## SQL-16c — Pe tabelele pe firmă, indexul începe cu `CompanyId`
- Nivel: O
- Detalii: Pe tabelele pe firmă, indexul începe cu `CompanyId`; o procedură care lucrează pe toate firmele îl folosește cu `CompanyId IN (SELECT Id FROM core.Company)`, ca să caute în index, nu să parcurgă tabela. Excepții: tabelele cu `CompanyId` NULL (rândul fără firmă e al tuturor firmelor, iar filtrul pe firme l-ar sări) și indecșii care servesc numai o cheie străină (`SQL-16a`), din modul sau spre `core`. Cheile spre partener, articol, variantă și grupele lor nu intră în excepție: indexul lor e `(CompanyId, <cheia>)`, care satisface și `SQL-16a`.
- Motiv: Procedurile filtrează după firmă (`SP-25`), deci un index fără `CompanyId` în față nu poate fi folosit pentru căutare.
- Sursă: DECIZIE-PROPRIE: revizuirea din 15.12.2026, validată de Aurelian; excepțiile, hotărâte de Aurelian pe 24.12.2026
- Corect: `CREATE INDEX IX_CustomerTerms_Payer ON sales.CustomerTerms (CompanyId, PayerPartnerId) WHERE PayerPartnerId IS NOT NULL`
- Greșit: Un index numai pe `(PayerPartnerId)` pe o tabelă cu `CompanyId`
- Verificare: automat pentru cheile spre partener, articol, variantă și grupele lor (testul de integrare `CompanyIndexTests`); în rest, manual la revizuire

## SQL-18 — Indecșii acoperă căutările din ecrane, iar un index nou se justifică printr-o interogare concretă
- Nivel: R
- Detalii: Indecșii acoperă căutările din ecrane (`INCLUDE` pentru coloanele afișate în listă). Un index nou se justifică printr-o interogare concretă; fără indecși „de rezervă”. Tabelele de documente au index pe `(CompanyId, DocumentDate)`.
- Motiv: Fiecare index în plus încetinește scrierile și ocupă spațiu, deci trebuie să răspundă unei căutări reale.
- Sursă: MS-INDEX
- Verificare: manual la revizuire

## SQL-26 — Într-un index compus, coloanele de egalitate stau înaintea celei de interval sau de sortare
- Nivel: R
- Detalii: Ordinea coloanelor: `CompanyId` (`SQL-16c`), apoi celelalte coloane filtrate cu egalitate, apoi, ultima, coloana filtrată pe interval sau folosită la sortare. Sursa recomandă și ordonarea de la cea mai distinctă coloană la cea mai puțin distinctă; la noi `CompanyId` rămâne prima, deși e cea mai puțin distinctă.
- Motiv: Indexul poate fi căutat numai până la prima coloană filtrată pe interval; coloanele de după ea nu mai restrâng căutarea.
- Sursă: MS-INDEX
- Corect: `(CompanyId, Status, DocumentDate)` pentru o listă filtrată pe stare și pe perioadă
- Greșit: `(CompanyId, DocumentDate, Status)` pentru aceeași listă
- Verificare: manual la revizuire
