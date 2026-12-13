# ERP · 02.15 Mijloace fixe și obiecte de inventar · M6 Obiecte de inventar în folosință: dare, transfer, restituire, casare, fișa pe persoană, predarea la plecare

27 noiembrie 2026 · Aurelian · **✓ Aprobat autonom (27.11.2026)** (lucru autonom cerut de Aurelian; deciziile 1–10 adoptate pe recomandare). A șasea din cele 7 părți ale modulului 02.15. Fișa obiectelor de inventar e în această parte, la cererea lui Aurelian (27.11.2026).

Schema `fa`, prefix `Erp.FixedAssets`, erorile M6 în plaja `65750–65849`. Această parte acoperă **evidența obiectelor de inventar după ce au ieșit din magazie**: darea în folosință (generată din bonul de consum al Stocurilor), evidența pe persoană și pe locație ținută extrabilanțier în `8035`, transferul între persoane, restituirea, casarea și lipsa, **fișa obiectelor de inventar pe persoană**, **lista de predare la plecarea angajatului** (care adună mijloacele fixe și obiectele de inventar ale persoanei) și evidența bunurilor terților folosite de firmă (luate cu chirie sau în leasing operațional). Documente părinte: [M1](M1-CONFIGURARE.md) §3.2 (tranzacțiile `OBF`, `OBT`, `OBR`, `OBC`), §3.4 (pragul), §3.11 (setările `InUseTracking`, `AutoInUseFromStockIssue`, `InUseIndividualNumbers`); [Stocuri S2](../05-stocuri/README.md) (bonul de consum); [M4](M4-OPERATII.md) (locul mijloacelor fixe); [M5](M5-IESIRI.md) (imputarea). Reguli de cod: [Bune practici](../../bune-practici/BUNE_PRACTICI.md).

**Ce trebuie știut înainte de citire (context autonom):**

- Produs ERP on-premise, SQL Server case sensitive (`SQL-21`), .NET 10 + MediatR, Dapper și proceduri stocate, **fără ORM**, fără componente plătite.
- **Obiectul de inventar** e un bun cu valoarea de intrare sub prag (5.000 lei din 27.11.2026, `fa.AssetThreshold`, M1 §3.4) sau cu durată de folosință sub un an, cumpărat ca articol de stoc (`core.Item` cu `ItemType` = obiect de inventar). Cât stă în magazie e **stoc** (`303`, Stocuri). La darea în folosință, **bonul de consum S2** îl scoate din stoc pe cheltuială (`603` = `303`), iar M6 deschide **evidența de folosință**: cine îl are, unde, de când, cu ce valoare, ținută extrabilanțier în debitul `8035` „Alte valori în afara bilanțului” (analitic „Obiecte de inventar în folosință”).
- **Obiectele în folosință nu mai sunt stoc** (decizia confirmată pe 27.11.2026): nu apar în stocuri, nu se rezervă, nu se vând din stoc. Restituirea nu le readuce în stoc (ar trebui reevaluate și recontabilizate), ci le mută în evidența de folosință pe o **locație de depozitare** fără persoană („Magazie obiecte folosite”), de unde pot fi date din nou.
- Evidența e **pe articol, persoană, locație și cantitate** (implicit) sau **pe bucată**, cu număr individual (setarea `InUseIndividualNumbers` sau grupele cu `TrackSerialNumber`, M1 §3.8). Valoarea pe unitate e costul de ieșire din bonul de consum (CMP sau FIFO din S2).
- **Ce NU face M6:** nu face ieșirea din stoc și nota `603` = `303` (S2); nu calculează reținerea pe salariu (02.11, viitor); nu ține mijloace fixe (M2–M5), dar le citește pentru fișa pe persoană și pentru predarea la plecare.

## 1. Scop și perimetru

| Zonă | Ce face M6 | Ce NU face (și cine face) |
| --- | --- | --- |
| Dare în folosință | Din bonul de consum S2 (automat sau din lista „De dat în folosință”), din trecerea unui mijloc fix în OB (M5) sau la preluarea inițială | Ieșirea din stoc (S2) |
| Evidență | Pe persoană, locație, centru de cost; cantitate, valoare, data dării; număr individual opțional | Contabilizarea cheltuielii (S2 → C2) |
| Mișcări | Transfer între persoane și locații, restituire în depozitarea de obiecte folosite, redare în folosință | Mutarea mijloacelor fixe (M4) |
| Ieșiri | Casare cu comisie și materiale recuperate; lipsă (imputată sau nu) | Intrarea deșeurilor în stoc (S2, prin port) |
| Fișe | Fișa obiectelor de inventar pe persoană și pe locație, tipăribilă, cu semnătura de primire | — |
| Plecarea angajatului | Lista de predare: mijloace fixe (M4) și obiecte de inventar (M6), rezolvarea fiecărei poziții, imputările, documentul pentru lichidare | Lichidarea salarială (02.11) |
| Bunuri ale terților | Evidența bunurilor luate cu chirie, în leasing operațional, în custodie sau comodat (`8031`, `8033`), pe persoană și locație, pentru inventariere | Contractul și plățile (A, F) |

## 2. Model de domeniu

```
 fa.InUseRecord (poziția de evidență: articol × persoană × locație × lot de dare, cantitate curentă, valoare unitară)
   ├─ creată de fa.InUseIssue (OBF) ← bonul de consum S2 (prin IInUseIssuePort) · IMF-OB (M5) · OBF-INI
   ├─ mișcată de fa.InUseTransfer (OBT) · fa.InUseReturn (OBR)
   └─ închisă de fa.InUseWriteOff (OBC: casare, lipsă)
 fa.InUseMovement (jurnalul: fiecare document scrie rânduri cu cantitate și valoare, + / −)
 fa.EmployeeHandover (PLP, predarea la plecare) ── fa.EmployeeHandoverItem × N (mijloc fix sau poziție OB → rezolvare)
 fa.ThirdPartyAsset (bun al terților în folosința firmei: contract, proprietar, valoare declarată, loc, persoană)
```

Reguli de business:

1. **Poziția de evidență** (`fa.InUseRecord`) e unitatea urmărită: un articol dat unei persoane (sau unei locații fără persoană), dintr-un document de dare, cu cantitatea curentă și valoarea unitară de la dare. Pe bucată, cantitatea e 1 și poziția are numărul individual (`OB 000731`).
2. **Jurnalul e sursa** (`fa.InUseMovement`): cantitatea și valoarea curentă se calculează din mișcări (vedere indexată, ca la mijloacele fixe). Soldul extrabilanțier `8035` = suma valorilor curente (concordanța `IN_USE` din C3).
3. **Contarea extrabilanțieră doar la intrarea și la ieșirea din evidență**: darea în folosință publică `ObiectInventarDatInFolosinta` (debit `8035`), casarea și lipsa publică `ObiectInventarScosDinFolosinta` (credit `8035`). Transferul și restituirea nu schimbă soldul (doar analiticul pe persoană, dacă firma îl folosește, setarea `InUsePersonAnalytics`).
4. **Un obiect în folosință are mereu un loc**: persoană + locație, sau doar locație (sală de ședințe, depozitarea de obiecte folosite). Persoana trebuie să fie angajat activ sau colaborator (`65752`).
5. **Obiectele unui angajat care pleacă se rezolvă toate** înainte de închiderea listei de predare (`65760`): restituite, transferate succesorului, lăsate pe locație, imputate sau casate.

## 3. Entități și documente

### 3.1 Darea în folosință (`fa.InUseIssue`, `OBF`)

**Din bonul de consum** (`OBF-BC`): liniile bonului S2 cu articole de tip obiect de inventar au, pe lângă gestiunea de ieșire, **persoana primitoare** sau **locația** (câmpuri noi pe linia bonului, precizare S2). La validarea bonului, S2 apelează `IInUseIssuePort.IssueFromStockAsync` în aceeași tranzacție SQL (cu `AutoInUseFromStockIssue = 1`) și M6 creează `OBF` validat cu câte o poziție pe linie (sau pe bucată, cu număr individual). Fără setare, liniile ajung în lista **„De dat în folosință”**, de unde administratorul de patrimoniu alege persoana și validează.

**Preluarea inițială** (`OBF-INI`): import CSV la implementare (articol, persoană, locație, cantitate, valoare unitară, data dării), cu verificarea totalului față de soldul `8035` din balanța de deschidere.

**Din mijloc fix** (`IMF-OB`, M5): poziție cu valoarea de intrare a fișei, persoana și locul de pe fișă.

### 3.2 Transferul și restituirea (`OBT`, `OBR`)

- **Transfer** (`OBT-MAN`): de la o persoană sau locație la alta, pe poziții și cantități (o poziție se poate împărți). Predătorul și primitorul pot confirma în aplicație (ca la bonul de mișcare M4).
- **Restituire** (`OBR-MAN`): poziția se mută la o locație de depozitare marcată `IsInUseStorage` (de exemplu „Magazie obiecte folosite Cluj”), fără persoană, cu starea obiectului (bun, uzat, defect). De acolo se redă în folosință printr-un transfer sau se casează.

### 3.3 Casarea și lipsa (`fa.InUseWriteOff`, `OBC`)

- **Casare** (`OBC-MAN`): poziții și cantități, comisia (ca la M5), motivul, procesul-verbal (formularul de scoatere din folosință, OMFP 2634); materialele recuperate intră în stoc prin același port S2 ca la mijloacele fixe (`NIR-REC`, `3028` = `7588`). Credit `8035`.
- **Lipsă** (`OBC-LIP`, tranzacție nouă, generată din inventarierea M7 sau din predarea la plecare): imputată (`4282` = `7581` + `4427`, cu evenimentul `ImputareInregistrata`, ca la M5) sau neimputabilă (semnal pentru ajustarea TVA dedus către C4). Credit `8035`. Nu există cheltuială nouă: costul a fost deja recunoscut la dare.

### 3.4 Fișa obiectelor de inventar pe persoană

Raport tipăribil (QuestPDF) pentru o persoană sau o locație, la o dată: pozițiile în folosință (articol, număr individual, cantitate, valoare unitară, data dării, documentul), mișcările dintr-o perioadă și, opțional, mijloacele fixe în responsabilitatea persoanei (din M4). Are rânduri de semnătură (predat, primit). Poate fi trimisă persoanei pentru confirmare în aplicație (o confirmare pe an, folosită la inventariere, M7).

### 3.5 Predarea la plecare (`fa.EmployeeHandover`, `PLP`)

Deschisă automat când HR (02.11, viitor) înregistrează data de încetare, sau manual de administratorul de patrimoniu. Conține toate pozițiile persoanei: **mijloacele fixe** în responsabilitatea ei (`IAssetPlacementQuery.GetByEmployeeAsync`, M4) și **obiectele de inventar** în folosință. Pentru fiecare poziție se alege rezolvarea:

| Rezolvare | Document generat |
| --- | --- |
| Predat succesorului | `BMF` (mijloc fix, M4) sau `OBT` (obiect de inventar) |
| Restituit | `BMF` către locația de depozitare a bunurilor / `OBR` |
| Rămâne pe locație | `BMF` / `OBT` fără persoană |
| Lipsă imputată | `IMF-LIP` (M5) / `OBC-LIP`, cu suma de reținut |
| Casat (uzat) | `IMF-CAS` / `OBC-MAN`, cu comisia |

La închidere, documentul are toate pozițiile rezolvate și documentele validate (`65760`), totalul imputat și semnăturile. Publică `PredareLaPlecareInchisa` v1 cu suma de reținut, folosită de lichidarea salarială (02.11) sau de o factură de imputare (V5, pentru colaboratori).

*Precizare 5.1 (13.12.2026):* un bun dat persoanei după deschiderea predării se adaugă pe predarea deschisă (acțiunea „Adaugă bunurile primite”, `fa.usp_EmployeeHandover_Refresh`), fără anulare și redeschidere: mijlocul fix fără poziție în curs, diferența de cantitate și de valoare la obiectul de inventar, bunul terților fără poziție. O poziție e în curs cât timp nu are document validat. Închiderea refuză predarea cu bunuri neadăugate (`65765`). La restituire, ecranul oferă numai locațiile de depozitare a bunurilor folosite (`IsInUseStorage`), la mijloacele fixe și la obiectele de inventar (și în „Mișcări în folosință”).

*Precizare D1 (13.12.2026; decizia responsabilului proiectului, plan 5.3, punctul 1), reținerea din salariu la plecare:* suma imputată rămâne fără TVA. Când predarea are sume imputate persoanei, închiderea cere temeiul reținerii (`WithholdingBasis`, `65766`): 1 acordul scris al angajatului, atașat pe predare; suma de reținut e plafonată la echivalentul a 5 salarii minime brute pe țară de la data plecării (Codul muncii art. 254 alin. (4)); 2 titlul executoriu (art. 169 alin. (2)), atașat, toată suma; 3 fără reținere din salariu (recuperarea pe altă cale), zero. Documentul se atașează din ecran (`/handovers/{id}/attachments`, `core.Attachment`); fără el închiderea e refuzată (`FA_HANDOVER_AGREEMENT_MISSING`). Salariul minim brut e versionat pe dată, pe firmă, cu actul normativ, ca pragul de capitalizare (`fa.MinimumGrossWage`, migrarea `2026.12.259`, Configurare › Mijloace fixe), până la modulul 02.11; lipsa lui la data plecării refuză închiderea cu acord (`65768`). `PredareLaPlecareInchisa` poartă și suma de reținut și temeiul (`WithholdingAmount`, `WithholdingBasis`, câmpuri opționale ale v1). Ajustarea TVA-ului dedus la lipsă (`635` = `4426`) și setarea „suma imputată include TVA-ul ajustat” rămân în plan (5.1, D1b).

### 3.6 Bunurile terților (`fa.ThirdPartyAsset`)

Evidență fără valoare în bilanț, pentru bunuri care nu sunt ale firmei dar stau la ea: luate cu chirie sau în leasing operațional (`8031`), primite în custodie sau comodat (`8033`), echipamente de la furnizori (de exemplu automat de cafea, frigider de la distribuitor). Câmpuri: proprietarul (partener), contractul (număr, perioadă, link spre contractul de achiziții A1 dacă există), valoarea declarată, contul extrabilanțier, locul și persoana, numărul de inventar opțional (seria `InUseRecordNumber`). Intrarea și ieșirea publică evenimente extrabilanțiere; apar la inventariere (M7) în liste separate și în predarea la plecare.

## 4. Fluxuri principale

### 4.1 Monitoare date în folosință din bonul de consum

`BC 7712` din 24.11.2026 (S2, Magazie Cluj): 3 monitoare Dell P2425, 1.240,00 lei fiecare (sub pragul de 5.000 lei, articol de tip obiect de inventar), date lui Carmen Nistor, Ion Popescu și Sorina Munteanu (câte unul, persoana pe linia bonului). La validarea bonului: S2 contează `603` = `303` 3.720,00; M6 creează `OBF 000214` (`OBF-BC`) cu 3 poziții și publică `ObiectInventarDatInFolosinta`: debit `8035` 3.720,00. Fiecare persoană vede monitorul în „Bunurile mele” și confirmă primirea.

### 4.2 Fișa lui Mihnea Pavel

Mihnea Pavel (specialist vânzări, Cluj) are la 31.12.2026: monitorul Dell P2425 (1.240,00), telefonul Samsung Galaxy A55 `OB 000731` (1.890,00), scaunul ergonomic (1.450,00), căștile Jabra Evolve2 (320,00), geanta de laptop (180,00) și, ca mijloc fix, videoproiectorul MF 000402 din sala de ședințe. Total obiecte de inventar: 5.080,00 lei în `8035`.

### 4.3 Predarea la plecare

Mihnea Pavel pleacă pe 31.12.2026. `PLP 000009` se deschide pe 15.12 din data de încetare: 5 obiecte de inventar și 1 mijloc fix.

| Poziție | Rezolvare | Document |
| --- | --- | --- |
| Monitor Dell P2425 | Predat succesoarei, Ana Dobre | `OBT 000088` |
| Telefon Samsung A55 `OB 000731` | Restituit în „Magazie obiecte folosite Cluj”, stare bună | `OBR 000041` |
| Scaun ergonomic | Rămâne pe locație (Birou Cluj, etaj 2) | `OBT 000089` |
| Căști Jabra Evolve2 | Lipsă, imputată 320,00 + TVA 67,20 | `OBC 000019` (`OBC-LIP`) |
| Geanta de laptop | Casată (uzată) | `OBC 000020` |
| Videoproiector MF 000402 | Lipsă la inventar, imputat 2.100,00 + TVA 441,00 | `IMF 000034` (M5) |

La închidere: total de reținut 2.928,20 lei (2.420,00 + TVA 508,20), evenimentul `PredareLaPlecareInchisa` și fișa de predare tipărită, semnată de Mihnea Pavel și de Paul Constantin.

### 4.4 Cazuri limită

| Caz | Comportament |
| --- | --- |
| Bon de consum cu obiecte de inventar fără persoană și fără locație | Validarea bonului în S2 e refuzată dacă `AutoInUseFromStockIssue = 1` (`65751`, ridicată prin port); altfel liniile ajung în „De dat în folosință” |
| Stornarea bonului de consum | Stornează darea în folosință prin port, dacă pozițiile nu au fost mișcate între timp (`65780`) |
| Obiect restituit, redat altei persoane | Transfer din locația de depozitare; valoarea și data inițială a dării rămân |
| Angajat cu poziții nerezolvate la data plecării | Lista rămâne deschisă și apare în tabloul de bord al administratorului; HR vede alerta |
| Articol trecut peste prag după majorarea prețului | Rămâne obiect de inventar (încadrarea se face la intrare, după pragul de atunci, M1 §3.4) |
| Obiect cu număr individual mutat parțial | Nu există: pe bucată cantitatea e 1 |

## 5. Evenimente

| Eveniment | Direcție | Conținut | Consumatori |
| --- | --- | --- | --- |
| `ObiectInventarDatInFolosinta` v1 | Publicat | Pozițiile, persoanele, valorile; `Accounting` extrabilanțier (`InventoryObjectInUse`, debit) | C2 (nota extrabilanțieră), C3 (`IN_USE`) |
| `ObiectInventarScosDinFolosinta` v1 | Publicat | Casare sau lipsă; `Accounting` (credit `8035`; la lipsă imputată și `4282` / `7581` / `4427`) | C2, C4 (TVA), C3 |
| `ObiectInventarMutat` v1 | Publicat | Transfer sau restituire; `Accounting` numai cu analiticul pe persoană (`8035` credit pe vechiul deținător, debit pe cel nou) | C2, M7, 02.11 |
| `PredareLaPlecareInchisa` v1 | Publicat | Persoana, pozițiile, suma de reținut | 02.11 HR (viitor), F (creanța) |
| `AngajatIncetare` v1 | Consumat (viitor, de la 02.11) | Persoana, data încetării | Deschide `PLP` |
| `BonConsumValidat` (linii OB) | Consumat, sincron prin port | — | Creează `OBF-BC` |

## 6. Contracte publice (`Erp.FixedAssets.Contracts`, partea M6)

```csharp
public interface IInUseIssuePort
{
    /// Apelat de Stocuri (S2) în tranzacția SQL de validare a bonului de consum; aruncă BusinessRuleException 65751 dacă o linie OB nu are persoană sau locație.
    Task<long?> IssueFromStockAsync(InUseFromStockRequest request, IDbTransaction tx, CancellationToken ct);
    Task ReverseAsync(long stockIssueId, IDbTransaction tx, CancellationToken ct);
}
public sealed record InUseFromStockRequest(int CompanyId, long StockIssueId, DateOnly IssueDate, IReadOnlyList<InUseFromStockLine> Lines);
public sealed record InUseFromStockLine(long StockIssueLineId, int ItemId, decimal Quantity, decimal UnitCost,
    int? EmployeeId, int? LocationId, int? CostCenterId);

public interface IInUseQuery
{
    /// Folosit de 02.11 HR (fișa angajatului), de portalul „Bunurile mele” și de M7.
    Task<IReadOnlyList<InUsePositionDto>> GetByEmployeeAsync(int employeeId, DateOnly date, CancellationToken ct);
}
public sealed record InUsePositionDto(long InUseRecordId, string? IndividualNumber, int ItemId, string ItemName,
    decimal Quantity, decimal UnitValue, int? LocationId, DateOnly IssuedOn);
```

## 7. Schema SQL `fa` (partea M6)

| Tabel | Cheie primară | Chei unice / străine | Indecși |
| --- | --- | --- | --- |
| `fa.InUseRecord` | `Id bigint` | FK `CompanyId`, `ItemId`, `EmployeeId NULL`, `LocationId`, `IssueId`; UX `(CompanyId, IndividualNumber) WHERE IndividualNumber IS NOT NULL`; `CHECK (EmployeeId IS NOT NULL OR LocationId IS NOT NULL)` | `(EmployeeId) INCLUDE (ItemId, LocationId)`, `(LocationId)` |
| `fa.InUseMovement` | `Id bigint` | FK `InUseRecordId`; `DocumentType` + `DocumentId`; `QuantityDelta`, `ValueDelta` | `(InUseRecordId, MovementDate)`; vedere indexată `fa.vw_InUseBalance` |
| `fa.InUseIssue` · `fa.InUseTransfer` · `fa.InUseReturn` · `fa.InUseWriteOff` (+ linii) | `Id bigint` | UX `(CompanyId, NumberKey)`; FK `TransactionTypeId`; `SourceStockIssueId NULL` | `(CompanyId, DocumentDate)` |
| `fa.EmployeeHandover` · `fa.EmployeeHandoverItem` | `Id bigint` | UX `(EmployeeId) WHERE Status IN (1,2)`; pe item FK `AssetId NULL` sau `InUseRecordId NULL` (`CHECK` exact unul), `Resolution`, `ResolutionDocumentId` | — |
| `fa.ThirdPartyAsset` | `Id bigint` | FK `OwnerPartnerId`, `LocationId`, `EmployeeId NULL`; `OffBalanceAccountCode` (`8031` / `8033`) | — |

**Erorile M6** (`65750–65849`):

| Cod | Nume | HTTP | Când |
| --- | --- | --- | --- |
| 65751 | `FA_INUSE_RECEIVER_REQUIRED` | 400 | Linie OB fără persoană și fără locație |
| 65752 | `FA_INUSE_PERSON_INACTIVE` | 409 | Persoana nu e angajat activ sau colaborator |
| 65753 | `FA_INUSE_ITEM_NOT_OB` | 400 | Articolul nu e de tip obiect de inventar |
| 65754 | `FA_INUSE_QTY_EXCEEDS` | 409 | Cantitatea transferată, restituită sau casată depășește cantitatea poziției |
| 65757 | `FA_INUSE_NOT_YOURS` | 409 | Confirmarea primirii de către un utilizator fără angajat sau pentru o poziție care nu e a lui (pasul M6.5) |
| 65760 | `FA_HANDOVER_OPEN_ITEMS` | 409 | Închiderea predării cu poziții nerezolvate sau documente nevalidate |
| 65761 | `FA_HANDOVER_EXISTS` | 409 | Persoana are deja o predare deschisă |
| 65762 | `FA_HANDOVER_DOCUMENT_MISMATCH` | 400 | Documentul legat de poziția predării nu o conține, nu se potrivește rezolvării sau e anulat ori stornat (pasul M6.6) |
| 65763 | `FA_HANDOVER_STATUS` | 409 | Predarea nu mai este deschisă (pasul M6.6) |
| 65764 | `FA_THIRD_PARTY_STATUS` | 409 | Bunul terțului nu mai este în evidență: restituit sau anulat (pasul M6.7) |
| 65765 | `FA_HANDOVER_NEW_ITEMS` | 409 | Persoana a primit bunuri după deschiderea predării; se adaugă înainte de închidere (pasul 5.1, 13.12.2026) |
| 65766 | `FA_HANDOVER_WITHHOLDING_BASIS` | 400 | Predarea cu sume imputate se închide numai cu temeiul reținerii (Precizare D1) |
| — | `FA_HANDOVER_AGREEMENT_MISSING` | 409 | Temeiul „acord scris” sau „titlu executoriu” fără documentul atașat pe predare (verificat în aplicație, Precizare D1) |
| 65768 | `FA_MINIMUM_WAGE_MISSING` | 409 | Salariul minim brut la data plecării nu e configurat (Precizare D1) |
| 65769 | `FA_MINIMUM_WAGE_DATE_CONFLICT` | 409 | Există deja un salariu minim de la aceeași dată (Precizare D1) |
| 65770 | `FA_INUSE_COMMITTEE_REQUIRED` | 400 | Casare fără comisie |
| 65780 | `FA_INUSE_REVERSE_BLOCKED` | 409 | Stornarea dării după mișcări ulterioare ale pozițiilor |
| 65790 | `FA_INUSE_OPENING_MISMATCH` | 400 | Preluarea inițială nu se potrivește cu soldul `8035` din balanța de deschidere (avertisment blocant, confirmabil cu motiv) |

## 8. Permisiuni și roluri

| Permisiune | Contabil mijloace fixe | Administrator patrimoniu | Responsabil de loc | Angajat (oricine) |
| --- | --- | --- | --- | --- |
| `FixedAssets.InUse.View` | ✓ | ✓ | ✓ (locațiile lui) | doar „Bunurile mele” |
| `FixedAssets.InUse.Issue` / `.Transfer` / `.Return` | ✓ | ✓ | ✓ (transfer în locațiile lui) | — |
| `FixedAssets.InUse.WriteOff` | ✓ | ✓ (ciornă) | — | — |
| `FixedAssets.InUse.ConfirmReceipt` | — | — | ✓ | ✓ (ale lui) |
| `FixedAssets.Handover.Manage` | ✓ | ✓ | — | — |
| `FixedAssets.ThirdParty.Manage` | ✓ | ✓ | — | — |

*Precizare D7 (13.12.2026, plan 5.3 punctul 7):* coloana „Angajat” e rolul livrat `ANGAJAT` („Angajat”, `05_Roles.sql`), cu numai `FixedAssets.InUse.ConfirmReceipt`: deschide „Bunurile mele” și confirmă primirile angajatului legat de utilizator (`ConfirmInUseReceipt` nu primește alt angajat), ca dovada să vină de la primitor, nu de la responsabil.

## 9. Cerințe legale și integrări

| Cerință | Ce înseamnă pentru M6 |
| --- | --- |
| OMFP 1802 | Obiectele de inventar pe `303`, trecute pe cheltuială la darea în folosință, cu evidența în folosință în conturile în afara bilanțului (`8035`); bunurile luate cu chirie în `8031`, cele primite în custodie în `8033` |
| Legea 82/1991, OMFP 2861/2009 (inventarierea) | Obiectele în folosință și bunurile terților se inventariază pe locuri și persoane (M7) |
| OMFP 2634/2015 | Bonul de consum (S2), fișa de evidență a obiectelor de inventar în folosință, procesul-verbal de scoatere din folosință |
| Codul muncii (răspunderea patrimonială) | Imputarea pe baza deciziei, cu acordul sau hotărârea necesară pentru reținere (02.11) |

**Precizări aplicate (27.11.2026):** S2 (linia bonului de consum cu `EmployeeId` / `LocationId` primitor pentru articolele de tip obiect de inventar; apelul `IInUseIssuePort` în tranzacția de validare; contul `8035` nu mai e trecut de modelul de contare al bonului, ci de evenimentul M6); Nucleu (locația cu `IsInUseStorage`; `ItemType` = obiect de inventar); C2 (cheile `InventoryObjectInUse`, `ThirdPartyAssetsRented` (`8031`), `ThirdPartyAssetsCustody` (`8033`)); C3 (concordanța `IN_USE`: soldul `8035` = evidența de folosință).

**Contul evidenței de folosință (decizia responsabilului proiectului, 12.12.2026):** `8035` „Stocuri de natura obiectelor de inventar date în folosință” (OMFP 1802: debit la darea în folosință, credit la scoaterea din folosință), în locul lui `8039` „Alte valori în afara bilanțului” din specificația inițială. Rolul livrat `InventoryObjectInUse` și contul implicit al modelelor `ObiectInventarDatInFolosinta`/`ObiectInventarScosDinFolosinta` trec pe `8035` prin seed-urile Finanțelor (`23`, `24`), și pe bazele existente; atribuirea proprie a unei firme rămâne neschimbată. O bază de test cu note deja pe `8039` își mută soldul cu o notă manuală (în afara bilanțului, partidă simplă), altfel concordanța `IN_USE` arată diferența.

**Precizări M6.1 (11.12.2026):** în Nucleu `ItemType` 9 „Obiect de inventar” (migrarea Core `2026.12.220`, care adaugă și `core.Location.IsInUseStorage`, bifa „Depozitare obiecte de inventar folosite” în fișa locației). Migrarea FA `2026.12.221`: `fa.InUseIssue` (antetul `OBF`, cu `SourceStockIssueId`/`SourceNumber` și `PostsOffBalance`), `fa.InUseIssueLine` (articolul, cantitatea, valoarea unitară și valoarea liniei, persoana, locația, centrul de cost; liniile cu același `SourceLineId` sunt o linie a bonului împărțită între primitori), `fa.InUseRecord` (poziția, cu numărul individual opțional), `fa.InUseMovement` (jurnalul: `ISSUE`, `TRANSFER_OUT/IN`, `RETURN_OUT/IN`, `WRITE_OFF`, `REVERSAL`), vederea indexată `fa.vw_InUseBalance` și setarea `InUsePersonAnalytics`. Pozițiile la o dată se calculează din jurnal (`fa.usp_InUseRecord_List`). Valoarea liniei manuale = cantitate × valoare unitară (`IPrecisionService`); la validare, cu numere individuale, fiecare bucată are valoarea unitară rotunjită, iar ultima preia diferența până la valoarea liniei; o cantitate fracționară e refuzată (`65755`). Darea din bonul de consum (`OBF-BC`) poartă nota `ObiectInventarDatInFolosinta` (componenta `InUseValue`, `8035` debit, centrul de cost al poziției; analiticul pe persoană numai când toate pozițiile documentului sunt ale aceluiași angajat); preluarea inițială (`OBF-INI`) se introduce manual și **nu are notă**: soldul `8035` vine din balanța de deschidere. „De dat în folosință” = ciornele cu linii fără persoană și fără locație; ciorna `OBF-BC` o creează Stocurile (portul, M6.2), iar pe ea se completează primitorii, articolele și valorile rămânând ale bonului. **Partida simplă în Finanțe:** conturile `IsOffBalance` (clasa 8) nu intră în echilibrul notei (motorul C2 și `fin.usp_JournalEntry_FirstError`, `51843`), iar totalurile notei (`TotalDebit`/`TotalCredit`) sunt ale conturilor de bilanț (`fin.usp_JournalEntry_Insert`, `_SaveDraft`, `_Repost`), conform OMFP 1802 (conturile în afara bilanțului, în partidă simplă). Erorile noi: `65750` starea documentului, `65751` linie fără primitor, `65752` angajat inactiv la data dării, `65753` articolul nu e obiect de inventar, `65755`, `65756` date invalide. Permisiunile M6 (8) și rolurile: Administratorul de patrimoniu are vederea, darea, transferul, restituirea, casarea, predarea la plecare și bunurile terților; Responsabilul de loc vederea, darea, transferul, restituirea și confirmarea primirii; Contabilul de mijloace fixe toate. Ecranele: „Obiecte în folosință” (m6-01, la data aleasă, pe persoană și locație, cu valoarea `8035`) și „Dare în folosință” (m6-02, lista cu „De dat în folosință”, ciorna, împărțirea liniei bonului, validarea), în secțiunea nouă „Obiecte de inventar” a meniului.

**Precizări M6.2 (11.12.2026):** portul `IInUseIssuePort` (`IssueFromStockAsync`, `ReverseAsync`) e definit în `Erp.Inventory.Contracts`, nu în contractele M6 (abatere de la secțiunea 6): consumatorul declară interfața, iar Mijloacele fixe o implementează (`InUseStockIssuePort`), ca la `IConstructionProjectCheck`, astfel încât Stocurile nu depind de M6. Migrarea Stocurilor `2026.12.222` adaugă pe `inv.StockDocumentLine` primitorul (`EmployeeId`) și locația primitoare (`LocationId`), păstrate numai pe bonul de consum și numai pentru articolele `ItemType` 9 (`54018` primitor din altă firmă). La validarea bonului, în aceeași tranzacție, portul preia liniile cu obiecte de inventar (fără liniile de investiție): valoarea = costul înregistrat pe linie, valoarea unitară rotunjită ca preț; fără tranzacția `OBF-BC` activă darea e refuzată. Cu `AutoInUseFromStockIssue` o linie fără primitor refuză bonul (`65751`) și `OBF` se validează imediat (pozițiile, numerele individuale, evenimentul cu nota `8035`); fără setare rămâne ciorna `OBF-BC` în „De dat în folosință”. Fără licența M6 sau cu `InUseTracking` = 0 portul nu face nimic. Stornarea bonului anulează ciorna sau stornează darea validată (`fa.usp_InUseIssue_Reverse`: mișcări `REVERSAL`, starea 8, evenimentul de stornare cu nota inversă), refuzată (`65780`) când pozițiile au orice altă mișcare decât darea proprie. În ecranul bonului de consum coloanele „Primitor” și „Locația primitoare” apar numai pe liniile cu obiecte de inventar; listele vin din organigramă și angajați (un utilizator fără drepturile Nucleului vede liste goale).

*Precizare 5.1 (13.12.2026, sesiunea 5, T3):* listele primitorilor nu mai cer drepturile Nucleului. Nucleul expune contractul `IOrganizationChoices` (angajații activi, numai identificator și nume, cu căutare prefix, și locațiile active ale firmei; procedurile `core.usp_EmployeeChoice_Search`, `core.usp_LocationChoice_List`), iar Stocurile îl folosesc în `GetReceiverChoices` (`GET /api/inventory/receivers`), cu dreptul `Inv.Consumption.Edit`. Mai mulți primitori pentru același obiect de inventar: butonul „Adaugă primitor” pune după linie o copie cu același articol, fără primitor și fără cantitate, iar utilizatorul împarte cantitatea; bonul admite același articol pe mai multe linii, iar darea automată păstrează fiecare linie cu primitorul ei (fără o tabelă de primitori pe linie). Pe bonul validat locația primitoare nu se mai poate schimba în ecran.

**Precizări M6.3 (11.12.2026):** transferul, restituirea, casarea și lipsa sunt un singur document, `fa.InUseOperation` cu liniile `fa.InUseOperationLine` (felul vine din comportamentul tranzacției: `OBT-MAN`, `OBR-MAN`, `OBC-MAN`, `OBC-LIP`), comisia `fa.InUseOperationMember` și recuperările `fa.InUseOperationRecovery` (migrarea `2026.12.223`), nu tabele separate pe fel (abatere de la secțiunea 7, aceeași formă pentru toate). Transferul și restituirea creează o poziție nouă (`ParentRecordId` = sursa, cu numărul individual al sursei; indexul unic al numărului e numai pe pozițiile rădăcină) cu mișcările `TRANSFER_OUT/IN` sau `RETURN_OUT/IN`; partea mutată are toată valoarea poziției când pleacă toată cantitatea, altfel valoarea proporțională rotunjită (restul rămâne pe sursă). Restituirea merge numai la o locație `IsInUseStorage`, fără persoană, cu starea (bun, uzat, defect). Casarea și lipsa scad poziția (`WRITE_OFF`) și poartă nota `ObiectInventarScosDinFolosinta` (`8035` credit cu valoarea, partidă simplă); lipsa imputată adaugă `4282`/`461` = `7581` cu suma imputată, **fără TVA**, ca la M5.6 (decizia 6 din această specificație cere TVA: contrazice normele aplicate la M5.6; rămâne propunere de confirmat), iar neimputabila și imputata cer ajustarea TVA dedus (marcaj pe eveniment). Evenimentul nou `ImputareObiectInventarInregistrata` (la validarea și stornarea lipsei imputate), pe lângă `ObiectInventarMutat` (fără notă) și `ObiectInventarScosDinFolosinta`. Casarea cere comisia (`65770`); materialele recuperate trec prin portul Stocurilor din M5.2 (`IRecoveredMaterialIntakePort`, `NIR-REC`), numai din API (ecranul nu le are încă). Stornarea pune mișcări `REVERSAL`; e refuzată (`65780`, `FA_INUSE_REVERSE_BLOCKED`, codul secțiunii 7) când pozițiile create de document au mișcări ale altor documente nestornate (un document ulterior stornat nu mai blochează; la fel la stornarea dării). `65754` cantitatea peste poziție (la dată și în total). Procesul-verbal de scoatere din folosință (PDF) pentru casare și lipsă. Concordanța C3 `IN_USE` e aria 9 („Obiecte de inventar în folosință”, rolul `InventoryObjectInUse`, fără cheie: soldul jurnalului față de soldul contului). Confirmarea primirii de către primitor intră în M6.5 („Bunurile mele”); reclasificarea analiticului `8035` pe persoană la transfer nu se face (analiticul e pe document, M6.1). Din 12.12.2026 (plan 5.1) angajatul e pe fiecare componentă a notei (`AccountingComponent.EmployeeId`, extensie a contractului C2 ca `PartnerId`, cu prioritate față de antet): `InUseValue` poartă deținătorul poziției când analiticul pe persoană e activ, iar `InUseCharge` angajatul imputat, deci și documentele cu mai mulți primitori sau mai mulți angajați imputați au analiticul corect; la fel componenta `AssetCharge` a lipsei de mijloace fixe (`4282` pe fiecare angajat, M5.6). Tot din 12.12.2026, cu analiticul pe persoană, transferul și restituirea reclasifică `8035`: `ObiectInventarMutat` poartă nota (modelul nou cu același nume din seed-ul Finanțelor, componenta `InUseValue` cu `TRANSFER_OUT` pe credit și `TRANSFER_IN` pe debit, partidă simplă) pentru pozițiile care schimbă deținătorul; restituirea la depozit trece valoarea pe `8035` fără persoană, iar stornarea vine cu sumele de semn opus. Fără analitic, evenimentul rămâne fără notă. Comparația `65790` citește soldul `8035` pe toate liniile contului (`ISubledgerLedgerQuery.GetEmployeeBalancesAsync`, `fin.usp_SubledgerLedger_EmployeeBalances`): citirea de până acum (`GetBalancesAsync`) aduna numai liniile cu gestiune, iar `8035` nu are, deci soldul ieșea mereu 0 (corectat). Cu analiticul pe persoană, comparația se face și pe fiecare persoană (evidența din `fa.usp_InUseSubledger_EmployeeBalance` cu ciorna, față de analiticul `8035` al persoanei); un total egal cu diferențe pe persoane tot cere motivul, iar ecranul dării arată câte persoane diferă. La lipsa imputată, linia are câmpul „Centru de cost (7581)”, propus din poziție: venitul din imputare ia centrul ales pe linie, altfel al poziției, ca nota să nu mai rămână în coada „De contat” când poziția nu are centru de cost; pe celelalte linii de casare sau lipsă centrul e refuzat (`65756`). Fișierul preluării inițiale are coloana opțională a opta `DataDarii` (`zz.ll.aaaa` sau `aaaa-ll-zz`, cel mult data preluării; cerută de un client): data trece pe linia dării (`fa.InUseIssueLine.PlacedOn`, migrarea `2026.12.236`, care recreează tipul `fa.InUseIssueLineList`) și pe pozițiile create la validare (`PlacedOn`; fără dată, data documentului); salvarea din ecran o păstrează. Ecranul „Mișcări în folosință” (`/mijloace-fixe/miscari-folosinta`, fără machetă proprie) are lista pe feluri, ciorna și acțiunile.

*Precizare 5.1 (13.12.2026, sesiunea 6, E16):* în ecranul „Mișcări în folosință”, casarea (felul 3) are în ciornă aceeași grilă de materiale recuperate ca ieșirea mijloacelor fixe (componenta comună `RecoveryEditor`: depozitul de recepție, articolul, cantitatea, valoarea și contul), cu aceleași validări; după validare materialele și bonul de intrare se văd numai pentru citire. Pozițiile se aleg din ciornă filtrând după persoană sau după locație.

*Precizare 5.1 (13.12.2026, sesiunea 7, E19c):* darea în folosință (liniile, pozițiile create și totalul), predarea la plecare (pozițiile și totalul imputat), verificarea soldului 8035 la preluare, rezultatul importului și bunurile terților pleacă spre ecran cu sumele ca text cu două zecimale și cu cantitățile și valorile unitare ca text fără zerourile de la coadă (UI-05). Validarea, notele contabile, verificarea 8035 și tipărirea lucrează pe tipurile interne cu `decimal`. Totalurile pe 8031/8033 din ecranul bunurilor terților se adună exact din texte. Cererile (salvarea dării, a bunului terțului, rezolvarea predării) rămân deocamdată cu numere.

*Precizare 5.1 (13.12.2026, sesiunea 7, E19d):* mișcările obiectelor în folosință (lista, liniile cu cantitatea și valoarea poziției, suma imputată, materialele recuperate și totalul) pleacă spre ecran ca text, la fel ca darea (E19c). Validarea, notele contabile și formularul de casare (OBC-LIP) lucrează pe tipurile interne cu `decimal`.

**Precizări M6.4 (11.12.2026):** preluarea inițială se importă dintr-un fișier CSV (`CodArticol;Marca;Locatie;CentruCost;Cantitate;ValoareUnitara;Nota`, UTF-8, separatorul „;”) într-o ciornă `OBF-INI`; un rând greșit respinge tot fișierul (rândurile greșite se arată cu motivul). Data dării pe fiecare rând nu se preia: pozițiile au data documentului (de completat dacă fișa pe persoană din M6.5 o cere). `65790` (`FA_INUSE_OPENING_MISMATCH`, 400) se verifică la validarea oricărei `OBF-INI`, după celelalte verificări: valoarea tuturor pozițiilor la data documentului (cu cele noi) față de soldul rolului `InventoryObjectInUse` (`8035`) la aceeași dată, citit prin `ISubledgerLedgerQuery`; diferența se confirmă cu motivul, păstrat pe dare (`OpeningMismatchReason`, migrarea `2026.12.224`). Trecerea în obiecte de inventar `IMF-OB` (M5 3.7) se creează din ecranul „Ieșiri” cu comisia și aprobarea (`65620`), articolul obiect de inventar ales pentru fiecare fișă principală (`fa.AssetDisposalInUseItem`) și, pentru fișele neamortizate complet pe ambele regimuri, decizia motivată (câmpul actului, `65640` fără ea). Valoarea netă rămasă, când există, se înregistrează ca la celelalte ieșiri (`6583`), propunere de confirmat (înlocuită pe 12.12.2026 de nota `303` / `603` sau `1174` după motiv, răspunsul 2 din secțiunea de mai jos). La validare, cu evidența de folosință pornită, se creează și se validează darea nouă `OBF-MF` (tranzacția `InUse.FromAsset`, sursa ieșirea validată): o poziție pe fișă, cu cantitatea 1, valoarea de intrare BOOK a fișei cu componentele ei, persoana, locul și centrul de cost de pe fișă la data ieșirii, nota `8035` (`ObiectInventarDatInFolosinta`); stornarea ieșirii stornează întâi darea (`65780` dacă obiectul s-a mutat).

**Precizări M6.5 (11.12.2026):** fișa pe persoană sau pe locație (`GetInUseSheet`, ruta `/in-use/sheet`, ecranul „Fișa pe persoană”, m6-03) se calculează din jurnal la data cerută (`fa.usp_InUseSheet`): pozițiile cu cantitate la acea dată, deci și cele restituite ulterior (M6-A7), cu data dării, documentul și ultima confirmare; mișcările pozițiilor între „de la” (implicit 1 ianuarie) și dată; opțional mijloacele fixe ale persoanei (din raportul pe responsabil). Pe locație apar toate pozițiile locației, cu persoana. Valorile se pot scoate de pe fișă (opțiunea „Valori pe fișă”). PDF-ul (`/in-use/sheet/print`, QuestPDF, A4 orizontal) are pozițiile, mișcările, mijloacele fixe, starea confirmării și semnăturile predat/primit. Data dării de pe fișă e `IssuedOn` al poziției; pentru preluarea inițială rămâne data documentului (M6.4). „Bunurile mele” (`/in-use/mine`, permisiunea `FixedAssets.InUse.ConfirmReceipt`) arată fișa angajatului legat de utilizator (`core.[User].EmployeeId`; `404 FA_INUSE_NO_EMPLOYEE` fără angajat), cu valorile lui și mijloacele fixe; confirmarea (`/in-use/mine/confirm`, auditată) scrie `fa.InUseReceiptConfirmation` (migrarea `2026.12.225`): o confirmare pe poziție și pe an, cele deja confirmate în anul datei rămân (decizia 8); `65757` pentru o poziție străină. După un transfer, poziția nouă a primitorului se confirmă din nou. `IInUseQuery.GetByEmployeeAsync` primește și `companyId` (ca celelalte interogări din `Erp.FixedAssets.Contracts`), abatere de la semnătura din secțiunea 6. Raportul „Bunuri pe responsabil” (M4) are acum și obiectele de inventar ale persoanei la dată (felul `OB`, numărul individual sau codul articolului, cantitatea și valoarea poziției).

*Precizare 5.1 (13.12.2026):* lista celor care nu au confirmat primirea în anul curent (`fa.usp_InUseReceipt_Unconfirmed`, ruta `/in-use/unconfirmed`, dreptul `FixedAssets.InUse.View`) stă în ecranul „Fișa pe persoană”, unde duce rândul „De făcut” din tabloul de bord: persoana, pozițiile neconfirmate, pozițiile în folosință și ultima confirmare; alegerea persoanei îi deschide fișa. Restrângerea responsabilului de loc la locațiile lui (secțiunea 8) așteaptă domeniul atribuirii de rol în Nucleu (plan, 5.5).

**Precizări M6.6 (11.12.2026):** predarea la plecare (`fa.EmployeeHandover`, `fa.EmployeeHandoverItem`, migrarea `2026.12.226`, seria `PLP`, tipul de document `FixedAssets.EmployeeHandover`) se deschide numai manual (02.11 nu există; `AngajatIncetare` rămâne viitor), cu data plecării și succesorul opțional; pozițiile se iau la deschidere: mijloacele fixe active cu persoana responsabilă pe plasarea curentă (din `fa.AssetPlacement` în modulul propriu, nu prin `IAssetPlacementQuery`) și obiectele de inventar cu cantitate în folosința ei; stările sunt 1 deschisă, 3 închisă, 9 anulată, cu cel mult o predare deschisă pe persoană (`65761`; indexul unic e pe starea 1, nu pe 1 și 2 ca în secțiunea 7). Fiecare poziție primește rezolvarea și documentul care o face: ecranul creează ciorna precompletată prin rutele documentelor (`BMF-MAN`, `IMF-LIP`, `IMF-CAS`, `OBT-MAN`, `OBR-MAN`, `OBC-LIP`, `OBC-MAN`) și o leagă (`/handovers/{id}/resolve`); serverul verifică dacă documentul conține poziția și se potrivește rezolvării (`65762`). Documentele se completează și se validează în ecranele lor (de exemplu comisia la casare, suma la lipsă). Închiderea cere toate pozițiile cu documentul validat (`65760`); suma de reținut este imputarea către persoană din documentele de lipsă ale pozițiilor (`OBC-LIP`: linia poziției; `IMF-LIP`: imputarea fișei), **fără TVA**, ca la M5.6 și M6.3 (exemplul 4.3 și M6-A4 cer 2.928,20 cu TVA; cu regula aplicată suma e 2.420,00, aceeași propunere de confirmat). La închidere se publică `PredareLaPlecareInchisa` (pozițiile cu rezolvarea și documentul, suma). Fișa de predare PDF (`/handovers/{id}/print`) are pozițiile, rezolvarea, documentele, suma și semnăturile. Ecranul „Predări la plecare” (`/mijloace-fixe/predari-plecare`, m6-04) are lista, deschiderea, pozițiile cu generarea documentului, închiderea și anularea.

**Precizări M6.7 (11.12.2026):** bunurile terților (`fa.ThirdPartyAsset`, migrarea `2026.12.227`, tipul de document `FixedAssets.ThirdPartyAsset`, fără serie) au felul 1 chirie sau leasing operațional (`8031`, cheia `ThirdPartyAssetsRented`) și 2 custodie sau comodat (`8033`, cheia `ThirdPartyAssetsCustody`); contul nu se stochează, rezultă din fel. Numărul de inventar e text liber opțional, unic pe firmă (nu din seria `InUseRecordNumber`); fără număr, nota are referința `BT-<Id>`. Legătura cu contractul de achiziții (A1) nu există încă: contractul e numărul și perioada. Înregistrarea publică `BunTertMiscat` (`IN`) cu nota în partidă simplă pe debitul contului (modelul `BunTertMiscat`, componentele `ThirdParty{Rented,Custody}{In,Out}`); restituirea (starea 2, cu data) dă creditul (`OUT`); anularea unei înregistrări greșite (starea 9) dă aceeași componentă de intrare cu suma negativă (`CANCEL`, nota de stornare). Felul, valoarea declarată și data primirii nu se mai schimbă după înregistrare (sunt pe notă); se modifică numărul, denumirea, contractul, locul, persoana și observațiile; un bun restituit sau anulat nu se mai modifică (`65764`). Valoarea 0 nu dă notă. Lista (`/third-party-assets`) filtrează pe stare, proprietar și persoană, iar raportul expirărilor dă bunurile active cu sfârșitul contractului în următoarele N zile. Ecranul „Bunuri ale terților” (`/mijloace-fixe/bunuri-terti`, m6-05) are filtrele, totalurile pe `8031`/`8033`, înregistrarea, restituirea și anularea. Fișa pe persoană, predarea la plecare și raportul grupat „Obiecte în folosință” nu includ încă bunurile terților (planul, §5). *Precizare 5.1 (13.12.2026):* numărul de inventar al bunului terților se poate lua din seria implicită a obiectelor de inventar (`InUseRecordNumber`, `fa.InventoryNumberSeries` felul 2): bifa „Număr din seria obiectelor de inventar” (implicită la înregistrare, `AllocateNumber` în `fa.usp_ThirdPartyAsset_Save`) alocă următorul număr dacă nu e scris unul (`65112` fără serie activă). Un număr scris rămâne permis; dacă are forma unei serii a obiectelor de inventar (prefixul, apoi cifre), seria trece după el, ca la preluarea inițială a mijloacelor fixe. Numărul e unic între bunurile terților și numerele individuale ale obiectelor de inventar (`65756` cu numărul folosit). Legătura cu contractul de achiziții (A1) rămâne deschisă: modulul Achiziții nu are încă o entitate de contract cu furnizorul, deci nu există ce lega; contractul rămâne numărul și perioada. *Precizare 5.1 (13.12.2026, sesiunea 6, E6):* m6-05 are exportul comun (Excel, CSV, PDF; raportul `third-party` din `/reports/{code}/export`, cu parametrii `status`, `partnerId` și `days` = expiră în 90 de zile), cu aceleași filtre ca lista; coloanele sunt numărul, denumirea, felul, contul `8031`/`8033`, proprietarul, contractul și perioada, valoarea declarată, locul, persoana, data primirii și starea, iar notele dau totalul și valoarea pe fiecare cont. Exportul cere, ca toate rapoartele FA, `FixedAssets.Asset.View`, iar datele vin prin lista care cere dreptul de vizualizare a obiectelor în folosință.

*Precizare 5.1 (13.12.2026, sesiunea 6, E18):* grila formularelor pe trei coloane (`cols3`) e aceeași în tot modulul, nu doar în panoul fișei: și în ecranele cu secțiuni „card” (bunurile terților, coada, inventarierea, fișa pe persoană), cu eticheta deasupra câmpului; sub 900 px lățime grila trece pe o coloană.

## 10. Rapoarte

| Raport | Conținut |
| --- | --- |
| Fișa obiectelor de inventar (pe persoană, pe locație) | Pozițiile la o dată și mișcările, cu semnături; formularul tipizat |
| Obiecte în folosință | Pe articol, grupă, locație, centru de cost, vechime a dării |
| Bunuri pe angajat | Mijloace fixe + obiecte de inventar + bunuri ale terților, pentru HR |
| Predări la plecare | Deschise, închise, sume imputate |
| Bunuri ale terților | Pe proprietar, contract, expirare |

## 11. Ecrane principale

Machetele sunt în [ecrane/m6-obiecte-folosinta/](ecrane/m6-obiecte-folosinta/).

| Ecran | Conținut principal | Machetă |
| --- | --- | --- |
| Obiecte în folosință | Lista pozițiilor pe persoană și locație, cu filtrele și totalul `8035` | `m6-01-obiecte-in-folosinta` |
| Dare în folosință | Formularul `OBF 000214` generat din `BC 7712`: monitoarele pe persoane, confirmările | `m6-02-dare-in-folosinta` |
| Fișa pe persoană | Fișa lui Mihnea Pavel: obiectele de inventar și mijloacele fixe, tipăribilă | `m6-03-fisa-persoana` |
| Predare la plecare | `PLP 000009`: pozițiile lui Mihnea Pavel, rezolvările, suma de reținut | `m6-04-predare-la-plecare` |
| Bunurile terților | Bunurile luate cu chirie și în custodie, cu contractele | `m6-05-bunuri-terti` |

## 12. Criterii de acceptare și teste cheie

| # | Criteriu | Test |
| --- | --- | --- |
| M6-A1 | Validarea `BC 7712` creează `OBF 000214` cu 3 poziții și debit `8035` 3.720,00, în aceeași tranzacție | Test de integrare (cu S2) |
| M6-A2 | Un bon cu o linie OB fără persoană și fără locație e refuzat (`65751`) cu setarea automată | Test de integrare |
| M6-A3 | Transferul și restituirea nu schimbă soldul `8035`; casarea îl scade cu valoarea pozițiilor | Test de integrare |
| M6-A4 | `PLP 000009` nu se închide până nu sunt validate toate cele 6 documente (`65760`); la închidere suma de reținut e 2.928,20 | Test de integrare (cu M4, M5) |
| M6-A5 | Concordanța `IN_USE` e 0 după 10.000 de mișcări aleatoare | Test de proprietăți |
| M6-A6 | Stornarea bonului de consum după un transfer al poziției e refuzată (`65780`) | Test de integrare |
| M6-A7 | Fișa pe persoană tipărită la o dată arată exact pozițiile de la acea dată (inclusiv cele restituite ulterior) | Test de integrare |

**Răspunsul expertului contabil la întrebarea 5.2 nr. 2 (12.12.2026).** Răspunsurile vin din fișierul „Raspunsuri expert contabil - intrebari specificatie.md” (expertul contabil al proiectului, 12.12.2026; OMFP 1802/2014, Codul fiscal, HG 2139/2004, Ghidul D406). Sunt opinia profesională a expertului, nu decizii ale responsabilului proiectului; punctele marcate de el „confirmare fiscală” așteaptă avizul unui consultant fiscal (planul, 5.4). Ce schimbă programul a intrat în lista planului (5.1).
- **2 Trecerea în obiecte de inventar `IMF-OB` (M6.4).** Nu `6583`: bunul nu iese din entitate. Nota devine `28xx` = `21x` (amortizarea), `303` = `21x` (valoarea netă), apoi `603` = `303` la darea în folosință (aceeași dată dacă bunul e deja folosit). Operația e legitimă numai la corectarea unei încadrări greșite sau când bunul nu mai îndeplinește condițiile de mijloc fix; câmpul „motiv” (corecție de eroare curentă, de eroare din exerciții anterioare, alt motiv) trimite eroarea din exerciții anterioare pe `1174`. Pe evidența fiscală se deduce valoarea fiscală rămasă (ajustare D101), iar rezerva rămasă trece pe `1175` și devine impozabilă. Punct nou în 5.1; propunerea `6583` din precizarea M6.4 se înlocuiește la implementarea lui.
  - *Precizare 5.1 (12.12.2026):* `IMF-OB` cere motivul pe antet (`fa.AssetDisposal.ToInUseCause`, migrarea `2026.12.240`): 1 corecția unei erori din exercițiul curent, 2 corecția unei erori din exercițiile anterioare, 3 bunul nu mai îndeplinește condițiile de mijloc fix; fără motiv ciorna e refuzată (`FA_DISPOSAL_DETAILS_REQUIRED`), iar ciornele salvate înainte îl primesc la o nouă salvare (validarea le refuză până atunci). Nota ieșirii (`MijlocFixIesit`, liniile 50–55 ale variantei standard): `28xx` = `21x`, valoarea netă `303` = `21x` (cheia `InventoryObjectStock`), apoi în aceeași zi `603` = `303` (cheia `InventoryObjectExpense`, cu centrul de cost) la motivele 1 și 3 sau `1174` = `303` (cheia `PriorYearsErrorCorrection`) la motivul 2; rezerva rămasă `105` = `1175`, ca la orice ieșire. Fiscal: valoarea fiscală rămasă a fișelor trecute în OB intră în `DisposedTaxNetValue` (deductibilă) și rezerva `TAX` rămasă în `RevaluationReserveTaxable` din `IFiscalDepreciationQuery`, ca la casare. Nu există o dare separată „603” în Stocuri: obiectul nu trece prin gestiune, darea `OBF-MF` ține numai evidența `8035`.

## Decizii

| # | Întrebare | Decizia | Stare |
| --- | --- | --- | --- |
| 1 | Obiectele în folosință sunt stoc? | Nu; sunt evidență extrabilanțieră `8035` după bonul de consum | ✓ Aprobat (confirmat de Aurelian, 27.11.2026) |
| 2 | Persoana la darea în folosință | Pe linia bonului de consum S2, cu darea generată automat (setare) | ✓ Aprobat autonom (27.11.2026) |
| 3 | Evidența pe bucată sau pe cantitate | Pe cantitate implicit, pe bucată cu număr individual opțional | ✓ Aprobat autonom |
| 4 | Restituirea | În evidență, la o locație de depozitare a obiectelor folosite, nu înapoi în stoc | ✓ Aprobat autonom |
| 5 | Contarea `8035` | Doar la dare (debit) și la casare sau lipsă (credit); transferurile nu schimbă soldul | ✓ Aprobat autonom |
| 6 | Lipsa obiectelor de inventar | Imputată sau neimputabilă, fără cheltuială nouă. **Corectată (responsabilul proiectului, 13.12.2026):** imputarea fără TVA colectat (lipsa nu e livrare), cu ajustarea TVA-ului dedus; plan 5.3, punctul 1 | ✓ Aprobat autonom; corectat 13.12.2026 |
| 7 | Predarea la plecare | Un document care adună mijloacele fixe și obiectele de inventar ale persoanei, cu rezolvare obligatorie pe fiecare poziție | ✓ Aprobat autonom |
| 8 | Confirmarea primirii | În aplicație, de către persoană („Bunurile mele”), o dată la dare și anual la inventariere | ✓ Aprobat autonom |
| 9 | Bunurile terților | Evidență în M6 (`8031`, `8033`), inventariate separat | ✓ Aprobat autonom |
| 10 | Fișa OB | În M6, pe persoană și pe locație, cu mijloacele fixe ale persoanei opțional | ✓ Aprobat autonom |

*Precizare 5.4 (13.12.2026):* nota `8035` în partidă simplă nu intră în D406: Finanțele raportează contul de clasa 8 numai cu soldurile (`GeneralLedgerAccounts`), fără postările lui în `GeneralLedgerEntries`, iar clasa 9 deloc (întrebările frecvente SAF-T v1.2; ghidul contribuabilului D406). Nota fără linii de bilanț lipsește din fișier și din totaluri.

*Precizare D9 (13.12.2026, plan 5.3 punctul 10):* fără evidența de folosință (`InUseTracking` = 0) comportamentul rămâne (`IMF-OB` nu deschide darea `OBF-MF` și nici poziții), dar nota ieșirii păstrează înregistrarea valorică „`8035`” debit cu valoarea brută a fișei (operația `TO_OB_OFF_BALANCE`, partidă simplă), inversată la stornare; scoaterea din `8035` se face prin notă contabilă. Ecranul setărilor arată avertismentul că obiectele nu se mai pot inventaria pe listă.
