# Bune practici · Jurnalul de audit (hartă)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: orice comandă care schimbă date de business, tabelele de audit și de istoric, citirea datelor personale.
- Reguli legate: principiul P5 (tot ce se schimbă lasă urmă) și P8 (documentul, outbox-ul și auditul se salvează împreună).

Fișierul nu are reguli proprii: arată ce reguli se aplică temei și unde e specificația (decizia DS3). Regulile candidate scoase din cod stau în [raportul pasului T7](../RAPORT-DOMENIU-ERP.md) până le confirmă Aurelian.

## Reguli care se aplică

| Regulă | Ce cere | Unde e definită |
| --- | --- | --- |
| `SQL-19` | Coloanele `CreatedAt`, `CreatedBy`, `ModifiedAt`, `ModifiedBy` pe orice tabelă de business | [Chei, constrângeri și audit](../01_SQLServer/DatabaseDesign.md) |
| `SP-21` | Tabelele de audit și jurnalele fiscale refuză `UPDATE` și `DELETE` prin trigger | [Securitatea bazei](../01_SQLServer/Security.md) |
| `NET-04` | Comanda care schimbă date de business declară auditul (`[Audited]`) | [Structură și contracte](../02_CSharp/Architecture.md) |
| `SEC-03` | Citirea datelor personale cere permisiune dedicată și se jurnalizează | [Securitate](../02_CSharp/Security.md) |
| `SQL-20` | Ce a fost folosit nu se șterge fizic, deci urma rămâne | [Documente validate](Posting_Immutability.md) |

## Unde e specificația

| Subiect | Loc |
| --- | --- |
| `AuditEntry`: câmpuri, doar adăugare, legarea generică prin `EntityType` + `EntityId` | [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md), secțiunile 2 și 3.5 |
| `AuditBehavior` în pipeline: pasul 8, în tranzacția comenzii | Nucleu, secțiunea 4.1 |
| Istoricul stărilor documentelor (`DocumentStatusLog`, `IDocumentStatusLog`) | Nucleu, secțiunea 3.6.3 |
| Contractele `IAuditWriter` și `AuditedAttribute` | Nucleu, secțiunea 6 |
| Cât se păstrează jurnalul (10 ani pentru documentele contabile și fiscale) | Nucleu, secțiunea 4.9 |
