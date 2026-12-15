# Bune practici · Numerotarea documentelor (hartă)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: orice document care primește număr dintr-o serie, fiscală sau internă.
- Reguli legate: principiul P8 (numărul se alocă în tranzacția documentului); concurența din [hartă](Concurrency.md).

Fișierul nu are reguli proprii: arată ce reguli se aplică temei, ce cere legea și unde e specificația (decizia DS3). Regulile candidate scoase din cod stau în [raportul pasului T7](../RAPORT-DOMENIU-ERP.md) până le confirmă Aurelian.

## Reguli care se aplică

| Regulă | Ce cere | Unde e definită |
| --- | --- | --- |
| `TST-05` | Test de concurență pentru numerotare | [Teste](../02_CSharp/Testing.md) |
| `SP-03` | Tranzacția documentului o deține pipeline-ul, deci numărul se anulează odată cu documentul | [Tranzacții și erori](../01_SQLServer/Transactions_ErrorHandling.md) |
| `SP-16` | Rândul seriei se blochează la citirea care precede actualizarea | [Tranzacții și erori](../01_SQLServer/Transactions_ErrorHandling.md) |
| `SP-21` | Jurnalele fiscale nu se modifică și nu se șterg | [Securitatea bazei](../01_SQLServer/Security.md) |

## Ce cere legea (surse din [SURSE.md](../SURSE.md), citite pe 15.12.2026)

| Sursă | Cerința | Cum răspunde specificația |
| --- | --- | --- |
| `CF-319`, alin. (20) lit. a) | Factura are un număr de ordine, în baza uneia sau mai multor serii, care o identifică în mod unic | Seria și numărul din `NumberSeries`; index unic pe firmă, serie și număr |
| `OMFP-2634`, pct. 24 | Numărul sau seria e secvențial(ă), stabilit(ă) de entitate, ținând cont de gestiuni, puncte de lucru, sucursale | Serie separată pe punct de lucru (`BranchId`); numere consecutive, fără goluri (criteriile A2 și A3) |
| `OMFP-2634`, pct. 24 | Pentru fiecare exercițiu financiar se stabilește numărul sau seria de la care se emite primul document | `Year` și `NextNumber` pe serie; seria anului nou se creează la prima validare |
| `OMFP-2634`, pct. 24 | Persoanele care alocă și gestionează numerele se numesc prin decizie internă scrisă | Organizatoric, în afara aplicației; în aplicație, permisiunea de configurare a seriilor |

## Unde e specificația

| Subiect | Loc |
| --- | --- |
| `NumberSeries`: câmpuri, serie fiscală, serie pe punct de lucru | [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md), secțiunea 3.5 |
| Alocarea numărului la validare (`INumberSeriesService.NextAsync`, `core.usp_NumberSeries_Next`) | Nucleu, secțiunea 4.2 |
| Criteriile A2 (1.000 de documente, 2 utilizatori, fără goluri) și A3 (rollback fără gol) | Nucleu, secțiunea 12 |
| Aceeași serie și același număr la retrimiterea e-Factura | [Vânzări V5](../../02-module-principale/03-vanzari/V5-FACTURARE.md), secțiunea 3.7 |
