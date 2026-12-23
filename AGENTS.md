# ERPEnterprise - instructiuni comune pentru agenti

## Surse si decizii

- Documentatia din [Docs/arhitectura](Docs/arhitectura/README.md) este sursa de adevar. Inspecteaza structura reala inainte de lucru: o structura descrisa nu inseamna cod implementat.
- Respecta principiile P1-P10 si regulile obligatorii din [Bune practici](Docs/arhitectura/bune-practici/BUNE_PRACTICI.md). Pastreaza distinctia obligatoriu/recomandat si validat/propus/de facut.
- Deciziile explicite validate si specificatiile detaliate prevaleaza fata de schita initiala. La contradictii sau decizii nespecificate, cere clarificare inainte de implementarea afectata. Nu inventa aprobari; documenteaza exceptiile aprobate.
- Pentru legislatie, scheme si termene fiscale, verifica sursele oficiale actuale inainte de implementare; documentatia proiectului nu o inlocuieste.

## Invariante

- Monolit modular on-premise, Windows Server, o baza SQL Server per client/grup; izolare pe firma prin `CompanyId`, nu SaaS multi-tenant.
- .NET 10, MediatR, Dapper + proceduri stocate, DbUp, SQL Server 2022+, React + TypeScript ([Stack tehnologic](Docs/arhitectura/07-stack-tehnologic/STACK_TEHNOLOGIC.md)). Fara EF Core/ORM, Blazor, microservicii sau broker extern adaugat implicit.
- Modulele detin schemele SQL; acces intre module numai prin `.Contracts`/evenimente. Exceptii: raportare read-only prin view-uri dedicate `rpt`; citirea in SQL a tabelelor `core` din lista inchisa din [Nucleu §7](Docs/arhitectura/02-module-principale/01-nucleu/NUCLEU.md) (decizia D1, 13.12.2026), fara scriere in `core` in afara seed-urilor de catalog. Numai Finante genereaza note contabile.
- Document validat = imutabil; corectie prin storno. Respecta perioadele inchise, permisiunile si licenta pe server. Documentul, numerotarea fiscala, outbox-ul si auditul participa la aceeasi tranzactie; consumatorii sunt idempotenti.
- Bani/cantitati/cursuri: `decimal`, precizie prin `IPrecisionService`, nu `float`/`double`. Fiscalul este configurabil si versionat, nu hardcodat.
- Collation fix `Latin1_General_100_CS_AS_SC_UTF8`; identificatori si coduri tehnice cu majuscule exacte.
- ASP.NET Core Identity cu cookie in `Erp.Host`, store-uri Dapper, chei API pentru conturi tehnice/POS; fara Duende, OpenIddict sau server de identitate separat.

## Consum minim de tokeni

- Consum minim de tokeni pentru o solutie corecta, verificata, fara a elimina verificari, protectii sau cerinte.
- Incarca progresiv: cerinta -> fisiere relevante -> sectiuni. Cauta intai titluri, simboluri sau ID-uri de reguli; citeste intervale, nu fisiere intregi.
- Nu incarca preventiv documente, instructiuni, skill-uri, imagini sau machete (exceptie: specificatia installer-ului, integral, inainte de codul lui). Refoloseste contextul citit; reciteste numai dupa modificari. Grupeaza citirile; limiteaza rezultatele cautarilor si comenzilor.
- Lucreaza direct. Subagenti doar pentru munca substantiala independenta, cu obiectiv limitat; fara delegari repetitive si fara modele impuse in configurari.
- Foloseste skill-ul potrivit numai la sarcina lui. Raspunde concis: schimbari, verificari, blocaje; fara documente sau jurnale reproduse.

## Lucru si verificare

- Aplica numai instructiunile relevante din [ghidul de configurare](.github/README.md); daca mediul nu le incarca automat, citeste-le manual. Nu urma recursiv linkurile.
- Modificari mici, reutilizare inainte de abstractizare, fara modificari colaterale; singura exceptie: un defect mic din fisierele deja modificate de pas se corecteaza pe loc, cu test, daca nu schimba o regula de business. Pastreaza lucrul existent al utilizatorului.
- **Livrare la terminarea fiecarui task** (permisiune permanenta, 09.12.2026): dupa verificarile trecute si punctele atinse din [checklist](Docs/arhitectura/bune-practici/00_Proces/DefinitionOfDone.md), fara confirmare: commit (`GIT-02`), push pe `main` si `build/eod.ps1 -Message "<rezumat>"`; fara secrete si fara `--no-verify`. Kit si tag **numai la cererea explicita** (`-Kit`, `GIT-06`; [Git si livrare](Docs/arhitectura/bune-practici/00_Proces/Git_Livrare.md)).
- **Lucru autonom pe mai multi pasi**: procedura [erp-autonomous](.github/skills/erp-autonomous/SKILL.md): pasi livrati separat, cu integrarea SQL asteptata si raportata intre ei.
- **Ce a ramas de facut se verifica tot timpul** (decizie din 10.12.2026, precizata la 23.12.2026): inainte de fiecare pas si la livrarea lui, citeste si actualizeaza lista „Ramase de facut” a partii, apoi `RAMASE-GENERALE.md`: punctele inchise se scot sau se marcheaza cu pasul, cele mutate intr-un pas propriu apar numai in tabelul pasilor. Niciun punct deschis numai in note, jurnale sau conversatie.
- **Ce se gaseste pe langa un pas**:
  - tine de cerinta pasului sau e provocat de el: se rezolva in pas; altfel punctul ramane deschis, cu motivul. Nu se inchide un punct mutand restul intr-unul nou („ce a ramas din R...”);
  - defect real in alta parte (suma gresita, date pierdute sau vazute de cine nu trebuie, eroare pentru utilizator): punct nou, un singur rand, cu exemplul concret in care apare;
  - restul (imbunatatiri, „de urmarit”, cazuri teoretice, stil) nu e punct si nu intra in liste: apare numai in raportul pasului, cel mult 5 randuri. Verificarile cerute de pas si nefacute se raporteaza separat, toate.
- Nu expune secrete sau date personale in cod, jurnale ori rezultate. Nu inghiti erori si nu raporta succes neverificat.
- Ruleaza cea mai mica verificare existenta care acopera schimbarea. Nu inventa comenzi, proiecte sau teste. Raporteaza verificarile imposibile; nu instala infrastructura pentru a simula succesul.
- Actualizeaza documentatia direct afectata. Comunica in romana; UI in romana cu diacritice si resurse de traducere, identificatori conform documentatiei.
