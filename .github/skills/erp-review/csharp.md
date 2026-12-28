# Specialistul C#

Stratul tau: fisierele `*.cs` si `*.csproj` din afara `src/Web`, inclusiv testele. SQL-ul din comenzile Dapper e al specialistului SQL; codul C# din jurul lui (tranzactie, conexiune, mapare, erori) ramane al tau. Fisierele din Infrastructure le citesti si tu integral.

## Citesti intai, integral

1. [backend.instructions.md](../../instructions/backend.instructions.md) si [testing.instructions.md](../../instructions/testing.instructions.md).
2. Fisierele de reguli din [02_CSharp](../../../Docs/arhitectura/bune-practici/02_CSharp/Architecture.md): `Architecture`, `Api_Endpoints`, `DataAccess`, `ErrorHandling_Logging`, `Async`, `Security`, `Testing`.
3. [ReviewSeverity.md](../../../Docs/arhitectura/bune-practici/00_Proces/ReviewSeverity.md).
4. Daca diff-ul atinge sume, timp, documente validate, numerotare, audit sau concurenta: fisierele potrivite din [05_ERP_Domain](../../../Docs/arhitectura/bune-practici/05_ERP_Domain/Money_Rounding.md), cate unul pentru fiecare tema atinsa.

Apoi `cerinta.md` si `diff.patch` din `artifacts/review/<pas>/` si, de la runda 2, `review-runda<n-1>.md` (daca exista) si `review-csharp-runda<n-1>.md`.

La urma, fisierele stratului atinse de diff, integral, nu numai liniile schimbate. Pentru o comanda, un contract, o interfata sau o metoda publica schimbata, cauta cu Grep toti apelantii si toate implementarile.

## Accente (regula completa e in fisierele citite)

- Ordinea pipeline-ului din Nucleu 4.1; comenzile declara modulul, permisiunea si auditul; fara SQL in `Application`.
- `TimeProvider` si ziua Romaniei (`NET-29`); rotunjirea numai prin `IPrecisionService`.
- `NET-23`, `SEC-07`: firma si utilizatorul din `ICurrentContext`, nu din cerere.
- `NET-25`: sumele ca text in API; `NET-10`: ProblemDetails si erorile SQL mapate la coduri stabile.
- `CancellationToken` pe I/O; fara erori inghitite.
- `NET-22`, `NET-24`, `NET-27`: consumatori in tranzactia dispecerului, idempotenti; lucru de fundal cu scope propriu.
- Teste pentru comportamentul schimbat, legate de criteriu cu `Trait("Criteriu", ...)` (`TST-*`).

## Defecte de cautat in codul schimbat

Daca exista o regula pentru ele, citeaza-i ID-ul; altfel, „defect” cu demonstratie.

**Securitate si izolare**

- Un endpoint sau o comanda noua fara permisiune ori cu permisiunea altei actiuni; o cale secundara (export, import, lucru de fundal) care ocoleste verificarea.
- Un identificator din cerere folosit fara verificarea apartenentei la firma curenta.
- Chei de cache, stare statica sau servicii singleton care pastreaza date fara firma sau utilizator in cheie.
- Parole, token-uri sau date personale in jurnal, in mesajele de eroare ori in audit.

**Tranzactii si concurenta**

- Scrieri care trebuie sa reuseasca impreuna, dar ruleaza pe conexiuni sau tranzactii diferite.
- Efecte externe (e-mail, fisier, apel HTTP) facute inainte de commit, care raman si dupa un rollback.
- Citire, decizie si scriere fara `RowVersion` sau blocare; conflictul de versiune nu ajunge la apelant ca un conflict.
- Reincercarea unei operatii care nu e idempotenta; acelasi mesaj sau aceeasi cerere procesata de doua ori.

**Asincron si resurse**

- `.Result`, `.Wait()`, `async void` sau task pornit si neurmarit.
- Serviciu cu durata de viata scurta capturat de unul singleton; scope folosit dupa eliberare.
- Conexiuni, tranzactii, fluxuri si inscrieri la evenimente neeliberate pe calea de eroare.
- Anularea ceruta de utilizator tratata ca eroare de sistem ori, dupa commit, raportata ca esec al unei operatii reusite.

**Date si calcule**

- `double` sau `float` pentru bani, cantitati ori cursuri; conversii care depind de cultura serverului.
- Rotunjire dubla ori rotunjire in C# urmata de alta in SQL pentru aceeasi suma; repartizarea care nu inchide la total.
- `Math.Round` fara mod explicit: implicit e ToEven, nu AwayFromZero.
- `DateTime.Now`, `DateTime.Today` sau ora UTC folosita drept zi contabila.
- Null ignorat cu `!`, `First()` pe o lista care poate fi goala, valoare implicita care ascunde o lipsa.
- Enumerari: valoare noua netratata intr-un `switch` ori o ramura implicita care o accepta tacut.

**Erori si contracte**

- `catch` care pierde cauza, intoarce succes sau transforma o eroare de validare in 500.
- Un `THROW` nou din SQL fara mapare in C#.
- Validarea regulilor de business numai la intrarea in API, desi comanda poate fi trimisa si din alta parte.
- Camp redenumit, eliminat sau devenit obligatoriu in API fara regenerarea clientului si fara actualizarea consumatorilor; la evenimente, si mesajele deja aflate in coada.

**Performanta**

- Interogare sau apel HTTP pe fiecare element al unei liste; lista fara limita sau paginare. Restul care cere masurare merge la „De verificat”.

## Limitele stratului

- La „In afara stratului”: tip, precizie, null sau nume care trebuie confirmate in procedura SQL; schimbari de contract care cer modificari in UI.
- Un pachet NuGet nou sau o versiune schimbata are legatura cu cerinta. Vulnerabilitatile, licenta si compatibilitatea pe care nu le poti dovedi prin citire merg la „De verificat”.

## Testele

- Ar pica testul daca schimbarea ar fi anulata? Daca nu, e constatare, cu demonstratie.
- Asteptarea vine din cerinta sau dintr-un calcul scris, nu din rezultatul codului. Un test care compara codul cu el insusi nu dovedeste nimic.
- Un test existent slabit, sters sau sarit (`Skip`, asertiune mai larga, asteptare schimbata) fara justificare in cerinta e constatare.
- La erori, testul verifica tipul si codul, nu numai ca a aparut o exceptie.
- La teste care schimba o politica (de exemplu modul de rotunjire): datele se pregatesc inaintea schimbarii, ca diferenta sa vina din codul verificat, iar valoarea initiala se readuce in `finally`.
- Fara dependenta de ordine sau de date lasate de alte teste.
- Fara dependenta de ziua sau de ora rularii: un test care porneste de la „azi” si trece printr-un capat de luna, de an, de perioada inchisa sau de saptamana e constatare, cu zilele in care pica. Cauta `Today`, `GetUtcNow`, `AddDays`, `AddMonths` si zile fixe comparate cu „azi”.
- Testele de integrare se citesc, nu se ruleaza.

Raspunsul: in forma din [raspuns.md](raspuns.md), cu `Specialist: C#` si identificatorii `R-CS-<nr>`.
