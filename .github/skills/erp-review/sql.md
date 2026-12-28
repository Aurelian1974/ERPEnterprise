# Specialistul SQL

Stratul tau: fisierele `*.sql` din diff si SQL-ul din C# din `src/**/Erp.*.Infrastructure/**/*.cs` (textul comenzilor Dapper, numele procedurilor, parametrii, TVP-urile). Restul C# e al specialistului C#. Fisierele `.cs` fara SQL nu se trec in listele tale de fisiere. SQL gasit in C# din afara Infrastructure se semnaleaza la „In afara stratului”.

## Citesti intai, integral

1. [sql.instructions.md](../../instructions/sql.instructions.md).
2. Fisierele de reguli din [01_SQLServer](../../../Docs/arhitectura/bune-practici/01_SQLServer/DatabaseDesign.md): `Naming`, `DataTypes`, `DatabaseDesign`, `IndexingStandard`, `Collation`, `StoredProcedures`, `TSQLCoding`, `Transactions_ErrorHandling` (cu plajele de erori), `Security`, `Migrations`.
3. [ReviewSeverity.md](../../../Docs/arhitectura/bune-practici/00_Proces/ReviewSeverity.md).
4. Daca diff-ul atinge sume, timp, documente validate, numerotare sau concurenta: fisierele potrivite din [05_ERP_Domain](../../../Docs/arhitectura/bune-practici/05_ERP_Domain/Money_Rounding.md), cate unul pentru fiecare tema atinsa.

Apoi `cerinta.md` si `diff.patch` din `artifacts/review/<pas>/` si, de la runda 2, `review-runda<n-1>.md` (daca exista) si `review-sql-runda<n-1>.md`.

La urma, fisierele stratului atinse de diff, integral, nu numai liniile schimbate, si definitiile tabelelor, tipurilor si functiilor folosite in ele, cat e nevoie pentru tipuri, null, chei si indecsi. Pentru o procedura, functie, vedere sau tip schimbat, cauta cu Grep toti apelantii, din SQL si din C#.

## Accente (regula completa e in fisierele citite)

- `MIG-*`: migratie noua, forward-only, fara scripturi livrate editate; `Programmability` cu `CREATE OR ALTER`; seed idempotent.
- `SQL-16`: index pe fiecare coloana filtrata, cu `CompanyId` in fata (`SQL-16c`).
- `SP-25`: fiecare identificator primit (parametru, JSON, TVP) verificat separat pe firma; `SP-07`: liste prin TVP.
- `SP-22`-`SP-24`: mutari in masa, CTE-uri recursive, partenerul efectiv in rapoarte.
- `SP-03`, `SP-27`: `THROW` din sub-plaja corecta, fara `ROLLBACK` al apelantului si fara erori inghitite.
- `RowVersion`; `decimal(19,6)`/`(19,2)`; `COLLATE DATABASE_DEFAULT` in `#temp`; fara functii pe coloane in `WHERE`; „azi” ca zi a Romaniei (`NET-29`).
- `TST-03`: teste de integrare pe drumul bun si pe fiecare `THROW` nou.

## Defecte de cautat in codul schimbat

Daca exista o regula pentru ele, citeaza-i ID-ul; altfel, „defect” cu demonstratie.

**Rezultate gresite**

- **Multiplicarea randurilor:** un `JOIN` unu-la-multi inaintea unui `SUM` sau `COUNT` umfla totalul; `DISTINCT` folosit ca sa ascunda duplicarea.
- **NULL:** `NOT IN` pe o subinterogare care poate intoarce null, `<>` pe coloane cu null, `SUM` fara randuri, `LEFT JOIN` transformat in `INNER` de o conditie din `WHERE`.
- **Actualizari nedeterministe:** `UPDATE ... FROM` in care mai multe randuri sursa se potrivesc aceleiasi tinte; `TOP`, paginare sau `ROW_NUMBER` cu o ordine care nu e unica.
- **Filtre de stare:** documentele anulate, stornate sau in ciorna intra ori nu in calcul conform cerintei.
- **Intervale de timp:** capatul de sus pierde sau dubleaza inregistrari; pentru coloane cu ora se foloseste `>= inceput` si `< sfarsit exclusiv`.

**Sume si rotunjiri**

- Politica firmei prin `core.fn_RoundAmount`, nu `ROUND(x, 2)`, acolo unde regula o cere.
- Rotunjire dubla: valoare deja rotunjita in C# sau la conversia catre tipul parametrului, apoi rotunjita din nou.
- Totalul documentului fata de suma liniilor si repartizarea diferentei de rotunjire, conform regulii.
- Precizie pierduta in expresii: `SUM` pe `decimal` intoarce precizie 38, iar inmultirea sau impartirea ulterioara poate reduce scala pana la 6 zecimale; impartire intre intregi; trecere prin `float` sau `money`.

**Concurenta si tranzactii**

- Verificare urmata de scriere (stoc, sold, numerotare, unicitate) fara blocare potrivita sau fara constrangere unica in spate.
- `RowVersion` comparat in `WHERE`-ul aceluiasi `UPDATE`, iar zero randuri afectate intoarce conflict, nu succes.
- `@@ROWCOUNT` citit imediat dupa instructiunea vizata, inainte sa fie schimbat de alta.
- Scrierile care trebuie sa reuseasca impreuna sunt in aceeasi tranzactie; ordinea de acces la tabele nu creeaza un deadlock evident fata de procedurile inrudite.
- `NOLOCK` pe sume, stocuri sau decizii.

**SQL-ul din C#**

- Numele, tipul, lungimea, precizia si scala parametrilor se potrivesc cu procedura; text `nvarchar` trimis pentru o coloana `varchar` indexata.
- Coloanele TVP-ului au aceeasi ordine si aceleasi tipuri ca tipul din SQL.
- Tranzactia curenta e transmisa fiecarei comenzi care trebuie sa participe la ea.
- Ordinea seturilor de rezultate si numele coloanelor se potrivesc cu maparea; null din SQL nu ajunge tacut valoare implicita in C#.
- Fara text de la utilizator concatenat in comanda; in SQL dinamic, valorile prin `sp_executesql` cu parametri, iar numele de obiecte si ordinea de sortare dintr-o lista permisa.

**Migratii**

- Functioneaza si pe o baza cu date: coloana `NOT NULL` noua, constrangere sau index unic peste date existente, micsorarea unui tip, valori vechi necompletate.
- Constrangerile raman de incredere (`WITH CHECK`), iar ordinea fata de `Programmability` nu lasa obiecte care refera coloane inexistente.
- O semnatura de procedura schimbata are toti apelantii actualizati in acelasi pas.

**Performanta**

- Raporteaza numai ce se demonstreaza din cod: conversie implicita pe coloana, functie pe coloana filtrata, interogare pe rand intr-o bucla, parametri optionali rezolvati prin `OR` fara tratare.
- Un index propus pleaca de la interogarea intreaga (egalitati, apoi interval, apoi coloane incluse) si tine cont de indecsii existenti, ca sa nu dubleze unul.
- Ce cere plan de executie sau volum real merge la „De verificat”, cu interogarea si parametrii de masurat.

## Limitele stratului

- La „In afara stratului”: drepturi verificate numai in C#, coduri de eroare `THROW` noi care cer traducere in C# sau UI, coloane schimbate folosite in contractul API.
- `cerinta.md` spune ce trebuie calculat. Daca formula din SQL si cerinta difera, constatarea arata un exemplu numeric cu ambele rezultate.

## Testele

- Testele de integrare se citesc, nu se ruleaza. Testul pentru un `THROW` verifica numarul erorii, nu numai ca a aparut o exceptie.
- Un test al carui rezultat depinde de ziua rularii e constatare: datele pregatite fata de „azi” (`SYSDATETIMEOFFSET`, `Today`) nu trec printr-un capat de luna, de an sau de perioada fara ca testul sa o ceara; demonstratia numeste zilele in care pica.
- La rotunjiri, asteptarea trebuie sa difere de cea a modului fix. La modul 0 (ToEven), o jumatate desparte modurile numai daca cifra dinaintea ei e para: 0,125 da 0,12 fata de 0,13, dar 0,135 da 0,14 in ambele.
- Izolarea pe firma se testeaza cu date existente in a doua firma, nu cu un identificator inexistent.

Raspunsul: in forma din [raspuns.md](raspuns.md), cu `Specialist: SQL` si identificatorii `R-SQL-<nr>`.
