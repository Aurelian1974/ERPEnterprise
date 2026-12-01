# ERP · 02.05 Stocuri · Planul de implementare (S1–S7)

Plan întocmit la cererea lui Aurelian (28.11.2026), din documentele validate [S1](S1-GESTIUNI-SI-SETARI.md) … [S7](S7-RAPOARTE-DECLARATII-CONFIGURARE.md).
Ca la Finanțe, fiecare pas e mic: commit, push pe `main`, CI verde, nota de implementare în documentul părții și rândul în [README](README.md).
Plaja de erori a modulului e `54000–54999`, împărțită pe părți (README). Ce rămâne nefăcut la sfârșitul unui pas se trece în nota pasului.

## 1. Ordinea

```
S1 Gestiuni și setări ──► S2 Mișcări (registrul, documentele, portul de stoc) ──► S3 Evaluare și cost ──► S4 Loturi și serii
                                                                                         │
                                                                    S5 Rezervări ◄───────┤
                                                                    S6 Inventariere ◄────┤
                                                                    S7 Rapoarte, D406, Intrastat, Configurare
```

Schimbarea metodei de evaluare (S1 4.5) transformă straturile de cost, deci se implementează după S3. Predarea gestiunii cu inventar (S1 4.2)
se leagă de inventarul din S6; până atunci predarea fără inventar obligatoriu funcționează complet.

## 2. Pașii părții S1

| Pas | Conținut | Criterii |
| --- | --- | --- |
| S1.1 | Proiectele `Erp.Inventory.*`; `inv.StockSettings`, `inv.Warehouse`; gestiunea ca valoare de dimensiune „gestiune” (`IDimensionLookup.EnsureAsync`, `SyncAsync` nou în Nucleu); tranzitul și setările create automat (`FirmaModificata`, idempotent); salvarea, blocarea, dezactivarea gestiunii; `GestiuneModificata`; permisiunile `Inv.*` și rolurile Șef depozit, Gestionar, Contabil stocuri; accesul pe gestiuni prin scope | S1-A1, A2, A3 (câmpurile blocate, cu marcajul primei mișcări), A4, A5 (listele), A12 (fără stoc încă), A13 |
| S1.2 | Gestionarii (titular, înlocuitori, perioade) și predarea-primirea; setările de stoc ale articolului pe firmă și pe gestiune; politica efectivă `IStockPolicyProvider` | S1-A6, A7 (fără inventar), A8, A15 (partea 1) |
| S1.3 | Depozitele, gestiunile din depozite, regulile de propunere, nivelul de evidență (firmă, punct de lucru, locație); `IWarehouseLookup` | S1-A15 (partea 2) |
| S1.4 | Ecranele Gestiuni, Gestionari și predare, Articol · tab Stoc, Depozite (s1-01, s1-02, s1-03, s1-05) | — |

## 3. Pașii părții S2

| Pas | Conținut | Criterii |
| --- | --- | --- |
| S2.1 | Registrul (`inv.StockMovement`, imuabil), soldul curent și soldurile pe zile, tipurile de mișcare și motivele livrate, `inv.usp_StockMovement_Post` (blocare, negativ pe toate datele ulterioare, idempotență pe sursă, cost mediu pe cheie), stornarea la ban, portul `IStockLedger` (Nucleu) implementat de Stocuri, evenimentele `MiscareStocValidata` și `StocNegativFortat`, data mișcării (`BackdatingDays`) | S2-A1, A2, A3, A4, A8, A9 (portul), A12, A14 |
| S2.2 | Documentele proprii: încărcare și descărcare cu motive și aprobare, bon de consum, custodie, notă de predare produse; numerotarea la validare, stornarea documentului | S2-A7, A11 |
| S2.3 | Nota de predare într-o etapă și în două etape (`TRANZIT`, `TransitShipment`), nota de primire cu diferențele și rezolvarea lor, avizul de însoțire | S2-A5, A6 |
| S2.4 | Consumatorul POS (`BonuriPOSSincronizate`), registrul de mișcări, ecranele s2-01…s2-05 | S2-A9, A13 |

## 4. Pașii părții S3

| Pas | Conținut | Criterii |
| --- | --- | --- |
| S3.1 | Motorul de cost (FIFO, LIFO, CMP, identificare directă pe lot), straturile și consumul lor, transferul care mută straturile cu data lor, stornarea care le reface, stratul negativ și regularizarea lui, coada de recalculare, recalcularea după mișcări retroactive (imediat sub 2.000 de mișcări, altfel jobul la 15 minute), `CostStocAjustat`, costul standard (coloana) | S3-A1, A2, A3, A4, A5, A7 |
| S3.2 | Costurile adăugate și diferențele de preț (documentul `CA`, `AdjustInboundCostAsync`) | S3-A6 |
| S3.3 | Gestiunile la preț cu amănuntul: `RetailAmount`, descărcarea lunară prin K (`DA`), modificarea prețului (`MP`), metoda 2 pe fiecare vânzare | S3-A8, A13 |
| S3.4 | Concordanța cu contabilitatea, pașii de închidere (`COST_RECALC_PENDING`, `RETAIL_DISCHARGE`, `NEGATIVE_STOCK`), blocul `Accounting` și modelele de contare ale Stocurilor | S3-A9, A10 |
| S3.5 | Ecranele s3-01…s3-05 și documentul de schimbare a metodei (S1 4.5, s1-04) | S1-A11 |

## 5. Pașii părții S4

| Pas | Conținut | Criterii |
| --- | --- | --- |
| S4.1 | Loturile (CKU) ca dimensiune a stocului: `inv.Lot`, `inv.LotStatusHistory`, setările de lot pe model, crearea lotului la intrare (cod, termen, carantina la recepție), verificarea stării la ieșire, alocarea FEFO a liniilor fără lot (împărțirea pe loturi), lotul `NEIDENTIFICAT` pentru faptele POS, transferul care păstrează lotul, lotul pe evenimentul `MiscareStocValidata` | S4-A1, A2, A3 (stările la ieșire), A5, A6, A13 |
| S4.2 | Stările lotului (carantină, eliberare, blocare), jobul de expirare și avertizarea, durata minimă la client (`PartnerShelfLifeRule`), motivul alegerii altui lot, portul `ProposeLotsAsync`, `FindLotAsync`, `FindCkuAsync` | S4-A3, A4 |
| S4.3 | Seriile și identificatorii bucății (tipuri, reguli, validarea IMEI și VIN), modul de citire la intrare și ieșire, `SerieVanduta`, căutarea după identificator | S4-A7, A8, A14 |
| S4.4 | Documentul `SL` (schimbarea lotului), retragerea `RL`, trasabilitatea și genealogia, pasul de închidere `UNIDENTIFIED_LOT`, parserul GS1 | S4-A9, A10, A11, A12 |
| S4.5 | Ecranele s4-01…s4-05 | — |

## 6. Pașii părții S5

Vânzările, Achizițiile și Producția nu există încă: rezervările vin prin port (`IStockLedger.ReserveAsync`) și din ecranul de rezervări manuale; intrările
așteptate ale proiectatului sunt deocamdată transferurile în tranzit, iar `ISalesOrderDemand` și `IPurchaseOrderSupply` se adaugă cu modulele lor.

| Pas | Conținut | Criterii |
| --- | --- | --- |
| S5.1 | Schema (`inv.Reservation`, `ReservationLog`, `ReservationBalance`, `Stock.ReservedQty`, setările noi, `PartnerReservationRule`), disponibilul (`inv.usp_Availability_Get`, `GetAvailabilityAsync` cu nedisponibilul, rezervatul, așteptarea și tranzitul), `ReserveAsync` și `ReleaseAsync` (fermă și provizorie, generică și specifică, `UPDLOCK` pe cheie, restul în așteptare), consumul la livrare (`ConsumesReservationOfSourceLineId`), refuzul ieșirii care ia marfa rezervată (`54552`), faptul POS care face rezervările Neacoperite, FEFO fără loturile rezervate specific pentru alții, `RezervareModificata` și `RezervareNeacoperita`, gestiunea cu rezervări nu se dezactivează | S5-A1, A2, A3, A8, A10 (disponibilul de azi) |
| S5.2 | Alocarea automată a cererilor în așteptare la intrări, la eliberarea lotului și la eliberarea altor rezervări (`AutoAllocateWaiting`, `RezervareAlocata`); lotul specific nedisponibil face rezervarea Neacoperită; eligibilitatea pe client (durata minimă); jobul orar de expirare cu avertizarea; regulile pe client (`PartnerReservationRule`) și setările noi în ecranul de configurare | S5-A4, A5, A6 |
| S5.3 | Comenzile interne: rezervarea manuală, prelungirea, prioritatea, anularea, alocarea manuală, preluarea cu drept și motiv (notificarea agentului); permisiunile `Inv.Availability.*`, `Inv.Reservation.*` și rolurile; API | S5-A7 |
| S5.4 | Disponibilul proiectat (`inv.usp_Availability_Projected`, `GetProjectedAvailabilityAsync`), `DisponibilModificat` grupat la 5 minute | S5-A9, A10 (proiectatul) |
| S5.5 | Ecranele s5-01…s5-05: Disponibil, Rezervări, Cereri în așteptare, Disponibil proiectat, Preluarea unei rezervări | — |

Pașii părții S7 sunt în secțiunea 8.

## 7. Pașii părții S6

| Pas | Conținut | Criterii |
| --- | --- | --- |
| S6.1 | Schema inventarului (inventarul, perimetrul, comisia, instantaneul, listele, liniile de numărare, renumărările, diferențele, setările de numărare, `CountFreezeMode` pe gestiune); salvarea ciornei și a comisiei, pornirea (instantaneul, blocarea în modurile 1 și 2, listele pe grupe de articole, `InventarPornit`), numărarea idempotentă pe `ClientLineId` (UM, lot, lot cu alt termen, serie, serie din altă gestiune, zero confirmat), renumărarea automată și cerută, închiderea numărării cu diferențele și deblocarea, anularea; numărarea oarbă; portul `IInventoryCountQuery`; permisiunile `Inv.Count.*` și rolurile | S6-A2, A3, A4, A5, A10 |
| S6.2 | Stabilirea cauzelor: normele de perisabilitate și grupele de confuzie, propunerea automată (corecții de lot, compensări, perisabilități, imputabil), stabilirea manuală, imputările pe persoane, aprobarea peste prag | S6-A6, A7 |
| S6.3 | Finalizarea: documentul `DI` cu `COUNT_PLUS` / `COUNT_MINUS` la data de referință, `SL` pentru corecțiile de lot, loturile noi găsite, `InventarFinalizat`, `ImputareInventar`, `PropunereDepreciere`, inventarul de predare legat de S1, gestiunile la preț cu amănuntul și custodia | S6-A1, A8, A9, A11 |
| S6.4 | API-ul de numărare pentru terminale și WMS (`uid`, liste, linii scanate GS1), rapoartele (situația inventarelor, precizia stocului), tipăriturile | S6-A12 |
| S6.5 | Ecranele s6-01…s6-05 | — |

## 8. Pașii părții S7

Detaliați la începutul părții (01.12.2026). Ordinea pornește de la ce se sprijină doar pe registrul existent și lasă la urmă ce depinde de alte module: D406 stocuri cere generatorul C4, Intrastat cere nomenclatoarele INS (`core.TransactionNature`, `TransportMode`, `DeliveryTerm`, `CnCode`) și valorile facturate din Achiziții și Vânzări, iar vizualizările salvate și trimiterea programată cer motorul de rapoarte al Nucleului (`core.ReportView`, `core.ReportSchedule`).

| Pas | Conținut | Criterii |
| --- | --- | --- |
| S7.1 | Soldurile lunare (`inv.StockMonthlyBalance`, construite la închiderea operativă a lunii și rescrise la mișcările și recalculările retroactive); stocul la o dată, stocul pe interval (balanța de stocuri pe cont și gestiune), fișa de magazie, cu valorile doar cu `Inv.Report.ViewValue`; permisiunile S7 și rolurile | S7-A1, A2, A3, A9 (fără export și trimitere), A11 |
| S7.2 | Concordanța cu contabilitatea și portul `IStockReportQuery` (soldurile pe cont și gestiune): rularea pe cont și gestiune cu cauzele găsite automat, explicarea diferențelor, jobul zilnic, verificarea la închiderea lunii (`54801`, `Inv.Reconciliation.Override`), `ConcordantaStocCalculata` | S7-A4 |
| S7.3 | Vechimea stocului (intervalele configurabile, articolele fără mișcare, propunerea de depreciere aprobată, `PropunereDepreciere`), stocul sub minim cu disponibilul proiectat (`PropunereAprovizionare`), rotația stocului | — |
| S7.4 | Configurare › Stocuri: tab-urile Generale, Documente, Loturi și serii, Clienți, Inventar, Rapoarte și declarații, auditul setărilor, `RetailDischargeMethod` blocat în luna cu vânzări (`54808`) | S7-A10 |
| S7.5 | Ecranele rapoartelor s7-01, s7-02, s7-07, s7-08, s7-09, cu exportul Excel și PDF | S7-A5, A9 |
| S7.6 | **Amânat (01.12.2026)**, vezi notele S7. D406 stocuri: contractul `ISaftSectionProvider` (secțiunea `PhysicalStock`), `inv.SaftMovementTypeMap`, verificările, generarea prin C4, ecranul s7-03 | S7-A6 |
| S7.7 | **Amânat (01.12.2026)**, vezi notele S7. Intrastat: pragurile, `ItemTradeInfo`, valorile implicite pe partener, declarația lunară din mișcări (valoarea statistică), corecțiile, fișierul XML, ecranul s7-04 | S7-A7, A8 |
