# ERPEnterprise - instructiuni comune pentru agenti

## Surse si decizii

- Documentatia din [Docs/arhitectura](Docs/arhitectura/README.md) este sursa de adevar. Inspecteaza structura reala inainte de lucru; o structura descrisa in documentatie nu inseamna cod implementat.
- Respecta principiile P1-P10 si regulile obligatorii din [Bune practici](Docs/arhitectura/bune-practici/BUNE_PRACTICI.md). Pastreaza distinctia obligatoriu/recomandat si validat/propus/de facut.
- Deciziile explicite validate si specificatiile detaliate prevaleaza fata de schita initiala. Pentru contradictii ramase sau decizii nespecificate, cere clarificare inainte de implementarea afectata. Nu inventa aprobari; documenteaza exceptiile aprobate.
- Pentru legislatie, scheme si termene fiscale, verifica sursele oficiale actuale inainte de implementare; documentatia proiectului nu inlocuieste aceasta verificare.

## Invariante

- Monolit modular on-premise, Windows Server, o baza SQL Server per client/grup; izolare pe firma prin `CompanyId`, nu SaaS multi-tenant.
- .NET 10, MediatR, Dapper + proceduri stocate, DbUp, SQL Server 2022+, React + TypeScript ([Stack tehnologic](Docs/arhitectura/07-stack-tehnologic/STACK_TEHNOLOGIC.md)). Fara EF Core/ORM, Blazor, microservicii sau broker extern adaugat implicit.
- Modulele detin schemele SQL; acces intre module numai prin `.Contracts`/evenimente. Exceptii: raportare read-only prin view-uri dedicate `rpt`; citirea in SQL a tabelelor `core` din lista inchisa din [Nucleu §7](Docs/arhitectura/02-module-principale/01-nucleu/NUCLEU.md) (decizia D1, 13.12.2026), fara scriere in `core` in afara seed-urilor de catalog. Numai Finante genereaza note contabile.
- Document validat = imutabil; corectie prin storno. Respecta perioadele inchise, permisiunile si licenta pe server. Documentul, numerotarea fiscala, outbox-ul si auditul participa la aceeasi tranzactie; consumatorii sunt idempotenti.
- Bani/cantitati/cursuri: `decimal`, precizie prin `IPrecisionService`, nu `float`/`double`. Fiscalul este configurabil si versionat, nu hardcodat.
- Collation fix `Latin1_General_100_CS_AS_SC_UTF8`; identificatori si coduri tehnice cu majuscule exacte.
- ASP.NET Core Identity cu cookie in `Erp.Host`, store-uri Dapper, chei API pentru conturi tehnice/POS; fara Duende, OpenIddict sau server de identitate separat.

## Consum minim de tokeni

- Optimizeaza explicit pentru consumul minim de tokeni compatibil cu o solutie corecta si verificata. Nu elimina verificari, protectii sau cerinte pentru a economisi context.
- Incarca progresiv: cerinta -> fisiere relevante -> sectiuni necesare. Cauta intai titluri, simboluri sau ID-uri de reguli; citeste intervale delimitate, nu intregul depozit.
- Nu incarca preventiv toate documentele, instructiunile, skill-urile, imaginile sau machetele. Exceptie: specificatia installer-ului cere citire integrala inainte de codul installer-ului.
- Refoloseste contextul deja citit; reciteste numai dupa modificari sau pentru o verificare concreta. Grupeaza citirile independente; limiteaza rezultatele cautarilor si ale comenzilor.
- Lucreaza direct implicit. Subagenti doar pentru munca substantiala independenta, cu obiectiv limitat; fara delegari/revizuiri repetitive si fara modele impuse in configurari.
- Foloseste skill-ul potrivit numai la sarcina lui. Raspunde concis: schimbari, verificari efective, blocaje; fara reproducerea documentelor sau jurnalelor complete.

## Lucru si verificare

- Aplica numai instructiunile relevante din [ghidul de configurare](.github/README.md); daca mediul nu le incarca automat, citeste manual fisierul corespunzator. Nu urma recursiv toate linkurile.
- Modificari mici, reutilizare inainte de abstractizare, fara modificari colaterale. Pastreaza lucrul existent al utilizatorului. **Livrare la terminarea fiecarui task (permisiune permanenta a responsabilului proiectului, 09.12.2026):** dupa verificarile trecute, fara a mai cere confirmare: commit (`GIT-02`), push pe `main` si `build/eod.ps1 -Message "<rezumat>"`; fara fisiere cu secrete si fara `--no-verify`. `GIT-06` (kit la cerere, decizia responsabilului proiectului din 09.12.2026): livrarea unui task nu construieste kit si nu pune tag; kitul de testare, cu tag si cu integrarea SQL completa inaintea lui, se face **numai la cererea explicita** a responsabilului proiectului, cu `build/eod.ps1 -Message "<rezumat>" -Kit` ([ghid, 3.5](Docs/arhitectura/08-instalare-actualizare/GHID_INSTALARE_ACTUALIZARE.md)).
- **Lucru autonom pe mai multi pasi** (de exemplu „lucreaza autonom de la pasul 1 la pasul 10”): procedura [erp-autonomous](.github/skills/erp-autonomous/SKILL.md). Fiecare pas se livreaza separat cu `build/eod.ps1`, fara kit si tag; inainte de pasul urmator asteapta si raporteaza integrarea SQL (`artifacts/test-sql/integrare.json`; daca a picat, repara intai), fara alte compilari sau teste cat ruleaza (pragurile de timp). Kitul numai daca cererea il numeste: o data, la final, cu `-Kit`.
- **Ce a ramas de facut se verifica tot timpul** (decizia responsabilului proiectului, 10.12.2026), ca nimic sa nu ramana nefacut. Inainte de fiecare pas si la livrarea lui, citeste lista „Ramase de facut” a partii (de exemplu sectiunea 5 din planul modulului) si actualizeaz-o: punctele inchise se scot sau se marcheaza cu pasul care le-a facut; punctele noi se adauga cu pasul in care intra; punctul mutat intr-un pas propriu apare in tabelul pasilor, nu si in lista. Un punct deschis nu ramane doar in notele pasilor, in jurnale sau in conversatie. Raportul final al pasului spune ce a ramas.
- Nu expune secrete sau date personale in cod, jurnale ori rezultate. Nu inghiti erori si nu raporta succes neverificat.
- Ruleaza cea mai mica verificare existenta care acopera schimbarea; extinde numai justificat. Nu inventa comenzi, proiecte sau teste. Raporteaza explicit verificarile imposibile; nu instala infrastructura doar pentru a simula succesul.
- Actualizeaza documentatia direct afectata. Comunica in romana; UI in romana cu diacritice si resurse de traducere, identificatori conform documentatiei.
