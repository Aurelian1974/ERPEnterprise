# Bune practici · Concurență (hartă)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: editarea aceluiași rând de doi utilizatori, numerotare, stoc, solduri, outbox, comenzi retrimise.
- Reguli legate: principiul P8 (o singură tranzacție pe comandă); numerotarea din [hartă](Document_Numbering.md).

Fișierul nu are reguli proprii: arată ce reguli se aplică temei și unde e specificația (decizia DS3). Regulile candidate scoase din cod stau în [raportul pasului T7](../RAPORT-DOMENIU-ERP.md) până le confirmă Aurelian.

## Reguli care se aplică

| Regulă | Ce cere | Unde e definită |
| --- | --- | --- |
| `SQL-11` | `RowVersion` pe orice tabelă editabilă din interfață | [Tipuri de date](../01_SQLServer/DataTypes.md) |
| `SP-16` | Citirea care precede o actualizare blochează rândul; ordinea de blocare e mereu aceeași | [Tranzacții și erori](../01_SQLServer/Transactions_ErrorHandling.md) |
| `SP-17` | Deadlock-ul și expirarea de blocare se reîncearcă de 3 ori în pipeline | [Tranzacții și erori](../01_SQLServer/Transactions_ErrorHandling.md) |
| `SP-18` | Concurența la editare se verifică prin `RowVersion` | [Tranzacții și erori](../01_SQLServer/Transactions_ErrorHandling.md) |
| `SP-22` | Mutarea în masă exclude rândurile care ar intra în conflict cu un index unic | [Tranzacții și erori](../01_SQLServer/Transactions_ErrorHandling.md) |
| `NET-07` | Toate apelurile folosesc conexiunea și tranzacția curentă din `IDbSession` | [Acces la date](../02_CSharp/DataAccess.md) |
| `NET-22` | Consumatorii de evenimente lucrează în tranzacția dispecerului | [Acces la date](../02_CSharp/DataAccess.md) |
| `TST-05` | Teste de concurență pentru numerotare, stoc, solduri, outbox | [Teste](../02_CSharp/Testing.md) |

## Unde e specificația

| Subiect | Loc |
| --- | --- |
| Pipeline-ul comenzilor: tranzacția, idempotența, reîncercarea | [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md), secțiunea 4.1 |
| Serializarea pe rândul seriei la numerotare | Nucleu, secțiunea 4.2 |
| Outbox: livrare o singură dată, consumatori idempotenți | Nucleu, secțiunea 4.5 |
| Cazurile limită comune | Nucleu, secțiunea 4.6 |
| Criteriile A2 (numerotare concurentă), A8 (efect unic după oprire), A16 (retrimiteri cu aceeași cheie) | Nucleu, secțiunea 12 |
