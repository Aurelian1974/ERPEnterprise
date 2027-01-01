# ERP · 02.04 Achiziții · A4 Recepție: aviz furnizor, NIR, loturi și carantină, diferențe și PV, stornare, retur la furnizor

27 noiembrie 2026 · Aurelian · **✓ Validat (27.11.2026)**, cu ecranele și toate cele 14 decizii. A patra din cele 7 părți ale modulului 02.04 Achiziții. Se sprijină pe [A1 Configurare](A1-CONFIGURARE.md), [A2 Necesar și oferte](A2-NECESAR-SI-OFERTE.md) (ambele validate pe 26.11.2026) și [A3 Comenzi](A3-COMENZI.md) (validat pe 27.11.2026).

Modulul 02.04 Achiziții are schema SQL `purch`, prefixul de cod `Erp.Purchasing` și plaja de erori SQL `53000–53999`; partea A4 folosește `53300–53399`. Această parte acoperă **intrarea fizică a mărfii de la furnizor**: înregistrarea avizului furnizorului, nota de intrare-recepție (NIR) din comandă, din aviz sau fără sursă, recepția „oarbă” (numărare fără cantitatea așteptată), loturile, termenele, seriile și carantina la recepție, diferențele de cantitate și calitate cu decizia pe fiecare, comisia de recepție și procesul-verbal de constatare, recepția în gestiunile la preț cu amănuntul, confirmarea prestării serviciilor, stornarea NIR-ului și returul la furnizor. Factura e în A5, importul și costurile de achiziție în A6. Documente părinte: [02 Module principale](../MODULE_PRINCIPALE.md), [02.01 Nucleu](../01-nucleu/NUCLEU.md) (§3.6 Tranzacții și legături, fluxul 4.2 Numerotare, fluxul 4.7 Notificări și email), [02.02 Finanțe](../02-finante-contabilitate/README.md) (C2 contarea, C3 închiderea lunii), [02.05 Stocuri](../05-stocuri/README.md) (S1 gestiuni, S2 portul de stoc, S3 costul și gestiunile la amănunt, S4 loturi, serii, termene și carantină). Principii: [01 Scop și principii](../../01-scop-si-principii/SCOP_SI_PRINCIPII.md) (P1–P10). Reguli de cod: [Bune practici (SQL și cod)](../../bune-practici/BUNE_PRACTICI.md), referite prin identificator.

**Ce trebuie știut înainte de citire (context autonom, pentru oameni și pentru Copilot / Claude Code):**

- Produs ERP licențiat, instalat on-premise, o bază SQL Server per grup de firme, collation `Latin1_General_100_CS_AS_SC_UTF8` (case sensitive, `SQL-21`). Monolit modular .NET 10 + MediatR; Dapper și proceduri stocate, **fără EF Core sau alt ORM**. Fără componente plătite.
- **Tranzacțiile recepției** sunt livrate de A1 §3.2: `AV-CF` și `AV-MAN` (aviz), `NIR-CF` (din comandă), `NIR-AV` (din aviz), `NIR-MAN` (fără sursă), `NIR-FF` și `NIR-IMP` (din factură, generate din A5 și A6, dar cu regulile NIR-ului de aici), `RT-NIR` și `RT-MAN` (retur). Grupurile de consum (Nucleu §3.6): `DELIVER` (avizul consumă comanda), `RECEIVE` (NIR-ul consumă comanda, avizul sau factura), `RETURN` (returul consumă NIR-ul). Toleranța de depășire e pe tranzacție, cu precedența tranzacție → furnizor → firmă (A1 §3.7).
- **Doar NIR-ul și returul mișcă stocul**, sincron, prin portul `IStockLedger.PostAsync` (Stocuri S2 §6), în tranzacția SQL a validării. Avizul nu mișcă stocul. Mișcările folosesc tipurile `RECEIPT_PURCHASE` și `RETURN_TO_SUPPLIER` (S2 §3.2). Dacă Stocuri nu e licențiat (`IStockLedger.IsEnabled = false`), NIR-ul rămâne document de evidență, fără mișcare.
- **Liniile stau pe variantă** (`core.ItemVariant`, SKU), cu UM de cumpărare și cantitate în UM de bază calculată din setul de UM al articolului (Nucleu). Lotul, termenul și seria vin din modelul articolului (Stocuri S1 §3.4 `TrackingMode`, S4 §3.1): 0 fără, 1 lot, 2 lot și termen, 3 serie, 4 serie și lot.
- **Carantina e o stare a lotului**, nu o gestiune (S4 decizia 5). Modelul cu `ReceiptQuarantine = 1` face ca loturile noi să intre în carantină la recepție; eliberarea o face responsabilul de calitate, în S4.
- **Costul de intrare** e prețul net de pe linia NIR-ului (după reducere), în lei la cursul recepției (S3 §3.1). Diferențele de preț față de factură și costurile de achiziție (transport, vamă) corectează costul ulterior, prin documentul `CA` din Stocuri (`IStockLedger.AdjustInboundCostAsync`, S3 §3.3), creat de A5 și A6. NIR-ul validat nu se modifică niciodată (P3).
- Rotunjirea se face doar prin `IPrecisionService` (P7, `NET-14`). Cantitățile și prețurile pe `decimal(19,6)`, valorile pe `decimal(19,4)` (`SQL-07`).
- **Ce NU face A4:** nu înregistrează facturi sau note de credit (A5), nu tratează DVI-ul și repartizarea costurilor de achiziție (A6), nu eliberează loturile din carantină și nu face analize de laborator (Stocuri S4, responsabilul de calitate), nu gestionează locațiile din depozit, rampele și programarea camioanelor (WMS, TMS), nu calculează indicatorii furnizorilor (A7, din datele păstrate aici).

## 1. Scop și perimetru

| Zonă | Ce face A4 | Ce NU face (și cine face) |
| --- | --- | --- |
| Aviz furnizor | Înregistrarea avizului la sosire (numărul furnizorului, mașina, șoferul, codul UIT e-Transport), din comandă sau manual; lista „ce a sosit și nu e recepționat” | Avizul emis de noi către clienți (Stocuri S2, Vânzări) |
| NIR | NIR din comandă, din aviz sau fără sursă; prețul din comandă; cursul; gestiunea; tipărirea formularului | NIR-ul generat din factură (declanșat de A5, cu regulile de aici) |
| Recepția oarbă | Numărarea fără cantitatea așteptată, scanarea codurilor, închiderea numărării, renumărarea | Terminalele mobile cu locații (WMS) |
| Loturi, termene, serii | Captarea pe linie (manual sau GS1), verificarea termenului rămas la recepție, carantina după model | Starea lotului, eliberarea, FEFO, trasabilitatea (Stocuri S4) |
| Diferențe | Lipsă, plus, deteriorat, articol greșit, termen prea scurt; decizia pe fiecare (acceptat, refuzat, reclamat) | Nota de credit cerută furnizorului (A5) |
| Comisie și PV | Comisia de recepție pe gestiune, procesul-verbal de constatare a diferențelor, trimiterea lui la furnizor | — |
| Gestiuni la amănunt | Prețul de vânzare, adaosul și TVA-ul inclus, pe NIR | Calculul `RetailAmount` și descărcarea prin K (Stocuri S3) |
| Servicii | Opțional, confirmarea prestării pe NIR, fără stoc | Factura de servicii și centrele de cost (A5) |
| Stornare | Stornarea NIR-ului nefacturat, integral sau pe linii | Stornarea mișcărilor în registru (Stocuri S2) |
| Retur | Returul la furnizor din NIR sau manual, avizul de însoțire, codul UIT | Factura de stornare primită (A5) |
| Contare | Blocul contabil al NIR-ului și al returului (TVA neexigibilă pe `4428`), concordanța contului `408` la închidere | Notele propriu-zise (C2), închiderea (C3) |

## 2. Model de domeniu

```
 SupplierDeliveryNote (AV)                       furnizor, nr. și data furnizorului, sosire, mașină, UIT, stare
   └─ SupplierDeliveryNoteLine × N              variantă, UM, cantitatea de pe aviz, lot/termen declarate
        ← DELIVER din linia de comandă (AV-CF)

 GoodsReceipt (NIR)                              furnizor, gestiune, data recepției, monedă și curs, document furnizor, stare
   ├─ GoodsReceiptLine × N                      variantă, UM; cantitate pe document, numărată, acceptată, refuzată; preț; preț cu amănuntul
   │    ├─ GoodsReceiptLineTracking × N         câte un rând pe lot / serie (și unul singur pentru articolele fără urmărire)
   │    └─ GoodsReceiptDiscrepancy × N          diferența: tip, cantitate, decizie, motiv, fotografii
   ├─ ReceiptReport (PVR) × 0..1                procesul-verbal de constatare, cu membrii comisiei
   └─ legături (Nucleu core.DocumentLink)
        ← RECEIVE din linia de comandă (NIR-CF), de aviz (NIR-AV, plus comanda prin aviz) sau de factură (NIR-FF, NIR-IMP)
        → INVOICE factura (A5) · RETURN returul (RT-NIR) · LANDED costurile de achiziție (A6)

 SupplierReturn (RT)                             furnizor, gestiune, motiv, UIT, stare
   └─ SupplierReturnLine × N                    variantă, cantitate, lot / serie, prețul și costul din NIR
        ← RETURN din linia de NIR (RT-NIR)   → CREDIT factura de stornare (A5, FS-RT)
```

Reguli de business ale modelului:

1. **Un NIR are un singur furnizor și o singură gestiune** (decizia 1). Formularul legal al NIR-ului se semnează de gestionarul gestiunii, iar gestionarul răspunde doar de gestiunea lui. Când liniile unei comenzi sau ale unui aviz merg în gestiuni diferite (regula depozitului, Stocuri S1 §3.8: în DC-PL ambalajele în AMB-PL, restul în gestiunea implicită), generatorul creează câte un NIR pe gestiune, legate de aceeași sursă.
2. **Fiecare linie de NIR are patru cantități**: pe documentul furnizorului (`DocQty`, din aviz sau factură; egală cu restul comenzii când nu există document), numărată (`CountedQty`), acceptată (`AcceptedQty`) și refuzată (`RefusedQty`), cu `AcceptedQty + RefusedQty = CountedQty` (decizia 4). **Doar cantitatea acceptată intră în stoc, consumă sursa (`RECEIVE`) și se facturează.** Refuzatul nu intră în gestiune: pleacă înapoi cu transportatorul sau rămâne la dispoziția furnizorului, consemnat în PV.
3. **Fiecare linie are cel puțin un rând de urmărire** (`GoodsReceiptLineTracking`), chiar și pentru articolele fără lot (un rând, fără lot). Suma rândurilor = cantitatea acceptată (`53304`). În UM de bază fiecare rând se rotunjește separat la șase zecimale, iar diferența față de `AcceptedQtyBase` se pune pe ultimul rând, la salvarea NIR-ului, numai când rândurile acoperă toată cantitatea acceptată și ultimul rând rămâne pozitiv (hotărât de Aurelian, 16.12.2026; R105), ca linia, stocul și returul să aibă aceeași cantitate. Rândul de urmărire e unitatea trimisă la stoc: `StockMovementRequest.SourceLineId` = `GoodsReceiptLineTracking.Id`, deci cheia unică a sursei din S2 (regula 6) rămâne fără ambiguitate.
4. **Diferențele se decid explicit, nu se deduc** (decizia 5). Orice diferență între document și numărat, sau între numărat și acceptat, are un rând `GoodsReceiptDiscrepancy` cu tip și decizie; NIR-ul cu diferențe nedecise nu se validează (`53306`).
5. **Restul comenzii rămâne deschis implicit.** O lipsă nu închide linia comenzii: furnizorul poate completa. Închiderea restului se face explicit, la validarea NIR-ului (bifa „închide restul liniei”, cu dreptul `Purch.Order.Manage`) sau automat, sub `UnderDeliveryAutoClosePct` (A1 §3.7, A3 §4.7).
6. **NIR-ul validat nu se modifică** (P3). Corectura se face prin stornare (4.10), dacă NIR-ul nu e facturat și nu are retur, sau prin retur la furnizor (4.11). Diferențele de preț se rezolvă la factură (A5), prin corecția de cost din Stocuri.
7. **Nimic nu se șterge după numerotare** (`SQL-20`). Numărul NIR-ului se alocă la validare (seria `NIR`, continuă, OMFP 2634/2015), nu la ciornă; ciornele se anulează.

## 3. Entități, stări și setări

Convențiile comune tabelelor `purch` sunt cele din A1 §3 (`CompanyId`, `RowVersion`, `CreatedAt/By`, `ModifiedAt/By`, coduri cu `CodeKey` unde e cazul). Seriile de numere sunt în `core.NumberSeries`: `AV` (număr intern al avizului înregistrat), `NIR`, `PVR` (proces-verbal de recepție), `RT`.

### 3.1 Avizul furnizorului (`SupplierDeliveryNote`, `SupplierDeliveryNoteLine`)

| Câmp (antet) | Tip | Regulă |
| --- | --- | --- |
| `Number` | `nvarchar(20) NULL` | Număr intern din seria `AV`, la salvare (avizul nu are ciornă: se înregistrează la sosire) |
| `PartnerId` | `int` | Furnizorul; din comandă la `AV-CF` |
| `SupplierDocNo`, `SupplierDocDate` | `nvarchar(40)`, `date` | Numărul și data avizului furnizorului; unice pe furnizor și an (`53316`), comparate după `CodeKey` (fără spații, majuscule) |
| `DepotId`, `WarehouseId` | `int NULL`, `int` | Unde a sosit marfa; gestiunea propusă după regula din 4.2 |
| `ArrivedAt` | `datetime2(0)` | Momentul sosirii (poarta sau rampa) |
| `VehicleNo`, `DriverName`, `CarrierPartnerId` | text, text, `int NULL` | Mașina, șoferul, transportatorul |
| `TransportUit` | `nvarchar(20) NULL` | Codul UIT din e-Transport, când transportul îl cere (9) |
| `Status` | `tinyint` | 1 Sosit · 2 În recepție (are NIR în ciornă) · 3 Recepționat (tot consumat sau închis) · 9 Anulat |

Linia: `LineNo`, `ItemVariantId`, `UomId`, `Qty`, `QtyBase`, `SupplierItemCode` (codul furnizorului, potrivit prin catalogul din A1 §3.5), `DeclaredLotCode`, `DeclaredExpiryDate` (ce scrie pe aviz, propuse pe NIR), `UnitPrice` (opțional, dacă avizul are prețuri), legătura `DELIVER` spre linia de comandă.

Avizul nu are efect în stoc și nu se contează. Se poate modifica până la primul NIR legat (`53317`); după aceea doar se închide restul (Nucleu `DocumentLineClosure`).

### 3.2 NIR-ul (`GoodsReceipt`)

| Câmp | Tip | Regulă |
| --- | --- | --- |
| `Number` | `nvarchar(20) NULL` | Din seria `NIR`, la validare |
| `TransactionTypeId` | `int` | `NIR-CF`, `NIR-AV`, `NIR-MAN`, `NIR-FF`, `NIR-IMP` sau o copie a lor (A1 §3.2) |
| `PartnerId`, `DepotId`, `WarehouseId` | `int`, `int NULL`, `int` | Un furnizor, o gestiune (regula 1); gestiunea activă, a firmei, neblocată la intrare (`53302`) |
| `ReceiptDate` | `date` | Data recepției fizice (`ReceiptDateRule = 1`) sau a facturii pentru `NIR-FF` cu `ReceiptDateRule = 2` (A1 §3.7); nu în viitor, nu înaintea datei comenzii (`53315`) |
| `AccountingDate` | `date` | Egală cu `ReceiptDate`; luna trebuie să fie deschisă în Stocuri (`53309`) |
| `CurrencyCode`, `ExchangeRate`, `ExchangeRateDate` | | Moneda sursei; cursul BNR valabil la data recepției (F4), propus și blocat la validare (`53313` dacă lipsește); la factura cu recepție, cursul facturii (A5 §4.3, R313) |
| `SupplierDocKind`, `SupplierDocNo`, `SupplierDocDate` | `tinyint`, text, `date` | 1 aviz · 2 factură · 3 fără document (doar cu dreptul `Purch.Receipt.NoSupplierDoc`); copiate din sursă |
| `IsBlind` | `bit` | Recepție oarbă (4.3); din tranzacție, altfel din `PurchaseSettings.BlindReceipt` |
| `CountFinishedAt`, `CountFinishedBy` | | Închiderea numărării, la recepția oarbă |
| `CommitteeRequired` | `bit` | Calculat după `ReceiptCommitteeMode` (3.6) la salvare |
| `Status` | `tinyint` | 3.7 |
| `IsReversal`, `ReversalOfId`, `ReversedById` | `bit`, `bigint NULL` | NIR de stornare și legătura cu originalul (4.10) |
| `NetAmount`, `NetAmountRon`, `VatAmountRon`, `RetailAmount` | `decimal(19,4)` | Totaluri, recalculate la salvare; `RetailAmount` doar în gestiunile la amănunt |
| `ValidatedAt`, `ValidatedBy`, `Notes` | | |

### 3.3 Linia NIR-ului (`GoodsReceiptLine`) și urmărirea (`GoodsReceiptLineTracking`)

| Câmp | Tip | Regulă |
| --- | --- | --- |
| `ItemVariantId`, `UomId` | `int` | Obligatorii; pe liniile generate din sursă nu se schimbă (Nucleu §3.6.4) |
| `IsService` | `bit` | Articol nestocabil (4.9); fără urmărire și fără mișcare de stoc |
| `DocQty` | `decimal(19,6) NULL` | Cantitatea de pe documentul furnizorului; ascunsă gestionarului la recepția oarbă |
| `ExpectedQty` | `decimal(19,6) NULL` | Restul sursei la crearea NIR-ului (din comandă sau aviz); ascuns la recepția oarbă |
| `CountedQty`, `AcceptedQty`, `RefusedQty` | `decimal(19,6)` | Regula 2; `AcceptedQtyBase` calculată persistată din factorul UM |
| `UnitPrice`, `DiscountPct`, `VatRateId` | | Din sursă (comandă, aviz cu preț, factură); pe `NIR-MAN` din `ISupplierPriceProvider` (A1 §3.6) sau manual, cu dreptul `Purch.Receipt.EditPrice` |
| `NetAmount`, `NetAmountRon`, `UnitCostRon` | | `UnitCostRon` = prețul net în lei pe UM de bază, la 6 zecimale; trimis ca `InboundUnitCost`. Stocul intră însă cu `NetAmountRon` (`InboundAmount`), nu cu cantitatea × costul rotunjit: 2.000 de baxuri de 12 a 10,00 lei sunt 20.000,00 lei, nu 24.000 × 0,833333 = 19.999,99, iar pe `408` nu rămâne rest la factură (R313). Costul se ține pe componente în `GoodsReceiptLineCost` (marfă, taxă vamală, transport, comision...), iar `UnitCostRon` = Σ componente / cantitatea de bază; pe NIR-urile obișnuite există o singură componentă (A6 §3.2) (precizare din Achiziții A6, 27.11.2026) |
| `RetailUnitPrice`, `RetailAmount`, `RetailVatAmount`, `MarkupAmount` | `NULL` în afara gestiunilor la amănunt | Afișate pe NIR (4.8); valoarea finală o calculează Stocuri la validare |
| `CostCenterId`, `ProjectId` | `int NULL` | Din comandă; obligatorii pe liniile de servicii dacă regula contului o cere (C2) |
| `CloseSourceRemainder` | `bit` | Bifa „închide restul liniei sursă” la validare (regula 5) |

Rândul de urmărire: `Seq`, `Qty`, `QtyBase`, `LotCode`, `ProductionDate`, `ExpiryDate`, `SerialNo`, `Gs1Raw` (textul scanat, pentru audit), `IsQuarantine` (afișare, calculat din model), apoi, după validare, `LotId`, `SerialId`, `StockMovementId` și `CostAmountRon`, valoarea cu care rândul a intrat în stoc (R313, migrarea `2026.12.314`; gol pe NIR-urile dinainte). Cu `TrackingMode = 3` sau `4` fiecare rând are cantitatea 1 și o serie (cu `SerialCaptureMode = 1`, S4 §3.5).

### 3.4 Diferențele (`GoodsReceiptDiscrepancy`), comisia și PV-ul (`ReceiptReport`)

| Tip diferență (`Kind`) | Când apare | Decizii posibile |
| --- | --- | --- |
| 1 Lipsă | `CountedQty < DocQty` | 3 Reclamat (implicit), 1 Acceptat (furnizorul completează sau facturează mai puțin) |
| 2 Plus | `CountedQty > DocQty` | 1 Acceptat (în toleranță sau cu drept), 2 Refuzat |
| 3 Deteriorat | Marfă numărată, dar neconformă vizual (ambalaj spart, umezeală) | 2 Refuzat (implicit), 1 Acceptat cu motiv |
| 4 Articol greșit | Alt cod decât cel comandat | 2 Refuzat, sau 1 Acceptat ca linie nouă pe `NIR-MAN` (doar dacă tranzacția permite linii manuale) |
| 5 Termen prea scurt | Termen rămas sub `ReceiptMinShelfLifePct` (3.6) | 2 Refuzat (implicit), 1 Acceptat cu dreptul `Purch.Receipt.AcceptShortShelfLife` |

Câmpuri: `LineId`, `Kind`, `Qty`, `Decision` (1 Acceptat, 2 Refuzat, 3 Reclamat), `ReasonId` (nomenclator Nucleu, tip „Diferență recepție”), `Notes`, fotografiile (atașamente Nucleu). Cantitatea refuzată a liniei = Σ diferențe cu decizia 2. Diferențele reclamate cer furnizorului o completare sau o notă de credit; ele nu intră în stoc și nu se facturează.

**Comisia de recepție** se definește pe gestiune (`purch.ReceiptCommitteeMember`: `WarehouseId`, `UserId`, `Role` 1 președinte, 2 membru, `IsActive`). **Procesul-verbal de constatare** (`ReceiptReport`, seria `PVR`) se creează din NIR când `CommitteeRequired = 1`: `ReceiptId`, `ReportDate`, membrii (`ReceiptReportMember`: utilizator sau persoană externă, de exemplu delegatul transportatorului, cu rol și semnătura consemnată), constatările (copiate din diferențe, editabile), concluzia, `SentToSupplierAt`. PV-ul se tipărește pentru semnare și se trimite furnizorului pe email prin outbox (Nucleu fluxul 4.7), cu fotografiile atașate.

### 3.5 Returul la furnizor (`SupplierReturn`, `SupplierReturnLine`)

| Câmp | Regulă |
| --- | --- |
| `Number` | Seria `RT`, la validare; tipărit ca aviz de însoțire a mărfii |
| `PartnerId`, `WarehouseId` | Furnizorul și gestiunea din care iese marfa (pe `RT-NIR`, gestiunea NIR-ului) |
| `ReturnDate` | Data ieșirii; luna deschisă în Stocuri |
| `ReasonId` | Motivul (neconformitate calitate, eroare de livrare, retur comercial convenit); obligatoriu (`53320`) |
| `ExpectCreditNote` | 1 implicit: se așteaptă factura de stornare de la furnizor (A5, `FS-RT`); 0 doar pentru retur fără valoare (ambalaje, schimb pe loc) |
| `TransportUit`, `VehicleNo`, `DriverName` | Pentru avizul de însoțire și e-Transport |
| `Status` | 1 Ciornă · 3 Validat · 4 Stornat · 9 Anulat |
| `ReversalOfId` | Numai pe stornare: returul pe care îl stornează (4.11) |

**Retururile de la clienți destinate furnizorului.** Decizia de calitate „retur la furnizor” din Vânzări V6 apare în lista „De returnat la furnizor” (citită prin `ICustomerReturnQueries.GetPendingSupplierReturnsAsync`), din gestiunea de retur. Returul se face cu `RT-MAN`, cu lotul și motivul preluate, iar `CustomerReturnLineId` se păstrează pe linie pentru trasabilitate (precizare din Vânzări V6, 27.11.2026).

Linia: `ItemVariantId`, `UomId`, `Qty`, `QtyBase`, `LotId`, `SerialId`, `SourceReceiptLineId` (pe `RT-NIR`), `UnitPrice` și `UnitCostRon` (copiate din linia NIR-ului, 4.11), `VatRateId`. Lotul și seria trebuie să provină din NIR-ul sursă (`53318`). La validare linia din NIR primește `InvoicedQtyBase` (cât din ea s-a contat ca marfă deja facturată) și `InvoiceId` (factura acelei mărfi); rămân goale pe linia fără NIR, pe stornare și pe retururile validate înainte de R216.

### 3.6 Setările A4 (completare la `PurchaseSettings`, A1 §3.7)

| Setare | Implicit | Ce înseamnă |
| --- | --- | --- |
| `BlindReceipt` | 0 | Existentă în A1; A4 adaugă precedența: tranzacție (dacă e setată explicit) → firmă |
| `BlindRecountAllowed` | 1 | După închiderea numărării, liniile cu diferențe se pot renumăra o dată, înainte de a vedea cantitatea așteptată |
| `ReceiptCommitteeMode` | 1 | 0 niciodată · 1 doar când există diferențe reclamate sau refuzate · 2 și la orice NIR peste `ReceiptCommitteeAboveRon` |
| `ReceiptCommitteeAboveRon` | — | Pragul pentru modul 2 (valoare fără TVA, în lei) |
| `ReceiptMinShelfLifePct` | 0 | Termenul rămas la recepție, în procente din durata totală (`ShelfLifeDays`, S4), sub care apare diferența „termen prea scurt” (de exemplu 66 pentru regula „două treimi”). 0 = fără verificare. Se poate suprascrie pe furnizor (`SupplierTerms.ReceiptMinShelfLifePct`) |
| `ReceiveServicesOnReceipt` | 0 | 1: liniile de servicii ale comenzii pot fi confirmate pe NIR (4.9); 0: serviciile le consumă doar factura |
| `ReceiptPhotoRequired` | 0 | 1: diferențele de tip deteriorat cer cel puțin o fotografie |
| `TransportUitCheck` | 1 | 0 fără verificare · 1 avertizare · 2 blocare, pentru retururile cu articole marcate e-Transport fără cod UIT (9) |

Furnizorul primește (în `SupplierTerms`, A1 §3.4) `ReceiptMinShelfLifePct NULL`, pe lângă `ReceiptTolerancePct` deja existent.

### 3.7 Stările NIR-ului

| Stare | Cum se ajunge | Ce se poate face |
| --- | --- | --- |
| 1 Ciornă | Creare (manuală sau generată) | Modificare liberă; legăturile spre sursă sunt „în ciornă” și rezervă cantitatea (Nucleu §3.6 regula 5) |
| 2 În numărare | Doar recepția oarbă: deschiderea numărării | Gestionarul scanează și numără; nu vede `DocQty` și `ExpectedQty`; „Termină numărarea” → Ciornă, cu diferențele calculate |
| 3 Validat | Validarea (4.6) | Tipărire, PV, factură (A5), retur (4.11), stornare (4.10) |
| 4 Stornat | Stornarea integrală | Doar citire |
| 9 Anulat | Anularea unei ciorne | Doar citire; legăturile în ciornă se șterg (Nucleu) |

Starea „parțial facturat” sau „returnat parțial” nu e stare: se calculează din legăturile `INVOICE` și `RETURN`.

## 4. Fluxuri principale

### 4.1 Sosirea mărfii și avizul

1. Camionul sosește. Gestionarul sau portarul deschide „Recepții de azi” (ecranul `a4-01`): comenzile cu livrare așteptată azi sau întârziate, din `IPurchaseOrderSupply`, plus avizele sosite și NIR-urile în lucru.
2. Pe comanda găsită alege „Înregistrează avizul” (`AV-CF`): numărul și data avizului furnizorului, mașina, șoferul, UIT-ul (dacă transportul e monitorizat în e-Transport). Liniile se preiau din comandă (restul `DELIVER`) și se corectează la cantitățile de pe aviz. Cu `AV-MAN` avizul se înregistrează fără comandă.
3. Avizul e opțional (decizia 2). Când furnizorul aduce factura odată cu marfa, NIR-ul se face din factură (`NIR-FF`, declanșat din A5) sau direct din comandă, cu factura înregistrată ulterior.

### 4.2 NIR-ul din comandă sau din aviz

1. „NIR nou” pe aviz (`NIR-AV`) sau pe comandă (`NIR-CF`) deschide asistentul de generare din Nucleu (`GenerateFromSourcesCommand<GoodsReceipt>`), cu filtrele `SAME_SUPPLIER`, `SAME_WAREHOUSE`, `STOCK_LINES_ONLY` (A3 §6). Se pot alege mai multe comenzi sau avize ale aceluiași furnizor.
2. **Gestiunea** se propune în ordinea: gestiunea comenzii (`DeliveryWarehouseId`) → regula depozitului pentru grupa articolului (S1 §3.8) → `SupplierTerms.DefaultWarehouseId` → `PurchaseSettings.DefaultReceiptWarehouseId`. Dacă liniile ajung în gestiuni diferite, se creează câte un NIR pe gestiune (regula 1). Gestiunea aleasă în asistent („Gestiunea în care intră marfa”) are prioritate; comanda fără gestiune (A3 3.1, `DeliveryWarehouseId` opțională din 2026-12-08) o cere (`PURCH_RECEIPT_WAREHOUSE_INVALID`), astfel încât aceeași comandă poate intra, pe NIR-uri succesive, în gestiuni diferite. Implementat azi: alegerea din asistent și gestiunea comenzii; restul lanțului de propuneri este de făcut.
3. Comportamentele `GoodsReceipt.FromOrder` și `GoodsReceipt.FromDeliveryNote` mapează linia: variantă, UM, preț, reducere, TVA, centru de cost, proiect; `DocQty` din aviz (sau restul comenzii, fără aviz), `ExpectedQty` = restul sursei, `CountedQty` = `AcceptedQty` = `DocQty` când recepția nu e oarbă. Lotul și termenul declarate pe aviz se propun pe rândul de urmărire. Legăturile `RECEIVE` se scriu „în ciornă”; pe `NIR-AV` se consumă și linia de comandă din spatele avizului (A1 §3.2).
4. Gestionarul verifică fizic, corectează cantitățile numărate, completează loturile (4.4) și decide diferențele (4.5).
5. Validează (4.6).

Exemplu (ecranul `a4-02`): pe 26.11, seara, sosește restul comenzii `CF 2280` de la Izvorul Carpaților, cu avizul `IC 5530`: 161 de baxuri de APA05 (1.932 buc, cu 12 peste restul de 1.920) și 600 buc APA15. Andreea Pop generează NIR-ul cu tranzacția `NIR-CF-PAL` (va primi numărul 4487 la validare; în ciornă se identifică prin furnizor și aviz) (toleranță 2%, A1 §4.1), deci plusul de 12 buc (0,6%) e acceptat fără drept special. Pe 27.11 dimineață scanează etichetele GS1 ale paleților: APA05 lotul `L2611-26`, fabricat pe 24.11.2026, termen 24.11.2027; APA15 lotul `L2611-27`, termen 25.11.2027. Ambele modele au `ReceiptQuarantine = 1`, deci loturile vor intra în carantină. Valoarea: 1.932 × 1,2100 = 2.337,72 + 600 × 2,0500 = 1.230,00, total 3.567,72 lei fără TVA.

### 4.3 Recepția oarbă

Folosită când firma vrea ca gestionarul să numere efectiv, nu să confirme o cifră (decizia 3). Se activează pe tranzacție (de exemplu o copie `NIR-AV-ORB`) sau pe firmă.

1. NIR-ul generat intră în starea „În numărare”. Gestionarul vede doar articolele (cod, denumire, codul furnizorului, UM, ambalajul), fără cantitatea de pe aviz, fără cea comandată și fără prețuri (dacă nu are `Purch.PriceList.View`).
2. Numără: tastează cantitatea sau scanează (fiecare scanare GS1 adaugă cantitatea ambalajului citit, `IGs1BarcodeParser`, S4 §3.8; GTIN-ul identifică varianta și UM-ul, AI 30 sau 37 cantitatea). Un cod necunoscut se poate asocia pe loc cu o variantă, dacă utilizatorul are `Purch.SupplierItem.Manage`, și se salvează în catalogul furnizorului (A1 §3.5).
3. „Termină numărarea” fixează `CountedQty` și trece NIR-ul în Ciornă. Abia acum apar `DocQty` și diferențele.
4. Cu `BlindRecountAllowed = 1`, gestionarul poate cere o singură renumărare a liniilor cu diferențe: liniile respective își ascund din nou cantitatea așteptată, iar a doua numărare înlocuiește prima (ambele rămân în istoric).
5. Validarea înainte de închiderea numărării e refuzată (`53305`).

### 4.4 Loturi, termene, serii și carantină

- **Captarea**: pe fiecare linie cu `TrackingMode` ≥ 1 se completează unul sau mai multe rânduri de urmărire. Cititorul GS1 completează varianta (AI 01), lotul (AI 10), termenul (AI 17), data fabricației (AI 11) și seria (AI 21) dintr-o singură scanare. Cu `LotNumbering = 2` (S4) lotul se generează la validare și câmpul rămâne gol.
- **Termenul propus**: dacă lipsește de pe etichetă și modelul are `ShelfLifeDays`, termenul = data fabricației + durata (S4 §3.2). Termenul înaintea datei recepției cere dreptul `Inv.Lot.ReceiveExpired` (S4).
- **Termenul rămas la recepție**: cu `ReceiptMinShelfLifePct` > 0, dacă `(ExpiryDate − ReceiptDate) / ShelfLifeDays` < prag, linia primește automat diferența „termen prea scurt” cu decizia propusă Refuzat.
- **Seriile**: cu `SerialCaptureMode = 1` se scanează fiecare serie (un rând pe serie; dubluri refuzate de S4, `54460` pentru lipsă); cu `SerialCaptureMode = 2` linia intră doar pe cantitate (S4 §3.5).
- **Carantina**: NIR-ul doar afișează că loturile vor intra în carantină (din `ReceiptQuarantine`, S4 §3.1); starea o pune Stocuri la `PostAsync` (S4 §4.1). Responsabilul de calitate primește notificarea „lot nou în carantină” și eliberează sau blochează lotul în S4. Pentru articolele fără lot care cer carantină, regula S4 rămâne: carantina se face prin gestiune dedicată, deci NIR-ul se face direct în gestiunea de carantină.

### 4.5 Diferențe, comisie și proces-verbal

1. La salvare, A4 compară pe fiecare linie `DocQty`, `CountedQty` și ce a marcat gestionarul ca neconform, și propune rândurile de diferență cu decizia implicită din 3.4.
2. **Toleranța**: plusul acceptat peste restul sursei este verificat față de toleranța tranzacției (Nucleu `50045` pentru consumul sursei). Dacă depășește, validarea e refuzată (`53303`), cu excepția utilizatorului cu `Purch.Receipt.AcceptOverTolerance`, care acceptă cu motiv (decizia 6). Alternativa e refuzul plusului.
3. **Comisia**: dacă `CommitteeRequired = 1`, validarea cere PV-ul cu cel puțin doi membri ai comisiei gestiunii, dintre care un președinte (`53307`). Membrii se propun din comisia gestiunii; se poate adăuga un delegat al transportatorului sau al furnizorului (nume, act de identitate, opțional).
4. **PV-ul** primește număr din seria `PVR` la validarea NIR-ului, se tipărește pentru semnare și se trimite furnizorului (buton „Trimite furnizorului”, email cu PDF-ul și fotografiile). Furnizorul primește lista lipsurilor și a refuzurilor, cu cererea de completare sau de notă de credit.
5. Linia comenzii rămâne cu restul deschis (regula 5), iar urmărirea din A3 o arată ca restanță. Dacă furnizorul anunță că nu mai livrează, achizitorul închide restul pe comandă.

Exemplu (ecranele `a4-03` și `a4-04`): pe 27.11 sosește de la Furnizor Ambalaje SRL avizul `FA 3107` pentru comanda `CF 2289`: 200 role FOLIE23 la 38,5000 și 960 buc BANDA48 la 4,1000. Tranzacția folosită de Andreea Pop este `NIR-AV-ORB`, deci numără fără să vadă avizul: 200 role FOLIE23, dintre care 4 cu miezul strivit, și 948 buc BANDA48. După „Termină numărarea” apar diferențele: FOLIE23, 4 role deteriorate (refuzate, cu fotografii); BANDA48, lipsă 12 buc (reclamate). Renumărarea BANDA48 confirmă 948. Cum există diferențe refuzate și reclamate, NIR 4490 cere comisie: Gheorghe Ilie (președinte), Andreea Pop, Mihai Stan, plus șoferul Vasile Rus ca delegat al transportatorului. Intră în stoc 196 role FOLIE23 (7.546,00 lei) și 948 buc BANDA48 (3.886,80 lei), total 11.432,80 lei. PV-ul `PVR 0017` pleacă la furnizor; pe `CF 2289` rămân deschise 4 role și 12 buc.

### 4.6 Validarea

Comanda `ValidateGoodsReceipt` rulează într-o singură tranzacție SQL (`NET-07`):

1. Verificări: stare Ciornă, numărare închisă (`53305`), gestiune și dată valide (`53302`, `53309`, `53315`), curs (`53313`), urmărire completă (`53304`), diferențe decise (`53306`), comisie (`53307`), toleranță (`53303`), termen (`53312`), preț cu amănuntul pentru gestiunile la amănunt (Stocuri `54008`, verificat înainte, ca mesajul să apară pe linie).
2. Numărul din seria `NIR` (Nucleu fluxul 4.2) și, dacă e cazul, numărul PV-ului din seria `PVR`.
3. `IStockLedger.PostAsync` cu un `StockMovementRequest` pe fiecare rând de urmărire al liniilor stocabile acceptate: `MovementTypeCode = RECEIPT_PURCHASE`, `SourceLineId` = Id-ul rândului de urmărire, `SourceRole = 1`, `InboundUnitCost` = `UnitCostRon`, `InboundAmount` = partea rândului din `NetAmountRon` al liniei, după cantitate (lipsește pe NIR-ul de import, unde costul complet e pe unitate), `NewLotCode` și `ExpiryDate` (sau `SerialId` nou, prin S4), `CostCenterId`, `ProjectId`. Răspunsul (`PostedMovementDto`) completează `StockMovementId`, `LotId`, `SerialId` pe rândurile de urmărire; lotul e cel al mișcării scrise, nu căutat după cod și termen, fiindcă la urmărirea numai pe lot Stocurile nu țin termenul scris pe NIR (R313).
4. Activarea legăturilor `RECEIVE` (Nucleu `IDocumentLinkService`), închiderea restului pe liniile marcate (`CloseSourceRemainder`) și închiderea automată sub `UnderDeliveryAutoClosePct`.
5. Istoricul stării (`core.DocumentStatusLog`) și evenimentul `ReceptieNIRValidata` în outbox (5.1), cu blocul contabil din 4.7. Mișcarea de stoc își scrie singură `MiscareStocValidata` (S2).
6. Dacă oricare pas eșuează, nu se salvează nimic.

După commit: A3 recalculează starea comenzii (închidere automată, livrări primite), avizul trece în „Recepționat” dacă e consumat integral, responsabilul de calitate e notificat pentru loturile în carantină, iar solicitanții referatelor legate (A2) primesc „marfa a sosit”.

### 4.7 Contarea recepției: contul `408` ca tampon uniform

Decizia 9. Contarea o face C2, din blocurile `Accounting` ale evenimentelor (`AccountingPayload` v1); A4 doar trimite sumele și cheile de cont.

| Moment | Notă | Sursa blocului |
| --- | --- | --- |
| NIR validat (gestiune la cost) | `371` (cheia `Stock`) = `408` (cheia nouă `GoodsReceivedNotInvoiced`), la costul mișcării | `MiscareStocValidata` (`RECEIPT_PURCHASE`, componenta `Cost`) |
| NIR validat (gestiune la amănunt) | `371` la `RetailAmount` = `408` costul + `378` adaosul + `4428` TVA-ul inclus în prețul de vânzare (S3 §3.7) | `MiscareStocValidata` |
| NIR validat, cantitatea încă nefacturată | `4428` (cheia `VatNotDue`) = `408`, TVA-ul de cumpărare al liniilor | `ReceptieNIRValidata` (componenta `Vat`) |
| Factura validată (A5), pentru liniile recepționate | `408` = `401`, valoarea NIR-ului; `4426` = `4428` TVA-ul preluat de pe NIR; diferența de preț față de NIR, prin `CA` (S3) | `FacturaFurnizorValidata` |
| Factura înaintea NIR-ului (`NIR-FF`, `FF-REC`) | Factura: `408` = `401` și `4426` = `401`. NIR-ul: `371` = `408`, fără partea de TVA (cantitatea e deja facturată) | Ambele |
| NIR-ul făcut din factură redevine nefacturat (A5 §4.11, R218) | `4428` = `408`, TVA-ul liniilor lui; la stornarea NIR-ului, aceeași notă cu minus | Nota „se refacturează”: `FacturaFurnizorValidata` (componenta `VatReceived`); stornarea internă a facturii și stornarea NIR-ului: `TvaReceptieNefacturata` |
| Retur validat | `408` = `371` la costul NIR-ului (cost impus, 4.11); dacă linia NIR-ului nu era facturată, și `408` = `4428` TVA-ul | `MiscareStocValidata` (`RETURN_TO_SUPPLIER`), `ReturFurnizorValidat` |
| Returul stornat | Notele de mai sus, inversate cu sumele lor: marfa prin mișcarea stornată, TVA-ul prin nota returului | `MiscareStocValidata` (stornarea), `ReturFurnizorStornat` |
| Factura de stornare pentru retur (A5) | `401` = `408` și `401` = `4426` (cu minus) | `FacturaFurnizorValidata` (storno) |
| Confirmare de prestare (4.9) | `6xx` (cheia `Expense`, după articol) = `408`; plus `4428` = `408` TVA-ul | `ReceptieNIRValidata` |

Astfel soldul contului `408` = recepții nefacturate − facturi nerecepționate, oricare ar fi ordinea documentelor (D2 din A1). A4 implementează `ISubledgerBalanceProvider` pentru rolul nou `GoodsReceivedNotInvoiced` (C3 §6): întoarce, la sfârșitul lunii, valoarea NIR-urilor nefacturate minus valoarea facturilor nerecepționate, pe furnizor; C3 o compară cu soldul `408`, iar diferența blochează închiderea, ca la stocuri. Tratamentul de final de lună al facturilor nerecepționate (marfa în curs de aprovizionare) se precizează în A5.

### 4.8 Recepția în gestiunile la preț cu amănuntul

Gestiunile cu `ValuationBasis = 2` (S1 §3.1) au prețul de intrare din lista cu amănuntul a gestiunii (`RetailPriceListId`, Vânzări 02.03). NIR-ul afișează pe fiecare linie prețul de vânzare cu TVA, valoarea la amănunt, TVA-ul inclus, adaosul în lei și în procente, ca pe formularul NIR pentru unitățile de desfacere cu amănuntul (decizia 11).

- Varianta fără preț în listă nu se poate recepționa (Stocuri `54008`); NIR-ul arată eroarea pe linie înainte de validare și deschide, pentru cine are dreptul, lista de prețuri din Vânzări.
- Adaosul negativ (preț de vânzare fără TVA sub cost) nu blochează, dar cere confirmare explicită la validare.
- Valoarea finală (`RetailAmount` pe mișcare) o calculează Stocuri la data recepției; NIR-ul păstrează valorile afișate pentru tipărire.

Exemplu (ecranul `a4-05`, formularul tipărit): NIR 4492 în gestiunea MAG-CJ1 (magazinul din Cluj), din avizul `IC 5538` al Izvorul Carpaților: 240 buc APA05 la 1,1600 (cost 278,40) cu prețul de vânzare 2,49 lei (TVA 11% inclus) și 120 buc APA15 la 1,9800 (cost 237,60) cu 3,99 lei. Valoarea la amănunt 1.076,40 lei, TVA inclus 106,67, adaos 453,73 (87,93% față de cost). Nota C2: `371` 1.076,40 = `408` 516,00 + `378` 453,73 + `4428` 106,67; separat, TVA-ul de cumpărare `4428` = `408` 56,76.

### 4.9 Servicii: confirmarea prestării

Implicit (`ReceiveServicesOnReceipt = 0`) liniile de servicii ale comenzii nu apar pe NIR (filtrul `STOCK_LINES_ONLY`); le consumă factura (`FF-CF`, A5), iar pentru închiderea comenzii linia de serviciu se socotește primită când e facturată integral (precizare la A3 §4.7). Linia „Transport” din `CF 2297` urmează acest drum.

Cu setarea 1, o copie a tranzacției `NIR-CF` cu filtrul `SERVICE_LINES_ONLY` produce o **confirmare de prestare**: un NIR cu linii de servicii, fără mișcare de stoc și fără rânduri de urmărire, contat ca cheltuială pe `408` (4.7), pe centrul de cost al liniei. E util pentru serviciile recurente facturate cu întârziere (mentenanță, pază), ca cheltuiala să intre în luna prestării.

**Precizări M2.4b (02.15, 09.12.2026): mijlocul fix recepționat înaintea facturii.** Pe NIR-ul manual, linia unui articol nestocabil poate fi marcată mijloc fix (`purch.GoodsReceiptLine.NonStockAssetKind` = 1, migrarea `2026.12.191`); fără marcaj, articolul nestocabil rămâne refuzat pe NIR-ul manual. Dacă NIR-ul e în lei și marcajul nu e dat, se propune din profilul de imobilizare al articolului și pragul Mijloacelor fixe (`IAssetLineKindProposer`). Linia marcată se contează „`231.PRL` = `408`” (componenta `AssetPending`, modelele `ReceptieNIRValidata` / `ReceptieNIRStornata`) în locul cheltuielii, intră în coada „Imobilizări de preluat” (`MFI-NIR`, grupul `ASSET_IN`) prin `IAssetPurchaseLineReader.ListReceiptLinesAsync` și blochează stornarea NIR-ului după preluare (regula 6 a Nucleului, `50046`). NIR-urile generate din comandă își păstrează liniile nestocabile ca servicii (4.9).

### 4.10 Stornarea NIR-ului

Folosită pentru o greșeală de operare (gestiune greșită, cantitate tastată greșit), nu pentru o relație comercială (decizia 13).

1. Se poate storna doar un NIR validat, fără factură legată (`53310`) și fără retur (`53311`), integral sau pe linii alese. NIR-ul făcut din factură (`NIR-FF`), cu costul corectat de o reducere de preț validată (A5 4.11, R212), se stornează numai după nota de reducere (`53325`, cu numărul ei în mesaj): altfel marfa ar ieși la costul redus, iar NIR-ul nou ar intra la prețul facturii. Exemplu: factură 10 × 10, reducere de 40; NIR-ul stornat și refăcut ar fi lăsat `371` = 100 și `408` = −40.
2. Stornarea creează un **NIR de stornare**: număr nou din seria `NIR`, aceleași linii, afișate și tipărite cu minus (stocate pozitiv, cu `IsReversal = 1` pe antet, 7), `ReversalOfId` spre original, data aleasă (implicit azi; data originalului doar dacă luna lui e deschisă).
3. `IStockLedger.ReverseAsync` stornează mișcările rândurilor de urmărire, la costul lor (S2 §4.6: stornarea refolosește costul mișcărilor stornate). Dacă din lot s-a ieșit deja, verificarea de stoc negativ din S2 decide (politica „blocat” refuză).
4. Legăturile `RECEIVE` ale liniilor stornate se dezactivează, deci restul comenzii sau al avizului crește la loc; o comandă închisă automat se redeschide.
5. Evenimentul `ReceptieNIRStornata` poartă blocul contabil cu semn opus, fără TVA-ul liniilor recepționate dintr-o factură, pe care NIR-ul nu l-a pus (dacă factura le-a eliberat între timp, îl scoate `TvaReceptieNefacturata`, R218); mișcările de stornare își publică propriul `MiscareStocValidata`.
6. Originalul trece în „Stornat” la stornarea integrală; la stornarea parțială rămâne „Validat”, cu liniile stornate marcate.

### 4.11 Returul la furnizor

1. **Din NIR** (`RT-NIR`, recomandat): pe NIR-ul validat, „Retur la furnizor” preia liniile cu restul returnabil (grupul `RETURN`, nu se returnează mai mult decât s-a recepționat). Lotul și seria sunt cele din NIR (`53318`). Se pot alege și loturi aflate în carantină sau blocate: S4 permite returul la furnizor din aceste stări.
2. **Manual** (`RT-MAN`): fără NIR, cu prețul introdus și dreptul `Purch.Return.Manual`; folosit pentru stocul inițial sau pentru retururile convenite comercial pe loturi vechi. Cantitatea, prețul, valoarea liniei și totalul au plaja coloanelor; peste ea, salvarea dă 400 pe câmp. La un articol pe loturi, linia fără lot scris iese din loturile alese de Stocuri (FEFO), iar costul ei e suma mișcărilor.
3. **Prețul și costul**: pe `RT-NIR` prețul (pentru furnizor) și costul unitar (pentru stoc) sunt cele ale liniei NIR-ului. Mișcarea `RETURN_TO_SUPPLIER` iese **la costul impus** al NIR-ului, transmis în `InboundUnitCost` (decizia 14, precizare la S3), cu valoarea cu care a intrat rândul de urmărire (`CostAmountRon`, în `InboundAmount`): rândul returnat tot, dintr-o dată sau pe rând, scoate exact cât a intrat, deci pe `408` nu rămâne rest (R313; 3 loturi din 10,00 lei intră și ies cu 3,33 + 3,34 + 3,33). Costul impus se aplică ca valoarea scăzută din stoc să fie egală cu ce se cere furnizorului. La CMP, Stocuri tratează ieșirea ca o intrare negativă și recalculează media; la FIFO și LIFO consumă stratul NIR-ului, când există, altfel straturile în ordinea metodei, iar diferența de cost devine ajustare (S3).
4. **Validarea**, într-o tranzacție SQL: numărul din seria `RT`, `IStockLedger.PostAsync` cu `RETURN_TO_SUPPLIER` (verificarea de stoc a lotului, `53319`), activarea legăturilor `RETURN`, `ReturFurnizorValidat` în outbox, verificarea UIT (9).
5. Returul se tipărește ca **aviz de însoțire a mărfii** și se poate trimite furnizorului pe email. Cu `ExpectCreditNote = 1`, returul apare în A5 ca „retur fără factură de stornare” până când `FS-RT` îl consumă (grupul `CREDIT`).
6. **Stornarea returului validat** (R216), pentru returul greșit sau la care furnizorul renunță: `ReverseSupplierReturn`, returul întreg, cu motiv (`53320`) și cu data aleasă (implicit azi; nu în viitor și nici înaintea returului, `53315`; într-o lună deschisă). Se creează un **retur de stornare**, validat, cu număr nou din seria `RT` și `ReversalOfId` spre original, cu aceleași linii; originalul trece în „Stornat”. Într-o singură tranzacție: mișcările se stornează la costul lor (`IStockLedger.ReverseAsync`), legăturile `RETURN` se dezactivează (marfa se poate returna din nou, iar NIR-ul nefacturat se poate storna), iar `ReturFurnizorStornat` inversează nota returului cu sumele ei. Stornarea nu se stornează (`53016`).
7. **Ordinea față de factură și de nota de credit** (hotărâtă de Aurelian, 29.12.2026): returul cu notă `FS-RT` nu se stornează; mesajul (`53324`) spune ce se face întâi: nota validată se stornează, cea în ciornă se anulează. Limita notei e pe linia de NIR (A5 §4.11), deci marfa facturată a unui retur se poate credita și din alt retur al aceleiași linii; atunci returul acela nu se stornează înaintea notei (tot `53324`, cu nota și returul ei în mesaj). Factura cu marfă returnată contată ca facturată nu se stornează intern cât returul e valabil (A5 §4.11, `53428`). Drumul complet al unei facturi greșite e deci: stornarea notei `FS-RT`, a returului, a facturii, apoi factura nouă, returul nou și nota nouă.

Exemplu (ecranul `a4-04` arată și returul legat): Mihaela Dobre (Responsabil calitate) găsește la lotul `L2611-15` de APA05 din NIR 4486 (în carantină) 20 de baxuri cu sigiliul deteriorat. Le blochează în S4, iar Andreea Pop face `RT 0031` din NIR 4486: 240 buc APA05, lotul `L2611-15`, la 1,2100, valoare 290,40 lei, TVA 11% 31,94 lei. NIR 4486 e deja facturat (`FF IC 77288`), deci nota e doar `408` = `371` 290,40, iar factura de stornare a furnizorului va închide `408` și va corecta TVA-ul (A5).

### 4.12 Cazuri limită

| Caz | Comportament |
| --- | --- |
| Marfa sosește fără nicio comandă | `NIR-MAN`, dacă rolul are tranzacția; prețul din lista furnizorului sau manual; achizitorul primește notificarea „recepție fără comandă”. De la un furnizor blocat, în firmă sau pe fișa partenerului, NIR-ul nou e refuzat (`53010`), ca avizul nou; ciorna de dinainte continuă (hotărât de Aurelian, R154, 24.12.2026). Obligativitatea comenzii se verifică la factură (A5, `RequiresOrder`) |
| Furnizorul livrează alt cod (substituție) | Linia comandată primește diferența „articol greșit” (refuzat sau rămasă deschisă), iar codul livrat se recepționează ca linie manuală, dacă tranzacția permite (A3 §4.9) |
| Furnizorul livrează în altă UM (bax în loc de bucată) | Cantitatea se convertește prin setul de UM al articolului; dacă UM-ul livrat nu e în set, linia se recepționează în UM de bază |
| Un aviz pentru două comenzi | `AV-CF` acceptă mai multe comenzi ale aceluiași furnizor; NIR-ul din aviz consumă fiecare linie de comandă prin legătura avizului |
| Două NIR-uri în ciornă din același aviz | Primul rezervă cantitatea (legături „în ciornă”); al doilea vede restul redus și, la depășire, `50045` |
| NIR cu dată în trecut, după ieșiri din aceeași variantă | Permis în luna deschisă; Stocuri pune cheia în coada de recalculare (S3 §4.3) |
| Comanda în EUR | NIR-ul la cursul BNR al zilei recepției; diferența față de cursul facturii se tratează în A5 (decizia 10) |
| Ambalaje returnabile (paleți EUR) primite cu marfa | Linie separată pe articolul de ambalaj, în gestiunea de ambalaje sau „la terți” (custodie, Stocuri S2); garanția SGR a recipientelor e linie fără stoc, pe factură (A5), nu intră în costul mărfii |
| Stocuri nelicențiat | NIR-ul se validează fără mișcare de stoc; contarea se face direct din `ReceptieNIRValidata` (`6xx` sau `371` după tipul articolului, cu `408`) |
| Lotul din NIR a fost deja vândut parțial, apoi se descoperă o neconformitate | Returul pe restul din stoc; pentru partea vândută, retragerea din S4 (`Recall`) |
| Gestionarul validează din greșeală în gestiunea greșită | Stornare (4.10) și NIR nou, dacă nu există factură; altfel transfer între gestiuni (Stocuri S2) |
| Furnizorul completează lipsa cu o livrare ulterioară | NIR nou din restul comenzii, fără legătură specială cu PV-ul; PV-ul se marchează „rezolvat prin completare” manual |

**Jurnalul de excepții (precizare din Achiziții A7, 27.11.2026).** Excepțiile aprobate în această parte se scriu în `purch.ExceptionLog` prin `IPurchaseExceptionWriter.WriteAsync`, în aceeași tranzacție cu documentul care le aprobă (A7 §3.5): recepția peste comandă în toleranță; decizia pe o diferență la recepție (refuz, acceptare, reclamație, cu PV-ul). Se scriu documentul, linia, furnizorul, valoarea în lei, cine a cerut, cine a aprobat și motivul.

## 5. Evenimente

### 5.1 Publicate

| Eveniment | Când | Conținut (pe lângă anvelopă) | Consumatori |
| --- | --- | --- | --- |
| `AvizFurnizorInregistrat` v1 | Salvarea avizului | `CompanyId`, `DeliveryNoteId`, `PartnerId`, `WarehouseId`, `SupplierDocNo`, `ArrivedAt`, liniile (variantă, cantitate de bază) | A3 (livrarea „sosită”), WMS (de recepționat) |
| `ReceptieNIRValidata` v1 | Validarea NIR-ului | `ReceiptId`, `Number`, `PartnerId`, `WarehouseId`, `ReceiptDate`, `CurrencyCode`, `ExchangeRate`, liniile (variantă, cantitate acceptată, refuzată, preț, cost în lei, loturi), legăturile sursă, blocul `Accounting` (componenta `Vat` pe cantitatea nefacturată; `Expense` pentru confirmările de prestare) | A3 (închidere, livrări), A2 (notificare solicitanți), A5 (de facturat), A7, Finanțe C2, Raportare |
| `ReceptieNIRStornata` v1 | Stornarea | `ReceiptId`, `ReversalReceiptId`, liniile stornate, blocul `Accounting` cu semn opus | A3 (redeschidere), A5, C2 |
| `TvaReceptieNefacturata` v1 | Stornarea internă a facturii din care s-a făcut NIR-ul (A5 §4.11, R218), la data ei, dar nu înaintea datei contabile a NIR-ului; cu minus, stornarea NIR-ului eliberat | `ReceiptId`, `ReceiptNumber`, `PartnerId`, `AccountingDate`, blocul `Accounting` (componenta `Vat`, pe liniile NIR-ului) | C2 (modelul cu același nume, `4428` = `408`) |
| `DiferenteReceptieConstatate` v1 | Validarea unui NIR cu diferențe | `ReceiptId`, `ReportId`, diferențele (tip, cantitate, decizie, motiv) | A7 (calitatea livrărilor), A5 (de reclamat), notificarea achizitorului |
| `ReturFurnizorValidat` v1 | Validarea returului | `ReturnId`, `Number`, `PartnerId`, liniile (variantă, lot, cantitate, preț, cost), `ExpectCreditNote`, blocul `Accounting` (componenta `Vat`, doar pentru liniile NIR nefacturate) | A5 (aștepta `FS-RT`), A7, C2 |
| `ReturFurnizorStornat` v1 | Stornarea returului (4.11) | `ReturnId`, `ReversalReturnId`, `ReversalNumber`, `PartnerId`, `WarehouseId`, `ReversalDate`, liniile stornării cu cantități pozitive, blocul `Accounting` fără sume, cu `ReversedDocumentId` = returul stornat | C2 (nota returului inversată cu sumele ei) |

### 5.2 Consumate

| Eveniment | De la | Ce face A4 |
| --- | --- | --- |
| `ComandaFurnizorModificata` v1, `ComandaFurnizorInchisa` v1 | A3 | Avertizează NIR-urile în ciornă din comanda modificată sau închisă (cantitatea așteptată se recalculează la deschidere) |
| `FacturaFurnizorValidata` v1 | A5 | Invalidează cache-ul listei NIR (starea „facturat”, calculată); nimic de scris |
| `StareLotModificata` v1 | Stocuri S4 | Lista „Recepții de azi” arată loturile eliberate sau blocate din carantină |
| `FurnizorBlocat` v1 | A1 | NIR-urile în ciornă ale furnizorului primesc avertizarea; recepția mărfii deja sosite rămâne permisă, din comandă, din aviz sau din ciorna existentă; NIR-ul manual nou e refuzat (`53010`, R154) |

## 6. Contracte publice (`Erp.Purchasing.Contracts`, partea A4)

```csharp
public enum GoodsReceiptStatus : byte { Draft = 1, Counting = 2, Validated = 3, Reversed = 4, Cancelled = 9 }
public enum ReceiptDiscrepancyKind : byte { Shortage = 1, Surplus = 2, Damaged = 3, WrongItem = 4, ShortShelfLife = 5 }
public enum ReceiptDiscrepancyDecision : byte { Accepted = 1, Refused = 2, Claimed = 3 }
public enum SupplierDocKind : byte { DeliveryNote = 1, Invoice = 2, None = 3 }

public sealed record GoodsReceiptSummaryDto(long Id, string? Number, int PartnerId, int WarehouseId, DateOnly ReceiptDate,
    GoodsReceiptStatus Status, string CurrencyCode, decimal NetAmount, decimal NetAmountRon, decimal InvoicedPct, bool HasDiscrepancies);

// Citit de A5 (factura din NIR-uri, potrivirea comandă–NIR–factură) și de A6 (repartizarea costurilor)
public interface IGoodsReceiptReader
{
    Task<GoodsReceiptSummaryDto?> GetAsync(long receiptId, CancellationToken ct);
    Task<IReadOnlyList<GoodsReceiptLineForInvoiceDto>> GetLinesForInvoiceAsync(long receiptId, CancellationToken ct);
}
public sealed record GoodsReceiptLineForInvoiceDto(long LineId, int ItemVariantId, int UomId, decimal AcceptedQty, decimal UnitPrice,
    decimal DiscountPct, int VatRateId, decimal UnitCostRon, long? SourceOrderLineId, IReadOnlyList<long> StockMovementIds);

// Citit de C3 (concordanța contului 408), implementează ISubledgerBalanceProvider cu rolul GoodsReceivedNotInvoiced
public interface IReceivedNotInvoiced
{
    Task<IReadOnlyList<ReceivedNotInvoicedRow>> GetAsync(int companyId, DateOnly asOf, CancellationToken ct);
}
public sealed record ReceivedNotInvoicedRow(int PartnerId, long DocumentId, string DocumentType, string Number, DateOnly Date,
    decimal NetAmountRon, decimal VatAmountRon);   // NIR nefacturat cu plus, factură nerecepționată cu minus
```

Implementarea `ILinkableDocumentSource` pentru `SupplierDeliveryNote` expune `Qty` pe linie (grupul `RECEIVE`), iar pentru `GoodsReceipt` expune `AcceptedQtyBase` (grupurile `INVOICE`, `RETURN`, `LANDED`), cu filtrele `SAME_SUPPLIER`, `SAME_WAREHOUSE`, `NOT_INVOICED`.

Comenzi interne A4 (MediatR): `SaveDeliveryNote`, `CancelDeliveryNote`, `SaveGoodsReceipt`, `StartReceiptCount`, `RecordReceiptScan`, `FinishReceiptCount`, `RequestRecount`, `DecideReceiptDiscrepancy`, `SaveReceiptReport`, `SendReceiptReport`, `ValidateGoodsReceipt`, `ReverseGoodsReceipt`, `CancelGoodsReceipt`, `SaveSupplierReturn`, `ValidateSupplierReturn`, `ReverseSupplierReturn`, `SaveReceiptCommittee`. Generarea folosește comportamentele `DeliveryNote.FromOrder`, `GoodsReceipt.FromOrder`, `GoodsReceipt.FromDeliveryNote`, `GoodsReceipt.Manual`, `SupplierReturn.FromReceipt`, `SupplierReturn.Manual` (A1 §3.2). Interogări: `ListReceiptsToday`, `ListGoodsReceipts`, `ListDeliveryNotesPending`, `ListSupplierReturns`, `GetReceiptPrint`.

## 7. Schema SQL `purch` (partea A4)

| Tabel | Cheie primară | Chei unice / străine principale | Indecși suplimentari |
| --- | --- | --- | --- |
| `purch.SupplierDeliveryNote` | `Id bigint` | UX `(CompanyId, Number)`; UX `(CompanyId, PartnerId, SupplierDocKey, YEAR(SupplierDocDate))` prin coloană calculată persistată; FK `PartnerId`, `WarehouseId`, `DepotId`, `CarrierPartnerId` | `(CompanyId, Status) INCLUDE (PartnerId, ArrivedAt)` |
| `purch.SupplierDeliveryNoteLine` | `Id bigint` | UQ `(NoteId, LineNo)`; FK `NoteId`, `ItemVariantId`, `UomId` | — |
| `purch.GoodsReceipt` | `Id bigint` | UX `(CompanyId, Number) WHERE Number IS NOT NULL`; FK `TransactionTypeId`, `PartnerId`, `WarehouseId`, `DepotId`, `CurrencyCode`, `ReversalOfId` | `(CompanyId, Status, ReceiptDate) INCLUDE (PartnerId, WarehouseId, NetAmountRon)`; `(PartnerId, ReceiptDate)`; `(CompanyId, ReceiptDate DESC, Id DESC)` |
| `purch.GoodsReceiptLine` | `Id bigint` | UQ `(ReceiptId, LineNo)`; FK `ReceiptId`, `ItemVariantId`, `UomId`, `VatRateId`, `CostCenterId`, `ProjectId` | `(ItemVariantId) INCLUDE (ReceiptId, AcceptedQtyBase)` |
| `purch.GoodsReceiptLineTracking` | `Id bigint` | UQ `(LineId, Seq)`; FK `LineId`, `LotId`, `SerialId`; UX `(LineId, SerialNo) WHERE SerialNo IS NOT NULL` | `(LotId)` |
| `purch.GoodsReceiptDiscrepancy` | `Id bigint` | FK `LineId`, `ReasonId` | `(LineId)` |
| `purch.ReceiptReport` | `Id bigint` | UX `(CompanyId, Number) WHERE Number IS NOT NULL`; UQ `(ReceiptId)` | — |
| `purch.ReceiptReportMember` | `Id bigint` | FK `ReportId`, `UserId NULL` | — |
| `purch.ReceiptCommitteeMember` | `Id int` | UQ `(WarehouseId, UserId)`; FK `WarehouseId`, `UserId` | — |
| `purch.SupplierReturn` | `Id bigint` | UX `(CompanyId, Number) WHERE Number IS NOT NULL`; UX `(ReversalOfId) WHERE ReversalOfId IS NOT NULL`; FK `PartnerId`, `WarehouseId`, `ReasonId`, `ReversalOfId` | `(CompanyId, Status, ReturnDate)` |
| `purch.SupplierReturnLine` | `Id bigint` | UQ `(ReturnId, LineNo)`; FK `ReturnId`, `ItemVariantId`, `LotId`, `SerialId`, `SourceReceiptLineId`, `InvoiceId` | `(SourceReceiptLineId)`, `(InvoiceId) WHERE InvoiceId IS NOT NULL` |

`SupplierDocKey` e coloană calculată persistată (`UPPER(REPLACE(SupplierDocNo, ' ', ''))`), ca „IC 5530” și „ic5530” să fie același aviz pe baza case sensitive (`SQL-21`).

Exemplu de tabel complet:

```sql
CREATE TABLE purch.GoodsReceiptLine (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_GoodsReceiptLine PRIMARY KEY,
    ReceiptId             bigint            NOT NULL CONSTRAINT FK_GoodsReceiptLine_Receipt REFERENCES purch.GoodsReceipt(Id),
    LineNo                smallint          NOT NULL,
    ItemVariantId         int               NOT NULL CONSTRAINT FK_GoodsReceiptLine_Variant REFERENCES core.ItemVariant(Id),
    UomId                 int               NOT NULL CONSTRAINT FK_GoodsReceiptLine_Uom REFERENCES core.Uom(Id),
    UomFactor             decimal(19,6)     NOT NULL,                       -- UM de cumpărare → UM de bază, copiat la creare
    IsService             bit               NOT NULL CONSTRAINT DF_GoodsReceiptLine_IsService DEFAULT (0),
    DocQty                decimal(19,6)     NULL,
    ExpectedQty           decimal(19,6)     NULL,
    CountedQty            decimal(19,6)     NOT NULL CONSTRAINT DF_GoodsReceiptLine_Counted DEFAULT (0),
    AcceptedQty           decimal(19,6)     NOT NULL CONSTRAINT DF_GoodsReceiptLine_Accepted DEFAULT (0),
    RefusedQty            decimal(19,6)     NOT NULL CONSTRAINT DF_GoodsReceiptLine_Refused DEFAULT (0),
    AcceptedQtyBase       AS (CONVERT(decimal(19,6), AcceptedQty * UomFactor)) PERSISTED,
    UnitPrice             decimal(19,6)     NOT NULL,
    DiscountPct           decimal(9,4)      NOT NULL CONSTRAINT DF_GoodsReceiptLine_Disc DEFAULT (0),
    VatRateId             int               NOT NULL CONSTRAINT FK_GoodsReceiptLine_Vat REFERENCES core.VatRate(Id),
    NetAmount             decimal(19,4)     NOT NULL,
    NetAmountRon          decimal(19,4)     NOT NULL,
    UnitCostRon           decimal(19,6)     NOT NULL,                       -- pe UM de bază; InboundUnitCost pentru stoc
    RetailUnitPrice       decimal(19,6)     NULL,
    RetailAmount          decimal(19,4)     NULL,
    RetailVatAmount       decimal(19,4)     NULL,
    MarkupAmount          decimal(19,4)     NULL,
    CostCenterId          int               NULL CONSTRAINT FK_GoodsReceiptLine_CostCenter REFERENCES core.CostCenter(Id),
    ProjectId             int               NULL CONSTRAINT FK_GoodsReceiptLine_Project REFERENCES core.Project(Id),
    CloseSourceRemainder  bit               NOT NULL CONSTRAINT DF_GoodsReceiptLine_Close DEFAULT (0),
    Notes                 nvarchar(500)     NULL,
    RowVersion            rowversion        NOT NULL,
    CONSTRAINT UQ_GoodsReceiptLine UNIQUE (ReceiptId, LineNo),
    CONSTRAINT CK_GoodsReceiptLine_Qty CHECK (CountedQty >= 0 AND AcceptedQty >= 0 AND RefusedQty >= 0 AND AcceptedQty + RefusedQty = CountedQty),
    CONSTRAINT CK_GoodsReceiptLine_Retail CHECK ((RetailUnitPrice IS NULL AND RetailAmount IS NULL) OR (RetailUnitPrice IS NOT NULL AND RetailAmount IS NOT NULL))
);
CREATE INDEX IX_GoodsReceiptLine_Variant ON purch.GoodsReceiptLine (ItemVariantId) INCLUDE (ReceiptId, AcceptedQtyBase);
```

NIR-ul de stornare are antetul cu `IsReversal = 1` și `ReversalOfId`; liniile lui păstrează cantitățile **pozitive** (deci `CK_GoodsReceiptLine_Qty` rămâne valabil), iar semnul îl aplică procedurile: `ReverseAsync` la stoc, minusul la tipărire și în rapoarte, semnul opus în blocul contabil. Așa nu există două reguli de verificare în același tabel.

Proceduri: `purch.usp_DeliveryNote_Save`, `purch.usp_GoodsReceipt_Save` (antet, linii, urmărire, diferențe din TVP-uri, `SP-07`, cu `RowVersion`, `SP-18`), `purch.usp_GoodsReceipt_FinishCount`, `purch.usp_GoodsReceipt_ValidateChecks` (toate verificările din 4.6 pasul 1, pe seturi, întoarce lista de erori pe linii), `purch.usp_GoodsReceipt_Validate` (stare, număr, legături; apelul `PostAsync` se face din C#, în aceeași tranzacție, `NET-07`), `purch.usp_GoodsReceipt_Reverse`, `purch.usp_ReceiptReport_Save`, `purch.usp_SupplierReturn_Save`, `purch.usp_SupplierReturn_Validate`, `purch.usp_SupplierReturn_Reverse`, `purch.usp_Receipts_Today` (`SP-11`), `purch.usp_ReceivedNotInvoiced` (pentru C3 și raportul `408`).

| Cod SQL | Cod API | HTTP | Când apare |
| --- | --- | --- | --- |
| 53301 | `PURCH_RECEIPT_NOT_EDITABLE` | 409 | Modificarea unui NIR validat, stornat sau anulat |
| 53302 | `PURCH_RECEIPT_WAREHOUSE_INVALID` | 409 | Gestiune a altei firme, inactivă, blocată la intrare sau linie în altă gestiune decât antetul |
| 53303 | `PURCH_RECEIPT_OVER_TOLERANCE` | 409 | Cantitate acceptată peste restul sursei plus toleranță, fără `Purch.Receipt.AcceptOverTolerance` |
| 53304 | `PURCH_RECEIPT_TRACKING_INCOMPLETE` | 400 | Termen sau serie lipsă, lot ori serie pe un articol care nu se urmărește așa, ori suma rândurilor de urmărire diferită de cantitatea acceptată. Lotul lipsă îl refuză Stocurile (`54453`, `INV_LOT_REQUIRED`; nota de implementare A4.2, punctul 5) |
| 53305 | `PURCH_RECEIPT_COUNT_NOT_FINISHED` | 409 | Validarea unei recepții oarbe înainte de închiderea numărării |
| 53306 | `PURCH_RECEIPT_DISCREPANCY_UNDECIDED` | 409 | Diferență fără decizie sau fără motiv |
| 53307 | `PURCH_RECEIPT_COMMITTEE_REQUIRED` | 409 | PV lipsă sau cu mai puțin de doi membri ai comisiei (fără președinte) când comisia e cerută |
| 53309 | `PURCH_RECEIPT_PERIOD_CLOSED` | 409 | Data contabilă într-o lună închisă la Stocuri |
| 53310 | `PURCH_RECEIPT_REVERSAL_INVOICED` | 409 | Stornarea unui NIR (sau a unor linii) cu factură legată |
| 53311 | `PURCH_RECEIPT_REVERSAL_RETURNED` | 409 | Stornarea unui NIR cu retur legat |
| 53312 | `PURCH_RECEIPT_SHELF_LIFE_SHORT` | 409 | Termen rămas sub prag acceptat fără `Purch.Receipt.AcceptShortShelfLife`; pe factura cu recepție, orice lot sub prag (A5 §4.3, R313) |
| 53313 | `PURCH_RECEIPT_EXCHANGE_RATE_MISSING` | 409 | NIR în valută fără curs BNR la data recepției |
| 53314 | `PURCH_RECEIPT_SERVICE_NOT_ALLOWED` | 400 | Linie de serviciu pe NIR cu `ReceiveServicesOnReceipt = 0` sau pe o tranzacție de stoc |
| 53315 | `PURCH_RECEIPT_DATE_INVALID` | 400 | Data recepției în viitor sau înaintea datei comenzii sau avizului |
| 53316 | `PURCH_DELIVERY_NOTE_DUPLICATE` | 409 | Același număr de aviz al furnizorului în același an |
| 53317 | `PURCH_DELIVERY_NOTE_HAS_RECEIPT` | 409 | Modificarea liniilor unui aviz cu NIR legat |
| 53318 | `PURCH_RETURN_TRACKING_MISMATCH` | 409 | Lot sau serie pe retur care nu provine din NIR-ul sursă |
| 53319 | `PURCH_RETURN_STOCK_INSUFFICIENT` | 409 | Lotul sau varianta nu mai are stoc în gestiune pentru retur |
| 53320 | `PURCH_RETURN_REASON_REQUIRED` | 400 | Retur fără motiv |
| 53321 | `PURCH_RECEIPT_MIXED_SOURCES` | 400 | Generarea unui NIR din surse cu furnizori sau monede diferite |
| 53322 | `PURCH_TRANSPORT_UIT_REQUIRED` | 409 | Retur cu articole marcate e-Transport, peste praguri, fără cod UIT, cu `TransportUitCheck = 2` |
| 53323 | `PURCH_RECEIPT_PHOTO_REQUIRED` | 400 | Diferență „deteriorat” fără fotografie, cu `ReceiptPhotoRequired = 1` |
| 53324 | `PURCH_RETURN_HAS_CREDIT_NOTE` | 409 | Stornarea unui retur cu notă de credit (`FS-RT`) validată sau în ciornă; mesajul numește nota de stornat ori de anulat întâi |
| 53325 | `PURCH_RECEIPT_HAS_REBATE` | 409 | Stornarea unui NIR (sau a unor linii) cu costul corectat de o notă de reducere de preț validată; mesajul numește nota de stornat întâi |

Codul `53308` e rezervat (prețul cu amănuntul lipsă e eroarea Stocuri `54008`).

## 8. Permisiuni și roluri

| Permisiune | Ce permite |
| --- | --- |
| `Purch.DeliveryNote.Manage` | Înregistrarea și anularea avizelor |
| `Purch.Receipt.View` | NIR-urile gestiunilor la care are acces (prețurile doar cu `Purch.PriceList.View`) |
| `Purch.Receipt.Edit` | Creare, numărare, diferențe, PV |
| `Purch.Receipt.Validate` | Validarea |
| `Purch.Receipt.Reverse` | Stornarea |
| `Purch.Receipt.EditPrice` | Prețul pe `NIR-MAN` sau diferit de sursă |
| `Purch.Receipt.AcceptOverTolerance` | Acceptarea unui plus peste toleranță, cu motiv |
| `Purch.Receipt.AcceptShortShelfLife` | Acceptarea unui lot cu termen rămas sub prag |
| `Purch.Receipt.NoSupplierDoc` | NIR fără document al furnizorului |
| `Purch.ReceiptCommittee.Manage` | Comisia de recepție a gestiunii |
| `Purch.Return.Edit`, `Purch.Return.Validate`, `Purch.Return.Manual` | Returul la furnizor (`Purch.Return.Validate`: validarea și stornarea); returul fără NIR |

Accesul pe gestiune vine din drepturile pe gestiuni din Stocuri (S1). Roluri livrate: **Gestionar** (`DeliveryNote.Manage`, `Receipt.View`, `Receipt.Edit`, `Receipt.Validate`, `Return.Edit`), **Șef depozit** (toate ale gestionarului, plus `Receipt.Reverse`, `AcceptOverTolerance`, `ReceiptCommittee.Manage`, `Return.Validate`), **Membru comisie** (`Receipt.View`, semnarea PV-ului), **Responsabil calitate** (`Receipt.View`, `AcceptShortShelfLife`, `Return.Edit`), **Achizitor** (`Receipt.View`, `Return.Edit`, `Return.Manual`), **Contabil furnizori** (`Receipt.View`, `Receipt.EditPrice`).

## 9. Cerințe legale și integrări

| Cerință | Ce înseamnă pentru A4 |
| --- | --- |
| OMFP 2634/2015 (documentele financiar-contabile) | NIR-ul (formularul 14-3-1A) ca document de recepție și de înregistrare în gestiune, numerotat continuu, cu cantitatea pe document, cea recepționată, prețul și valoarea, semnat de comisie și gestionar; varianta pentru unitățile cu amănuntul cu prețul de vânzare, adaosul și TVA-ul. Diferențele se consemnează în NIR și în PV. Avizul de însoțire a mărfii (14-3-6A) pentru retur |
| OMFP 1802/2014 (reglementările contabile) | Contul `408` pentru bunurile recepționate fără factură și `4428` pentru TVA-ul neexigibil; evidența la preț cu amănuntul (`378`, `4428`) |
| Codul fiscal (TVA, art. 282) | TVA-ul devine deductibil la primirea facturii; până atunci rămâne pe `4428` (4.7) |
| Legea contabilității 82/1991 | Documentul justificativ întocmit la momentul operațiunii; corectarea doar prin stornare (4.10) |
| OUG 41/2022 (e-Transport) | Codul UIT pe aviz la recepție (informativ, pentru verificarea transportului) și pe retur, când bunurile sunt cu risc fiscal ridicat peste pragurile legale sau transportul e intracomunitar; declararea efectivă în e-Transport se face prin 02.14 Integrări ANAF |
| HG 1074/2021 (sistemul garanție-returnare) | Garanția recipientelor nu intră în costul mărfii; linia de garanție se tratează la factură (A5) |
| Legislația sanitar-veterinară și siguranța alimentelor | Lotul și termenul obligatorii pe recepție pentru articolele cu `TrackingMode = 2` (S4); trasabilitatea înapoi până la furnizor |

Integrări externe: emailul (outbox Nucleu) pentru PV și retur; cititoarele de coduri de bare (tastatură, GS1); e-Transport prin 02.14. Interne: A1 (tranzacții, catalog, toleranțe), A3 (comanda), A5 (factura consumă NIR-ul), A6 (costuri de achiziție), Stocuri S2–S4 (`IStockLedger`, loturi, carantină, preț cu amănuntul), Finanțe C2 (contare), C3 (concordanța `408`).

## 10. Rapoarte

| Raport | Conținut | Utilizatori |
| --- | --- | --- |
| Recepții pe perioadă | NIR-uri pe furnizor, gestiune, articol: cantitate, valoare, diferențe | Șef depozit, Achizitor |
| Recepții nefacturate (`408`) la dată | NIR-urile nefacturate și facturile nerecepționate, pe furnizor, cu vechimea; totalul egal cu soldul `408` | Contabil furnizori, Contabil șef |
| Diferențe la recepție | Pe furnizor și tip: lipsuri, plusuri, deteriorate, termene scurte; PV-uri trimise și rezolvate | Achizitor, Șef achiziții, A7 |
| Avize nerecepționate | Avizele sosite fără NIR validat, cu vechimea | Șef depozit |
| Retururi la furnizori | Pe motiv și furnizor, cu starea notei de credit (primită sau așteptată) | Contabil furnizori, Achizitor |
| Loturi intrate în carantină | Din recepții, cu zilele petrecute în carantină și decizia (S4) | Responsabil calitate |

## 11. Ecrane principale

Tiparul comun: listă cu filtre → fișă cu tab-uri → istoric (`UI-08`). Machetele (HTML + PNG) sunt în [ecrane/a4-receptie/](ecrane/a4-receptie/).

| Ecran | Conținut principal | Machetă |
| --- | --- | --- |
| Recepții de azi | Ce e așteptat azi și întârziat (din comenzi), avizele sosite, NIR-urile în lucru, loturile din carantină | `a4-01-receptii-azi` |
| NIR cu loturi și carantină | NIR 4487 din `CF 2280`: scanarea GS1, loturile și termenele, plusul în toleranță, carantina | `a4-02-nir-loturi` |
| Recepție oarbă | NIR 4490 în numărare: articolele fără cantitate așteptată, scanările, renumărarea | `a4-03-receptie-oarba` |
| Diferențe, PV și retur | NIR 4490 după numărare: diferențele cu decizia, comisia, `PVR 0017`; returul `RT 0031` | `a4-04-diferente-pv` |
| NIR tipărit (amănunt) | Formularul NIR 4492 pentru MAG-CJ1, cu prețul de vânzare, adaosul și TVA-ul, plus nota contabilă | `a4-05-nir-amanunt` |

## 12. Criterii de acceptare și teste cheie

Fiecare criteriu are cel puțin un test automat marcat `[Trait("Criteriu", "02.04-A4-An")]` (`TST-01`).

| # | Criteriu | Test |
| --- | --- | --- |
| A4-A1 | NIR 4487 din `CF 2280` cu 1.932 buc APA05 (12 peste rest) e acceptat cu `NIR-CF-PAL` (2%) și refuzat cu `NIR-CF` (0%, `53303`); cu `AcceptOverTolerance` și motiv trece | Test de integrare |
| A4-A2 | Validarea NIR 4487 face, într-o singură tranzacție: numărul, două mișcări `RECEIPT_PURCHASE` cu loturile noi în carantină, legăturile active, închiderea `CF 2280`, evenimentul; o eroare la `PostAsync` anulează tot | Test de integrare (cu Stocuri) |
| A4-A3 | La recepția oarbă, API-ul nu întoarce `DocQty`, `ExpectedQty` și prețurile cât NIR-ul e „În numărare”; validarea înainte de închiderea numărării e refuzată (`53305`) | Test de integrare |
| A4-A4 | NIR 4490: 4 role refuzate și 12 buc reclamate nu intră în stoc și nu consumă comanda; `CF 2289` rămâne cu 4 role și 12 buc de primit; fără PV cu doi membri validarea e refuzată (`53307`) | Test de integrare |
| A4-A5 | Linie cu lot fără termen la `TrackingMode = 2` sau cu suma rândurilor diferită de cantitatea acceptată e refuzată (`53304`); cu `ReceiptMinShelfLifePct = 66`, un lot cu jumătate din termen primește diferența „termen prea scurt” | Test unitar + integrare |
| A4-A6 | Contarea: NIR 4487 dă `371` = `408` 3.567,72 și `4428` = `408` 392,45; după factura `FF-NIR`, soldul `408` al furnizorului pentru NIR 4487 e 0 | Test de integrare (cu C2, A5) |
| A4-A7 | NIR 4492 în MAG-CJ1: valoarea la amănunt 1.076,40, adaosul 453,73, TVA inclus 106,67; o variantă fără preț în listă e refuzată (`54008`) | Test de integrare (cu Stocuri S3) |
| A4-A8 | Stornarea unui NIR nefacturat creează NIR-ul de stornare (minus la tipărire și în stoc), reface restul comenzii și redeschide comanda închisă automat; stornarea unui NIR facturat e refuzată (`53310`) | Test de integrare |
| A4-A9 | `RT 0031` din NIR 4486 iese la costul NIR-ului (1,2100) chiar dacă CMP-ul gestiunii e altul; nu se poate returna alt lot (`53318`) sau mai mult decât s-a recepționat (Nucleu `50045`) | Test de integrare (cu Stocuri S3) |
| A4-A10 | `IReceivedNotInvoiced` la 30.11 întoarce exact soldul `408` din C2 pentru datele demo; un NIR necontat produce diferența raportată de C3 | Test de integrare (cu C3) |
| A4-A11 | Două ciorne de NIR din același aviz: a doua vede restul redus; numărul de aviz „ic 5530” e respins ca dublură a „IC 5530” (`53316`) | Test de integrare |
| A4-A12 | Toate procedurile A4 rulează corect pe baza case sensitive creată pe un server cu alt collation decât baza (`SQL_Latin1_General_CP1_CS_AS`; serverele case insensitive nu se folosesc, 08 D33) (`TST-09`) | Test de integrare |

Criteriile A4-A2, A4-A4 și A4-A6 sunt critice: ele decid ce intră în stoc, ce datorează firma furnizorului și cum arată contul `408`.

## Precizări la alte documente (aplicate pe 27.11.2026)

| Document | Precizarea |
| --- | --- |
| Stocuri S2 §3.2 | Documentul sursă al mișcării `RETURN_TO_SUPPLIER` este `SupplierReturn` (A1 §3.1), nu `GoodsReturn` |
| Stocuri S3 §3.1 | Pentru `RETURN_TO_SUPPLIER`, câmpul `InboundUnitCost` (când e completat) este costul impus al ieșirii: CMP tratează ieșirea ca intrare negativă, FIFO și LIFO consumă stratul NIR-ului sursă, diferența devine ajustare (decizia 14) |
| Finanțe C2 §3.2–3.3 (modelele și cheile de cont) | Rândul „Recepție de la furnizor (Achiziții)”: `371` = `408`; cheia de cont nouă `GoodsReceivedNotInvoiced` (implicit `408`) și `VatNotDue` (implicit `4428`); `408` intră în conturile cu `ManualPosting = 0` |
| Finanțe C3 | Rolul nou `GoodsReceivedNotInvoiced` în `ISubledgerBalanceProvider`, cu `408`, implementat de Achiziții (4.7) |
| A1 §3.7 | `QuarantineOnReceipt` citește `ReceiptQuarantine` (numele din S4), nu `RequiresQuarantine`; setările noi din 3.6; `SupplierTerms.ReceiptMinShelfLifePct` |
| A3 §4.7 | O linie de serviciu se socotește primită când e facturată integral (sau confirmată pe NIR, 4.9) |

## Decizii de validare

| # | Întrebare | Propunerea | Unde e aplicată | Stare |
| --- | --- | --- | --- | --- |
| 1 | Câte gestiuni pe un NIR | Un NIR = un furnizor și o gestiune; când liniile merg în gestiuni diferite, generatorul creează câte un NIR pe gestiune, din aceeași sursă | 2 regula 1, 4.2 | Decis de Aurelian (27.11.2026) |
| 2 | Avizul furnizorului | Opțional; se înregistrează la sosire (număr, mașină, UIT), nu mișcă stocul și servește la comparația „pe document” față de „numărat” | 3.1, 4.1 | Decis de Aurelian (27.11.2026) |
| 3 | Recepția oarbă | Se activează pe tranzacție sau pe firmă; gestionarul nu vede cantitățile și prețurile până închide numărarea; o singură renumărare a liniilor cu diferențe | 3.6, 4.3 | Decis de Aurelian (27.11.2026) |
| 4 | Cantitățile pe linie | Pe document, numărată, acceptată, refuzată; doar acceptatul intră în stoc, consumă sursa și se facturează | 2 regula 2, 3.3 | Decis de Aurelian (27.11.2026) |
| 5 | Diferențele | Cinci tipuri (lipsă, plus, deteriorat, articol greșit, termen prea scurt), fiecare cu decizie explicită (acceptat, refuzat, reclamat); restul comenzii rămâne deschis implicit | 3.4, 4.5 | Decis de Aurelian (27.11.2026) |
| 6 | Plusul peste toleranță | Refuzat la validare (`53303`), acceptat doar cu dreptul `Purch.Receipt.AcceptOverTolerance` și motiv | 4.5 | Decis de Aurelian (27.11.2026) |
| 7 | Comisia și PV-ul | Comisie pe gestiune; PV cerut implicit doar la diferențe refuzate sau reclamate (opțional și peste un prag valoric), cu minimum doi membri și un președinte; trimis furnizorului pe email cu fotografii | 3.4, 3.6, 4.5 | Decis de Aurelian (27.11.2026) |
| 8 | Lot, termen, serie și carantina | Rânduri de urmărire pe linie, completate prin scanare GS1; verificarea termenului rămas la recepție (setare în procente, implicit oprită); carantina după model, pusă de Stocuri | 3.3, 4.4 | Decis de Aurelian (27.11.2026) |
| 9 | Contarea recepției | Contul `408` ca tampon uniform: NIR `371` = `408` (+ `4428` = `408` TVA-ul, dacă nu e facturat), factura `408` = `401`, returul `408` = `371`; concordanța `408` la închiderea lunii | 4.7 | Decis de Aurelian (27.11.2026) |
| 10 | Cursul la NIR-ul în valută | Cursul BNR al zilei recepției; diferențele față de factură se tratează în A5, fără să se modifice NIR-ul | 3.2, 4.12 | Decis de Aurelian (27.11.2026) |
| 11 | Recepția la amănunt | Prețul de vânzare obligatoriu în lista gestiunii; NIR-ul arată adaosul și TVA-ul inclus; adaosul negativ cere doar confirmare | 4.8 | Decis de Aurelian (27.11.2026) |
| 12 | Serviciile | Implicit le consumă doar factura; opțional, confirmare de prestare pe NIR (fără stoc, contată pe cheltuială și `408`) | 3.6, 4.9 | Decis de Aurelian (27.11.2026) |
| 13 | Stornarea NIR-ului | Doar pentru NIR nefacturat și fără retur, integral sau pe linii, prin NIR de stornare cu număr nou; altfel retur la furnizor | 4.10 | Decis de Aurelian (27.11.2026) |
| 14 | Returul la furnizor | Preferat din NIR, cu lotul și seria din NIR; iese la costul NIR-ului (cost impus, precizare la S3); tipărit ca aviz de însoțire, cu UIT când legea îl cere | 3.5, 4.11 | Decis de Aurelian (27.11.2026) |

## Nota de implementare A4.1 (02.12.2026)

Ce s-a livrat și precizările față de schiță (pentru A4.2–A4.4 și A5):

1. **Schema** (migrarea `2026.12.112`): `purch.SupplierDeliveryNote` (+ `Line`), `purch.GoodsReceipt` (+ `Line`, `LineTracking`) și `purch.GoodsReceiptLineSource`, tabel adăugat față de schiță: sursele unei linii de NIR generat (linia avizului și linia comenzii din spatele ei). Legăturile `RECEIVE` în ciornă se refac din el la fiecare salvare, inclusiv când cantitatea acceptată a fost zero (o legătură cere cantitate pozitivă). Liniile NIR-ului au în plus `VatAmountRon` și `OverToleranceReason`; antetul are `VatAmountRon`. Gestiunea și depozitul nu au cheie străină (schema `inv` se creează după `purch`); gestiunea o verifică handler-ul prin `IWarehouseLookup` (`53302`). Coloanele recepției oarbe, comisiei și retailului se adaugă cu A4.2–A4.3.
2. **Avizul** nu are ciornă: se înregistrează cu număr din seria `AV`, iar cel din comandă (`AV-CF`) își consumă liniile de comandă pe grupul `DELIVER`, cu legături active. Stările avizului: 1 Sosit, 2 În recepție (are NIR în ciornă sau parțial recepționat), 3 Recepționat; starea se recalculează (`usp_DeliveryNote_RefreshState`) la fiecare schimbare a legăturilor `RECEIVE`. `NIR-AV` preia avize în stările 1 și 2, iar comanda din spatele avizului e **sursă secundară** a tranzacției (`NIR-AV` are acum și `Purchasing.PurchaseOrder`, stările 6 și 3), ca să se consume prin același NIR.
3. **Generarea** (`GenerateGoodsReceipt`, `GenerateSupplierDeliveryNote`): comenzile derivă din `GenerateFromSourcesCommand`, mutat din `Erp.Core.Application` în `Erp.Core.Contracts` (modulele nu pot depinde de `Core.Application`). Cantitățile alese în asistent sunt în UM de bază; NIR-ul primește `DocQty` = cantitatea aleasă, `ExpectedQty` = restul sursei și `CountedQty = AcceptedQty = DocQty`. Se creează câte un NIR pe gestiune; furnizorul și moneda trebuie să fie aceleași pe toate sursele (`53321`). NIR-ul din aviz poartă documentul furnizorului (tipul 1, numărul și data avizului), cel din factură la fel (tipul 2, numărul și data facturii furnizorului; R313); cel din comandă are tipul 3 („fără document”) până la completarea avizului sau facturii, iar validarea fără document cere `Purch.Receipt.NoSupplierDoc` (`PURCH_RECEIPT_NO_SUPPLIER_DOC`).
4. **Plusul peste toleranță** (decizia 6): `ConsumeAsync` primește parametrul `allowOverConsumption` (Nucleu 3.6.8). `ReceiptLinker` calculează tavanul (disponibil + ciorna proprie + toleranța tranzacției), iar peste el refuză cu `53303` pe cine nu are dreptul sau nu a dat motivul pe linie; cu dreptul și motivul consumă fără verificarea `50045`. Jurnalul de excepții din A7 preia motivul când există.
5. **Validarea** (`ValidateGoodsReceipt`) rulează în tranzacția comenzii: verificările SQL (`usp_GoodsReceipt_Validate`: stare, cantitate acceptată, urmărire = acceptat `53304`, data `53315`, curs `53313`), numărul `NIR`, mișcările `RECEIPT_PURCHASE` (câte una pe rând de urmărire, `SourceLineId` = id-ul rândului, cost = `UnitCostRon`, valoarea = partea rândului din valoarea liniei, R313), completarea loturilor și mișcărilor pe rândurile de urmărire, activarea legăturilor, închiderea restului (marcat, cu `Purch.Order.Manage`, sau automat sub prag, doar pe liniile de comandă), starea comenzilor (cu `ComandaFurnizorInchisa` când se închid) și a avizelor, apoi evenimentul `ReceptieNIRValidata`. O eroare la oricare pas anulează tot, inclusiv numărul din serie. Perioada închisă (`53309`) o refuză Stocurile prin propriul cod.
6. **Contarea**: mișcarea de stoc își trimite singură `371 = 408` (modelul Stocurilor, contrapartida `408` pentru `RECEIPT_PURCHASE`); NIR-ul trimite `4428 = 408` pe TVA-ul liniilor acceptate (componenta `Vat`) și, fără Stocuri licențiat, `371 = 408` pe valoarea mărfii (`StockDirect`), prin modelul `ReceptieNIRValidata` din `17_PurchasingPostingModels.sql`. Cheia de cont a TVA-ului neexigibil e `VatPending` (denumirea existentă în Finanțe pentru „VatNotDue” din schiță). Liniile `4428` și `408` nu poartă gestiunea, ca să nu intre în concordanța stocului. `ReceivedNotInvoiced` implementează `IReceivedNotInvoiced` și `ISubledgerBalanceProvider` (zona 5, rolul `SupplierInvoicesToReceive`): cheia concordanței e 0 (contul `408` nu are dimensiune), iar evidența întoarce valoarea cu minus (soldul contabil al lui `408` e creditor); `fin.usp_Reconciliation_Ledger` ia, pentru acest rol, și liniile fără gestiune. Facturile nerecepționate (cu minus) se adaugă la A5.
7. **Roluri și permisiuni**: toate permisiunile din §8 sunt în seed; rolurile Stocurilor `SEF_DEPOZIT`, `MEMBRU_COMISIE` și `RESP_CALITATE` (cod existent pentru „Responsabil calitate”) se repetă în seed-ul Achizițiilor cu aceeași definiție, ca să existe la prima instalare.
8. **Testele**: `GoodsReceiptIntegrationTests` (A4-A1, A4-A2 cu reversul complet la eroare de stoc, A4-A6, A4-A10, NIR manual, anulare), `DeliveryNoteIntegrationTests` (A4-A11, NIR-AV cu comanda din spate, închiderea restului) și `GoodsReceiptRulesTests`, cu Stocurile și Finanțele reale în proiectul de teste al Achizițiilor. Criteriile A4-A3…A4-A5, A4-A7…A4-A9 se închid la A4.2–A4.3; A4-A6 se verifică fără factură (partea `FF-NIR` vine cu A5).

## Nota de implementare A4.2 (02.12.2026)

Ce s-a livrat și precizările față de schiță (pentru A4.3–A4.4 și A5):

1. **Schema** (migrarea `2026.12.113`): `purch.GoodsReceiptDiscrepancy`, `purch.ReceiptCommitteeMember`, `purch.ReceiptReport` și `purch.ReceiptReportMember`; pe `GoodsReceipt` coloanele `IsBlind`, `CountingClosedAt`, `RecountUsed`, pe linie `PreviousCountedQty` (prima numărare, păstrată la renumărare); pe `PurchaseSettings` `BlindRecountAllowed`, `ReceiptCommitteeMode`, `ReceiptCommitteeAboveRon`, `ReceiptMinShelfLifePct`. `ReceiptPhotoRequired`, `ReceiveServicesOnReceipt` și `TransportUitCheck` rămân pentru A4.3 (fotografiile cer atașamentele Nucleului). `CommitteeRequired` nu e coloană: se calculează la validare din mod, prag și diferențe.
2. **Recepția oarbă**: tranzacția o fixează cu cheia `blindReceipt` în `DefaultsJson` (permisă de comportamentele `GoodsReceipt.Manual`, `FromOrder`, `FromDeliveryNote`); fără ea decide `PurchaseSettings.BlindReceipt`. NIR-ul generat pornește cu cantitățile numărate și acceptate la zero, iar lotul declarat pe aviz nu se propune. Cât e „În numărare”, `GetGoodsReceipt` întoarce `DocQty`, `ExpectedQty` și diferențele goale, iar fără `Purch.PriceList.View` și prețurile, valorile și totalurile (la fel în `ListGoodsReceipts`). Renumărarea ascunde din nou cantitatea așteptată pentru tot NIR-ul, nu doar pentru liniile renumărate (citirea e pe NIR), iar liniile neatinse își păstrează numărătoarea.
3. **Diferențele**: se recalculează la fiecare salvare a unei ciorne (nu cât NIR-ul e „În numărare”) și înaintea validării. Lipsa (decizie implicită Reclamat), plusul (Acceptat) și termenul scurt (Refuzat) sunt calculate (`IsAuto`), cu deciziile anterioare păstrate; „deteriorat” apare calculat din cantitatea refuzată pe care nicio altă diferență n-o explică, iar „deteriorat” și „articol greșit” introduse de gestionar cer motiv (`53306`). Cantitatea refuzată a liniei = suma diferențelor refuzate (fără lipsă), deci deciziile și `RefusedQty` se țin în acord: o decizie de refuz scoate cantitatea din acceptat și din rândurile de urmărire (întâi lotul cu termen scurt, apoi coada), iar `SaveGoodsReceipt` nu coboară refuzul sub ce au hotărât deciziile. `ReasonId` trimite la nomenclatorul Nucleului „Diferență recepție”, fără cheie străină. Articolul greșit se poate doar refuza (acceptarea ca linie nouă rămâne pentru `NIR-MAN`).
4. **Termenul rămas la recepție**: `ReceiptMinShelfLifePct` (furnizorul îl suprascrie) se aplică pe rândurile cu data fabricației și termenul, cu durata totală = termen − fabricație. Stocurile nu expun `ShelfLifeDays` prin contract, așa că fără data fabricației rândul nu se verifică (propunerea termenului din `ShelfLifeDays` rămâne pentru când contractul o expune). Acceptarea unui lot scurt cere `Purch.Receipt.AcceptShortShelfLife` (`53312`); după un refuz aplicat, lotul nu mai e în urmărire, iar acceptarea ulterioară adaugă cantitatea ultimului rând, deci lotul se corectează în urmărire.
5. **Urmărirea**: validarea verifică după modul articolului (prin `IStockPolicyProvider`, doar cu Stocuri licențiat): termen la lotul cu termen de valabilitate, serie unică cu cantitatea 1 la articolele cu serie (`53304`); lotul lipsă îl refuză Stocurile. Cititorul GS1 (`RecordReceiptScan`) nu e încă pe NIR: `Gs1Raw` se păstrează, iar completarea lotului din scanare vine cu ecranele A4.4.
6. **Comisia și PV-ul**: comisia pe gestiune (`SaveReceiptCommittee`, `Purch.ReceiptCommittee.Manage`), PV-ul (`SaveReceiptReport`, membri interni și delegați externi) și validarea cu `53307` când comisia e cerută (`ReceiptCommitteeMode`: 0 niciodată, 1 la diferențe refuzate sau reclamate, 2 și peste prag) și PV-ul nu are cel puțin doi membri ai comisiei, dintre care președintele ei. Numărul `PVR` se alocă la validarea NIR-ului (tipul `Purchasing.ReceiptReport`, seria `PVR`, creată de `usp_PurchaseSettings_Ensure`). Constatările PV-ului sunt diferențele NIR-ului, citite, nu copiate. `SendReceiptReport` trimite furnizorului (adresa de comenzi din fișa lui) emailul cu lipsurile și refuzurile prin outbox, **fără PDF și fără fotografii**: tipărirea PV-ului vine cu formularele A4.4, iar fotografiile cu atașamentele.
7. **Setările** (`GetReceiptSettings`, `SaveReceiptSettings`) sunt o pereche separată de `SavePurchaseSettings`, fără versiune de rând (ultima salvare câștigă).
8. **Teste**: `ReceiptCountingIntegrationTests` (A4-A3, A4-A4 cu PV și trimitere, A4-A5 cu urmărirea și termenul scurt) și `ReceiptCountingRulesTests`. Un test A4.1 (lipsa reclamată la `NIR-AV`) oprește comisia, fiindcă lipsa reclamată o cere implicit.

## Nota de implementare A4.3 (02.12.2026)

Livrat până acum (4.10, decizia 13, criteriul A4-A8):

1. **Schema** (migrarea `2026.12.114`): `purch.GoodsReceiptLine.ReversalOfLineId` (legătura liniei de stornare cu linia stornată; o linie a originalului e „stornată” când există o astfel de linie) și `purch.GoodsReceipt.ReversalReason`. NIR-ul de stornare păstrează cantitățile pozitive; semnul îl aplică procedurile și blocul contabil.
2. **Comanda `ReverseGoodsReceipt`** (`Purch.Receipt.Reverse`, `POST /receipts/{id}/reverse`): integral sau pe liniile alese, data implicită azi. Într-o tranzacție: număr nou din seria `NIR`, `usp_GoodsReceipt_Reverse` (verifică `53310` factură/costuri legate, `53311` retur legat, `53301`, `53315`), `IStockLedger.ReverseAsync` pe rândurile de urmărire, legăturile liniilor stornate dezactivate, restul închis al surselor redeschis, starea comenzilor și avizelor reluată (comanda închisă automat revine în „Confirmată”), evenimentul `ReceptieNIRStornata` cu blocul `Accounting` de semn opus (modelul de contare `ReceptieNIRStornata` e în `17_PurchasingPostingModels.sql`). Originalul trece în „Stornat” doar când nu mai are linii nestornate.
3. **Precizări în alte module** (aditive): `IDocumentLinkService.DeactivateAsync` primește `destLineIds` (dezactivare pe linii, pentru stornarea parțială), iar `StockReversalRequest` primește `SourceDocumentType`, ca un NIR și un retur cu același `Id` să nu se amestece la stornarea mișcărilor.
4. **Efecte asupra citirilor**: `usp_GoodsReceipt_Source` expune `Qty = 0` pe liniile stornate și nu mai arată NIR-urile de stornare ca surse; `usp_ReceivedNotInvoiced` scade liniile stornate de la data NIR-ului de stornare.
5. **Teste**: `GoodsReceiptReversalIntegrationTests` (stocul stornat, comanda redeschisă, `53310`, `53311`, stornarea parțială).

**Returul la furnizor** (4.11, A4-A9), livrat ulterior în A4.3:

6. **Schema** (migrarea `2026.12.115`): `purch.SupplierReturn` și `purch.SupplierReturnLine`. Linia din NIR (`RT-NIR`) e un rând de urmărire al liniei NIR-ului (`SourceTrackingId`), deci lotul și seria vin din NIR, cu prețul și costul liniei NIR-ului; cantitatea returnată dintr-un rând (ciorne și validate) nu-l depășește (`53318`). Motivul e `ReasonId` (nomenclatorul Nucleului) sau text liber, cel puțin unul (`53320`).
7. **Comenzile**: `GenerateSupplierReturn` (asistentul, picks pe liniile NIR-ului; cantitatea se împarte pe loturile liniei, în ordine), `SaveSupplierReturn` (ciorna; returul manual `RT-MAN` cere `Purch.Return.Manual` și o tranzacție cu linii manuale), `ValidateSupplierReturn` (numărul `RT`, mișcarea `RETURN_TO_SUPPLIER`, legăturile `RETURN` active, `ReturFurnizorValidat`), `CancelSupplierReturn`; rutele `/api/purchasing/returns`. Luna închisă se refuză la validare și fără Stocuri licențiate (`IPeriodLock`). Seria `RT` lipsă se creează la validare (`usp_PurchaseSettings_Ensure`), pentru firmele activate înainte de retur.
8. **Costul impus** (precizarea S3, decizia 14): liniile din NIR ies cu `InboundUnitCost` = costul liniei NIR-ului și `InboundAmount` = partea lor din valoarea intrării (R313); `CostEngine` îl aplică doar pe `RETURN_TO_SUPPLIER` (la CMP ca intrare negativă, la straturi cu diferența ca ajustare de recalculare, Kind 1), și la recalculare. Stratul NIR-ului se alege prin cheia de cost (lotul); fără lot, straturile în ordinea metodei. Când articolul are loturi, dar rândul NIR-ului nu îl știe (NIR-urile numai pe lot, cu termen scris, validate înainte de R313), ieșirea ia loturile în ordinea FEFO, iar valoarea liniei se împarte pe ele după cantitate. Linia manuală iese la costul metodei.
9. **Contarea**: ieșirea din stoc o contează mișcarea (`408 = 371`); `ReturFurnizorValidat` trimite TVA-ul liniilor NIR încă nefacturate (`408 = 4428`, componenta `Vat`, în proporția cantității nefacturate; la linia recepționată dintr-o factură, `NIR-FF`, NIR-ul nu a pus TVA pe `4428` pentru nicio parte a ei, cât factura e valabilă (R218), deci returul ei nu mișcă TVA-ul) și, fără Stocuri, marfa (`StockDirect`); modelul de contare e în `17_PurchasingPostingModels.sql`. Consumatorii contabili ai Achizițiilor (`PostReceiptEvents`, `PostReceiptReversalEvents`, `PostReturnEvents`) sunt acum înregistrați în `Erp.Worker` (lipseau, deci NIR-urile nu se contau în producție).
10. **Precizare în Stocuri** (S2 regula 6): unicitatea sursei mișcării include tipul documentului (`2026.12.116`), iar rezolvarea loturilor și reluarea compară și tipul: linia unui retur cu același Id ca rândul unui NIR primea mișcarea NIR-ului.
11. **Ecranele**: pe NIR-ul validat „Retur la furnizor” (cantitatea pe linii și motivul), fișa returului `/achizitii/retururi/:id` (cantitățile în ciornă, validarea, anularea, drumul documentului) și lista `/achizitii/retururi` (meniul Achiziții). Teste: `SupplierReturnIntegrationTests`, `CostEngineTests` (costul impus), `returnsApi.test.ts`, E2E `purchasing-return.spec.ts`. Rămân: tipărirea ca aviz de însoțire și trimiterea pe email, retururile clienților destinate furnizorului (V6).

**Stornarea returului validat** (4.11 regulile 6 și 7), livrată la R216 (30.12.2026): migrarea `2026.12.308`, `POST /returns/{id}/reverse`, consumatorul `PostReturnReversalEvents` în `Erp.Worker`; pe fișa returului „Stornează” cu motivul (data stornării e azi, ca la NIR; altă dată, numai prin API), legăturile dintre retur și stornare, iar în listă marcajul „stornare”. Întâi se returnează marfa nefacturată a liniei de NIR (recepționat − facturat − returnat ca nefacturat); marfa returnată ca facturată nu se mai scade, fiindcă o acoperă facturile. Factura mărfii returnate se alege la validarea returului, linie cu linie, din facturile rămase după retururile și notele dinainte (cea mai nouă care acoperă cantitatea, altfel cea la care a rămas cel mai mult); nota `FS-RT` o păstrează pe a ei (`SupplierInvoiceLine.CreditedInvoiceId`). Retururile validate înainte de R216 nu au cele două coloane: se socotesc ca nefacturate, se pot storna și nu opresc stornarea facturii, iar nota lor găsește factura după legături, ca la R160. Teste: `SupplierReturnRulesTests`, `CreditNoteIntegrationTests` (`ReturnReversal`, `ReturnedQuantities`), `SupplierReturnIntegrationTests`, E2E `purchasing-return.spec.ts`.

**Recepția la amănunt** (4.8, A4-A7, decizia 11), livrată ulterior în A4.3:

12. **Vederea la amănunt** (`GetReceiptRetailView`, `GET /receipts/{id}/retail`): în gestiunile cu `ValuationBasis = 2`, pe fiecare linie acceptată prețul de vânzare cu TVA din lista gestiunii la data recepției (contractul nou al Stocurilor `IRetailPriceReader`, peste `inv.RetailPrice`), valoarea la amănunt, TVA-ul inclus (după cota liniei), adaosul în lei și procente față de valoarea netă în lei; varianta fără preț e marcată (`MissingPrice`), iar validarea o refuză prin Stocuri (`54008`). Formulele sunt cele ale înregistrării mișcării, deci exemplul NIR 4492 dă 1.076,40 / 106,67 / 453,73 / 87,93%.
13. **Adaosul negativ** cere confirmarea explicită: `ValidateGoodsReceipt(Id, ConfirmNegativeMarkup)` (`?confirmNegativeMarkup=true`), altfel `PURCH_RECEIPT_NEGATIVE_MARKUP` (409, aruncat de handler). Fișa NIR-ului arată secțiunea „La amănunt” și bifa de confirmare. Teste: `RetailReceiptIntegrationTests`. Rămâne formularul tipărit a4-05 în varianta la amănunt.
14. **Luna închisă** se verifică acum și la validarea și stornarea NIR-ului (`IPeriodLock`), nu doar în Stocuri: fără Stocuri licențiate nota ajungea abia la contare.

**Confirmarea prestării** (4.9), livrată ulterior în A4.3:

15. **Setarea** `PurchaseSettings.ReceiveServicesOnReceipt` (migrarea `2026.12.117`, implicit 0; bifa „Confirmarea serviciilor pe NIR” din Configurare › Achiziții). Cu 1, generarea NIR-ului din comandă acceptă liniile de servicii, dar numai pe un NIR doar de servicii (amestecul cu marfa: `PURCH_RECEIPT_MIXED_SOURCES`); cu 0 rămâne `PURCH_RECEIPT_SERVICE_NOT_ALLOWED`. În locul filtrului `SERVICE_LINES_ONLY` pe o copie a tranzacției decide setarea, cu aceeași tranzacție `NIR-CF`: confirmarea se recunoaște după linii (toate nestocabile, `IsStockable` pe linia NIR-ului).
16. **Validarea**: liniile de servicii nu mișcă stocul și nu cer urmărire după modelul articolului; blocul contabil al `ReceptieNIRValidata` trimite cheltuiala (componenta `Expense`, `628 = 408` implicit, pe centrul de cost al liniei) și TVA-ul nefacturat. Liniile `Expense` se adaugă idempotent și modelelor `ReceptieNIRValidata` / `ReceptieNIRStornata` deja create. Teste: `ServiceConfirmationIntegrationTests`.

**Nefăcut în A4.3**: verificarea UIT (`53322`, `TransportUitCheck`) — nu există marcaj e-Transport pe articol, rămâne deoparte până apare.

## Nota de implementare A4.4 (02.12.2026) — parțial

Ecranele livrate: `a4-01` (`/achizitii/receptii`), fișa NIR-ului pentru `a4-02`, `a4-03` și `a4-04` (`/achizitii/receptii/:id`, cu filele Linii, Diferențe, Comisie și PV, Drumul documentului), formularul tipărit `a4-05` (`/achizitii/receptii/:id/tipar`, tipărirea o face browserul) și fișa avizului (`/achizitii/receptii/avize/:id`). Lista a4-01 se compune în client din comenzile cu livrare așteptată până azi (`GET /orders?View=8`: cele mai întârziate 100; când sunt mai multe, ecranul spune câte și trimite la Comenzi), avizele nerecepționate și NIR-urile în ciornă sau în numărare. Numărul comenzilor așteptate și întârziate vine din `GET /orders/counters` (R258). Din 23.12.2026 (pasul R141) ecranul nu mai descarcă toate NIR-urile firmei: `GET /api/purchasing/receipts/today` (`GetGoodsReceiptsToday`, `purch.usp_GoodsReceipt_Today`; interogarea `ListReceiptsToday` și procedura `purch.usp_Receipts_Today` din secțiunile 6 și 7 au aceste nume în cod) întoarce NIR-urile în lucru (cel mult 500, cu numărul lor total și cu numărul celor în numărare, `WorkingTotal` și `CountingTotal`, numărate pe toate, nu pe cele aduse; când sunt mai multe, ecranul o spune), numărul și valoarea pe monede a NIR-urilor validate azi și ultimele 10 validate sau stornate. „Azi” e ziua României calculată pe server (`NET-29`). Gestiunile nepermise (§8) se scot înaintea numărării (`purch.usp_GoodsReceipt_Warehouses`), deci indicatorii sunt numai ai gestiunilor utilizatorului (index pe gestiune din migrarea `2026.12.284`), iar furnizorul arătat e cel efectiv după unificare (`SP-24`). `purch.usp_GoodsReceipt_List` (`ListGoodsReceipts`) rămâne a raportului „Recepții pe perioadă”, tot cu furnizorul efectiv și cu filtrul pe furnizor extins la grupul unificat; punctul `GET /api/purchasing/receipts` a fost scos. Cât NIR-ul e „În numărare”, API-ul nu trimite cantitățile de pe document și valorile, deci coloanele lipsesc. Nefăcute: returul la furnizor, recepția la amănunt (formularul a4-05 are doar varianta cu prețul de achiziție), panoul de carantină, scanarea GS1, numele membrilor comisiei și fotografiile.

## Corecții după review (02.12.2026)

1. **Gestiunile utilizatorului** (8, `Purch.Receipt.View`): avizele și NIR-urile se văd și se modifică doar în gestiunile permise utilizatorului (`DimensionScope` pe gestiune, ca la Stocuri). Listele le omit pe celelalte; un document dintr-o gestiune nepermisă răspunde `PURCH_NOT_FOUND`, ca să nu-și trădeze existența; gestiunea nepermisă la creare, salvare sau validare dă `PURCH_RECEIPT_WAREHOUSE_INVALID`. Comisia gestiunii se citește și se salvează la fel. Contextul de sistem (joburi, consumatori) vede toate gestiunile. Componenta e `ReceiptWarehouseAccess`.
2. **Tranzacția documentelor create direct** (avizul și NIR-ul manual): manuală, a firmei, pe tipul documentului și permisă rolurilor utilizatorului (Nucleu 3.6, aceleași coduri ca generarea: `CORE_TRANSACTION_NOT_ALLOWED`, `CORE_SOURCE_TYPE_NOT_ALLOWED`); fără alegere, implicita utilizatorului. Înainte, salvarea directă nu verifica drepturile pe roluri (`ManualTransactions`).
3. **Setările recepției** (`GetReceiptSettings` / `SaveReceiptSettings`) au `RowVersion`, a rândului de setări al firmei, comună cu Configurare › Achiziții: ambele ecrane scriu `BlindReceipt`, deci a doua salvare cu versiunea veche e refuzată (`53014`). Citirea inițializează firma ca setările generale; salvarea întoarce versiunea nouă.
4. **Comisia de recepție**: salvările simultane ale aceleiași comisii se serializează (blocarea membrilor gestiunii), fără cheie dublă.
5. Luna închisă: validarea NIR-ului și a returului o verifică acum direct (`IPeriodLock`), și fără Stocuri licențiate (A4.3, punctul 14).
