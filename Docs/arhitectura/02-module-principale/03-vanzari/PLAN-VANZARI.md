# ERP · 02.03 Vânzări · Planul de implementare (V1–V7)

Plan întocmit la pornirea modulului (03.12.2026), din documentele validate [V1](V1-CONFIGURARE.md) … [V7](V7-RAPOARTE.md), după modelul aprobat la
[Achiziții](../04-achizitii/PLAN-ACHIZITII.md). Nucleul §3.6 (tranzacții și legături) există deja (Achiziții A0), deci modulul pornește direct cu V1.
Fiecare pas e mic: commit, push pe `main`, CI verde, nota de implementare în documentul părții și rândul în [README](README.md).
Plaja de erori e `52000–52999`, împărțită pe părți (README). Ce rămâne nefăcut la sfârșitul unui pas se trece în nota pasului.

## 1. Ordinea

```
V1 Configurare ──► V2.1 Liste de prețuri și motorul de preț ──► V3 Oferte și comenzi ──► V4 Livrare ──► V5 Facturare ──► V6 Retururi și storno
                                                                                                                  └─► V2.2 Discounturi și excepții ──► V7 Rapoarte
```

Ca la Achiziții, întâi lanțul de bază comandă → aviz → factură (stocul, rezervarea, `FacturaEmisa` cu blocul de contare și partida din F3), apoi
retururile și storno-ul, apoi restul prețurilor (regulile de discount, aprobarea excepțiilor, rabatul pe rulaj) și rapoartele. Lista de prețuri și
căutarea prețului de listă (V2 §3.1–3.4) vin înaintea comenzilor, fiindcă linia comenzii le folosește.

## 2. Decizii de pornire (03.12.2026)

1. **Codurile tipurilor de documente** sunt cele scurte, deja folosite de Nucleu și de Finanțe: `Sales.Quote`, `Sales.Order`, `Sales.Proforma`,
   `Sales.DeliveryOrder`, `Sales.DeliveryNote`, `Sales.Invoice`, `Sales.CreditNote`, `Sales.CustomerReturn`, `Sales.BillingPlan`
   (`FacturaEmisa.DocumentType` = `Sales.Invoice` e contract publicat de F3). Enumerarea `SalesDocumentType` din V1 §6 se mapează pe aceste coduri.
2. **e-Factura emisă** (V5 §3.7) se face cu generarea XML-ului UBL CIUS-RO și starea pe factură; transmiterea în SPV vine cu modulul de integrări
   (02.14), pe același punct de intrare, ca la inbox-ul din Achiziții (decizia 2 din planul Achizițiilor). La fel e-Transport (V4 §3.7): datele și
   regula „cere UIT” sunt în Vânzări, declararea la ANAF e a Integrărilor.
3. **Soldul clientului** pentru limita de credit se citește din F3 prin `IPartnerBalanceQueries` (există), nu prin join în `fin`.
4. **Rapoartele V7** se fac cu exportul Excel, ca la Achiziții A7; trimiterea programată rămâne amânată.

## 3. Pașii

| Pas | Conținut | Criterii |
| --- | --- | --- |
| V1.1 | Proiectele `Erp.Sales.*`, schema `sales`, `SalesSettings`, tipurile de documente, cele 26 de tranzacții livrate, nomenclatoarele (`core.PaymentMeansCode`, `core.PaymentMethod`, grupe, canale, moduri de livrare, motive), permisiunile și rolurile | V1-A1, A14, A15 |
| V1.2 | `CustomerTerms` cu precedența, punctele de livrare, catalogul clientului cu potrivirea în cascadă și învățarea, agenții, zonele, portofoliile și agentul propus | V1-A10, A11, A12, A16 |
| V1.3 | Expunerea de credit (`ICreditCheck`), deblocările unice, blocarea clientului, vizibilitatea pe portofoliu | V1-A8, A9, A13 |
| V1.4 | Ecranele v1-03…v1-08 (condiții, catalog, agenți și zone, configurare, nomenclatoare) | — |
| V2.1 | Listele de prețuri (pe variantă, praguri, valabilitate), regulile de rotunjire, modificările programate, `IPriceEngine` cu prețul de listă | V2 (lista) |
| V3.1 | Oferta: antet, linii, revizii, trimitere, acceptare, pierdere, expirare | V3 (oferta) |
| V3.2 | Comanda: manuală și din ofertă, confirmarea cu creditul, rezervarea (S5), `ISalesOrderDemand`, închiderea și anularea | V3 (comanda), V1-A3, A4 |
| V3.3 | Proforma, aprobarea pe valoare, importul comenzilor (`CV-IMP`) | V3 (restul) |
| V3.4 | Ecranele v3-01…v3-12 | — |
| V3.5 | Riscul după confirmare, vederile „În risc” și „Întârziate”, împărțirea livrării, contextul aprobării | V3 (restul ecranelor) |
| V4.1 | Avizul (`AV-CV`, `AV-MAN`), validarea cu ieșirea din stoc și consumul rezervării, stornarea avizului nefacturat (`AV-STO`) | V1-A3, A4, A7, V4 |
| V4.2 | Dispoziția de livrare (`DL-CV`, `AV-DL`), consignația (`AV-CSG`), confirmarea livrării, avizele nefacturate | V4 (restul) |
| V4.3 | Ecranele v4-01…v4-10 | — |
| V5.1 | Factura (`FV-AV`, `FV-CV`, `FV-MAN`, `FV-LIV` cu avizul intern), TVA, scadențe, validarea și `FacturaEmisa` cu blocul de contare | V1-A5, A6, V5 |
| V5.2 | Avansul și regularizarea, facturarea în masă, facturarea recurentă, factura de consignație | V5 (restul) |
| V5.3 | e-Factura emisă: XML-ul UBL CIUS-RO, stările, corecția după respingere (decizia 2) | V5 (e-Factura) |
| V5.4 | Ecranele v5-01…v5-09 | — |
| V5.5 | Nomenclatoarele e-Factura (sărbătorile legale, UN/ECE, CPV), regulile de aplicare e-Factura, șabloanele de scadențe și ecranele lor; codurile NC/CPV și atașamentele XML | V5-A8, A10 |
| V5.6 | PDF-ul facturii: tipărirea, trimiterea pe e-mail la validare, PDF-ul în XML; încasarea numerar din v5-07 | V5 (restul) |
| V5.7 | Planurile recurente: indexarea la curs și IPC, prorata, `PlanFacturareModificat`, prognoza | V5 (restul) |
| V6.1 | Returul de la client (`RC-AV`, `RC-MAN`), notele de credit (`FS-FV`, `FS-RC`, `FS-RED`), storno și refacturare | V1-A7, V6 |
| V6.2 | Ecranele v6-01…v6-08 | — |
| V2.2 | Regulile de discount, discountul manual și plafoanele, verificările de preț și aprobarea excepțiilor, rabatul pe rulaj | V2 (restul) |
| V7.1 | Faptul de vânzare, marja, țintele, comisioanele, nivelul de servire, jurnalul de excepții, drumul documentului, tabloul de bord și ecranele | V7 |

## 4. Note de implementare

Notele pașilor se adaugă aici, pe măsură ce pașii se termină.

- **V1.1 (03.12.2026)**: implementat. Proiectele `Erp.Sales.*` în soluție, în `Erp.Host`, `Erp.Worker` și testele de arhitectură; migrațiile `2026.12.134` (Nucleu: modalitățile de plată, codurile UNCL 4461, GLN pe adresă) și `2026.12.135` (`sales`: setări și nomenclatoare); cele 26 de tranzacții livrate, 9 tipuri de documente, 11 permisiuni, 4 roluri noi. Detaliile sunt în [V1 › Note de implementare](V1-CONFIGURARE.md#note-de-implementare). Teste: `SalesBehaviorTests`, `SalesConfigurationIntegrationTests`.
- **V1.2 (03.12.2026)**: implementat. Migrația `2026.12.136` (`SalesZone`, `SalesAgent`, `AgentPortfolio`, `CustomerTerms`, `CustomerDeliveryPoint`, `CustomerItem`), procedurile `sales.usp_SalesZone_*`, `usp_SalesAgent_*`, `usp_AgentPortfolio_*` (inclusiv `Reassign` și `SyncTerms`), `usp_Agent_Propose`, `usp_CustomerTerms_Get/List/Save`, `usp_DeliveryPoint_List/Save`, `usp_CustomerItem_List/Save/Learn`, `usp_CustomerMatch_Load`; `ICustomerTermsProvider`, `CustomerMatcher` și patru evenimente noi. Detaliile sunt în [V1 › Note de implementare](V1-CONFIGURARE.md#v12-03122026). Teste: `CustomerMatcherTests`, `SalesCustomerIntegrationTests`.
- **V1.3 (03.12.2026)**: implementat. Migrația `2026.12.137` (`CreditRelease`, `RoleDataScope`), funcțiile `sales.fn_UserDataScope` și `fn_VisibleCustomers`, procedurile `usp_DataScope_Get`, `usp_Credit_OpenAmounts`, `usp_CreditRelease_Grant/Revoke/List/Consume`, seed-ul `06_RoleDataScope.sql`; contractul `ICreditCheck` și evenimentul `DeblocareCreditAcordata`. Detaliile sunt în [V1 › Note de implementare](V1-CONFIGURARE.md#v13-03122026). Teste: `SalesCreditIntegrationTests`.
- **V1.4 (04.12.2026)**: implementat. Ecranele `v1-03` (fișa clientului › Vânzări și Vânzări › Clienți), `v1-04` (Catalog clienți, cu punctele de livrare), `v1-05` (Agenți și zone), `v1-06` și `v1-08` (Configurare › Vânzări › Generale și Nomenclatoare); `v1-07` (drumul documentului) se face cu V4.3 și V7.1. Detaliile sunt în [V1 › Note de implementare](V1-CONFIGURARE.md#v14-04122026). Teste: `sales.test.ts`, e2e `sales-config.spec.ts`.
- **V2.1 serverul (04.12.2026)**: implementat. Migrația `2026.12.138` (regulile de rotunjire, listele, liniile cu istoric, modificările de preț), procedurile `sales.usp_PriceRoundingRule_*`, `usp_PriceList_*`, `usp_PriceListLine_*`, `usp_Price_Resolve`, `usp_PriceChange_*`; `IPriceEngine` cu prețul de listă, `IPriceListQueries`, evenimentul `PreturiVanzareModificate`, jobul de la 00:05. Fără grupa de valori (Nucleul n-o are încă). Detaliile sunt în [V2 › Note de implementare](V2-PRETURI-DISCOUNTURI.md#v21-04122026--serverul). Teste: `PricingTests`, `SalesPricingIntegrationTests`.
- **V2.1 ecranele (04.12.2026)**: implementat. Liste de prețuri (`v2-01`), Modificări de preț (`v2-02`), Prețul unui articol cu istoricul (`v2-06`, `v2-10`), lista de prețuri în fișa clientului, setarea `PriceDateBasis`. Detaliile sunt în [V2 › Note de implementare](V2-PRETURI-DISCOUNTURI.md#v21-04122026--ecranele). Teste: `pricing.test.ts`, e2e `sales-pricing.spec.ts`.
- **V3.1 oferta, serverul (04.12.2026)**: implementat. Este acoperită de migrația `2026.12.139`, de procedurile `sales.usp_Quote_*` și de jobul de expirare de la 00:15. Oferta are ciornă, numerotare `OV`, PDF, trimitere și revizii cu instantaneu și preț garantat. Se pot înregistra acceptarea, pierderea și anularea, iar rezervarea provizorie e opțională. Aprobarea pe valoare rămâne pentru V3.3, discounturile pentru V2.2, iar ecranele pentru V3.4. Detaliile sunt în [V3 › Note de implementare](V3-OFERTE-COMENZI.md#v31-04122026--oferta-serverul). Teste: `QuoteCalculatorTests`, `SalesQuoteIntegrationTests`.
- **V3.2 comanda, serverul (04.12.2026)**: implementat. Sunt acoperite migrația `2026.12.140`, procedurile `sales.usp_SalesOrder_*` și jobul de rezervare pe orizont de la 06:00. Comanda se face manual (`CV-MAN`) sau din ofertă (`CV-OV`, cu prețurile ofertei). Confirmarea verifică referința clientului și creditul (`CreditHold`), pune avansul (`AdvanceHold`), calculează data promisă din proiectatul S5 și rezervă ferm în orizont. Mai sunt implementate revizia cu instantaneu, închiderea restului, anularea, reverificarea creditului la `FacturaAchitata`, `ISalesOrderDemand`, `ISalesOrderQueries` și fluxul proiectat. Aprobarea pe valoare, confirmarea trimisă clientului și `ISalesBacklogForecast` rămân pentru V3.3, iar ecranele pentru V3.4. Detaliile sunt în [V3 › Note de implementare](V3-OFERTE-COMENZI.md#v32-04122026--comanda-serverul). Teste: `PromiseCalculatorTests`, `SalesOrderIntegrationTests`.
- **V3.3 aprobarea, proforma, importul, serverul (04.12.2026)**: implementat. Este acoperită de migrația `2026.12.141` și de procedurile `sales.usp_SalesApproval_*`, `usp_Proforma_*`, `usp_OrderImport_*` și `usp_SalesBacklog_Forecast`. Ofertele și comenzile se aprobă pe valoare, pe niveluri și roluri; codul nou e `52227`. Confirmarea se trimite clientului ca PDF prin email. Proforma (`PF`) poate fi integrală sau de avans, repartizată pe cote, iar încasarea cu numărul ei în detalii ridică `AdvanceHold`. Mai sunt implementate `ISalesBacklogForecast` și importul comenzilor din Excel, CSV, EDIFACT și UBL, cu dublurile și liniile neclare. Rolul nou e `DIRECTOR_COMERCIAL`. Ecranele vin în V3.4. Detaliile sunt în [V3 › Note de implementare](V3-OFERTE-COMENZI.md#v33-04122026--aprobarea-proforma-importul-serverul). Teste: `OrderImportParserTests`, `AdvanceSplitterTests`, `SalesOrderFlowIntegrationTests`.
- **V3.4 ecranele (04.12.2026)**: implementat. Sunt gata ecranele pentru ofertă (listă, fișă, acceptare, revizii), comandă (listă cu semne, fișă cu data promisă, confirmare cu verificările), proformă, importul comenzilor cu rezolvarea liniilor, lista aprobărilor și configurarea ofertelor și comenzilor cu regulile pe valoare. Pe server s-au adăugat `/api/sales/document-settings` și `ApprovalHold` în lista comenzilor; unele tipuri au fost redenumite pentru OpenAPI. Vederile „În risc” și „Întârziate” și propunerea de împărțire a livrării vin în V3.5. Detaliile sunt în [V3 › Note de implementare](V3-OFERTE-COMENZI.md#v34-04122026--ecranele). Teste: `documents.test.ts`.
- **V3.5 riscul, împărțirea, contextul aprobării (04.12.2026)**: implementat. Data de risc se recalculează după confirmare: zilnic, de jobul de la 06:00, și la evenimentele de rezervare ale Stocurilor; data promisă rămâne neschimbată. Lista comenzilor are filtrul `attention` cu vederile „În risc” și „Întârziate”. Fișa arată analiza livrărilor liniei cu împărțirea propusă, aplicată prin salvare sau revizie. Panoul de aprobare arată valoarea față de limita autorului, termenul față de condiții, expunerea și rolurile care pot aproba. Detaliile sunt în [V3 › Note de implementare](V3-OFERTE-COMENZI.md#v35-04122026--riscul-împărțirea-livrării-contextul-aprobării). Teste: `PromiseCalculatorTests`, `SalesOrderIntegrationTests`, `SalesOrderFlowIntegrationTests`, `documents.test.ts`.
- **V4.1 avizul, serverul (04.12.2026)**: implementat. Avizul se face din comandă (`AV-CV`, prin generare din restul `DELIVER`) sau fără comandă (`AV-MAN`, cu prețul din motorul de preț). La validare primește numărul `AV`, loturile FEFO și mișcările `ISSUE_SALE` cu consumul rezervării; comanda fără rest se închide, iar rezervarea se reface. `LivrareEfectuata` se contează pe 418 / 707 / 4428 (seed-ul Finance `19`). Stornarea avizului nefacturat (`AV-STO`) e un aviz separat: marfa intră înapoi la costul ieșirii, comanda își recapătă restul, iar partea facturată se refuză (`52016`). Ecranele vin în V4.3. Detaliile sunt în [V4 › Note de implementare](V4-LIVRARE.md#v41-04122026--avizul-serverul). Teste: `DeliveryNoteIntegrationTests`.
- **V4.2 dispoziția, consignația, confirmarea, serverul (04.12.2026)**: implementat. Dispoziția de livrare (`DL-CV`) rezervă loturile la lansare, cere motiv pentru diferențele de pregătire și generează avizele `AV-DL`; gestiunea decide dacă livrarea trece prin dispoziție (`DeliveryOrderMode`). Planul de livrare cu vehiculele, e-Transport (regulile, declarația, UIT-ul și verificarea la plecare), plecarea și confirmarea livrării cu refuzul ca stornare în ciornă, consignația (`AV-CSG` și raportul de consum), închiderea restului mic, avizele nefacturate și setările livrării. Amânate: bonusul proporțional (V4-A10) și contractele WMS/TMS. Detaliile sunt în [V4 › Note de implementare](V4-LIVRARE.md#v42-04122026--dispoziția-consignația-confirmarea-serverul). Teste: `DeliveryLogisticsIntegrationTests`, `ETransportEvaluatorTests`.
- **V4.3 ecranele (04.12.2026)**: implementat. Avizele (lista, asistentul, avizul manual și de consignație, detaliul cu transportul, confirmarea, stornarea și e-Transport), dispozițiile cu pregătirea pe loturi, planurile de livrare, consignația cu raportul de consum, avizele nefacturate, configurarea livrării (setări, reguli e-Transport, vehicule) și butoanele din comandă. Amânate: modificarea avizului în ciornă, încărcarea avizului semnat, tipăririle PDF. Detaliile sunt în [V4 › Note de implementare](V4-LIVRARE.md#v43-04122026--ecranele). Teste: `delivery.test.ts`.
- **V5.1 factura, serverul (05.12.2026)**: implementat. Migrațiile `2026.12.145` (Nucleu: motivele de scutire VATEX, codul de taxare inversă pe articol) și `2026.12.146` (factura, liniile, rezumatul TVA, scadențele, șabloanele în tranșe, setările V5). Factura din avize (`FV-AV`, cu `INVOICE` și pe comandă), din comandă (`FV-CV`, doar nestocabile), fără sursă (`FV-MAN`) și cu livrare (`FV-LIV`, cu avizul intern validat cu numărul facturii, în aceeași tranzacție); categoriile de TVA cu VIES, scadențele, verificările fiscale, numărul din seria `FV` în ordinea datelor, avizele închise la facturarea integrală și `FacturaEmisa` cu blocul de contare (418 închis, TVA-ul avizului mutat din 4428). VIES s-a mutat în Nucleu. Detaliile sunt în [V5 › Note de implementare](V5-FACTURARE.md#v51-05122026--factura-serverul). Teste: `InvoiceCalculatorTests`, `InvoiceIntegrationTests`, Finance `PostingEngineTests`, `VatRegisterTests`.
- **V5.2 avansul, facturarea în masă, recurentă și de consignație, serverul (05.12.2026)**: implementat.
  - Migrația `2026.12.147`: planurile de facturare, rulările în masă, perioada planului, comanda avansului și raportul de consum pe factură.
  - Avansul `FV-AVS` se împarte pe cotele comenzii (componenta `Advance`, 419). Regularizarea pe ciorna finală se face prin linii negative pe cote, cu garda la validare (`52520`).
  - Facturarea în masă: gruparea clientului, fiecare factură în tranzacția ei, jobul orar.
  - Planurile `PR`: ciornele `FV-REC`, o factură pe perioadă (`52540`), jobul de la 06:00, validarea automată separată.
  - `FV-CSG` se face din raportul de consum, cu ieșirea din gestiunea clientului.
  - Detaliile sunt în [V5 › Note de implementare](V5-FACTURARE.md#v52-05122026--avansul-facturarea-în-masă-recurentă-și-de-consignație-serverul).
  - Teste: `InvoicingV52Tests`, `InvoicingV52IntegrationTests`, Finance `VatRegisterTests`.
- **V5.3 e-Factura emisă, serverul (05.12.2026)**: implementat.
  - Migrația `2026.12.148`: încercările de încărcare.
  - XML-ul UBL CIUS-RO din `usp_EInvoice_Document`, cu verificarea locală a datelor nefiscale.
  - Trimiterea ca încercare nouă, cu același număr. Portul `IEInvoiceGateway` nu transmite încă (încărcarea manuală, decizia 2).
  - Răspunsurile SPV (încărcată, validată, respinsă, eroare), cu `FacturaEFacturaStare`.
  - Corecția nefiscală după respingere (`52550` pentru valori), întârzierea și problemele.
  - Detaliile sunt în [V5 › Note de implementare](V5-FACTURARE.md#v53-05122026--e-factura-emisă-serverul).
  - Teste: `UblInvoiceWriterTests`, `EInvoiceIntegrationTests`.
- **V5.4 (05.12.2026)**: implementat. Ecranele v5-01…v5-09: facturile, fișa facturii cu e-Factura, facturarea în masă, avansurile, facturarea recurentă, e-Factura emise, Configurare › Facturare și decadele clientului.
  - Serverul: API-ul setărilor facturării și `InvoiceSplitDays` în termenii clientului.
  - Corecție: cinci coduri de comportament ale Vânzărilor coincideau cu cele ale Achizițiilor și opreau catalogul în gazdă; au acum prefixul `Sales`, iar un test de arhitectură verifică unicitatea.
  - Detaliile sunt în [V5 › Note de implementare](V5-FACTURARE.md#v54-05122026--ecranele-v5-01v5-09).
  - Teste: `invoicing.test.ts`, `e2e/sales-invoicing.spec.ts`, `ModuleBoundaryTests`.
- **V5.5 (05.12.2026)**: implementat. Nomenclatoarele e-Factura ale Nucleului (sărbătorile legale cu `IWorkingCalendar`, UN/ECE, CPV), regulile `EInvoiceScopeRule` folosite la validare, șabloanele de scadențe administrabile și alese pe condițiile clientului, codurile NC/CPV în UBL, XML-urile atașate facturii.
  - Corecție găsită de teste: `usp_CustomerTerms_Save` nu verifica șablonul (al altei firme se putea alege).
  - Detaliile sunt în [V5 › Note de implementare](V5-FACTURARE.md#v55-05122026--nomenclatoarele-e-factura-regulile-și-șabloanele-de-scadențe).
- **V5.6 (05.12.2026)**: implementat. PDF-ul facturii (descărcare, atașat facturii), `SendInvoiceEmail` și emailul la validare după setarea firmei și a clientului, `EmailedAt`/`EmailTo`, `FacturaTrimisaEmail`, PDF-ul în UBL cu `EInvoiceAttachPdf`, chitanța din factură (v5-07) precompletată în Trezorerie.
  - Detaliile sunt în [V5 › Note de implementare](V5-FACTURARE.md#v56-05122026--pdf-ul-facturii-emailul-la-validare-pdf-ul-în-ubl-încasarea-numerar).
  - Teste: `InvoiceCalculatorTests`, `UblInvoiceWriterTests`, `InvoicingNomenclatureIntegrationTests`, `EInvoiceNomenclatureIntegrationTests`, `invoicing.test.ts`, `e2e/sales-invoicing.spec.ts`.
- **V5.7 (05.12.2026)**: implementat. Indexarea planurilor după curs și după IPC (`sales.ConsumerPriceIndex`), prorata liniilor și a ultimei perioade, `PlanFacturareModificat`, prognoza facturilor (`IBillingPlanForecast`), ecranul v5-08 completat.
  - Detaliile sunt în [V5 › Note de implementare](V5-FACTURARE.md#v57-05122026--planurile-recurente-indexarea-după-curs-și-ipc-prorata-planfacturaremodificat-prognoza).
  - Teste: `BillingPlanV57Tests`, `BillingPlanV57IntegrationTests`, `invoicing.test.ts`.
- **V6.1 (05.12.2026)**: implementat. Returul de la client (`RC-AV`, `RC-MAN`) cu recepția în gestiunea de retur și deciziile de calitate, notele de credit (`FS-FV`, `FS-RC`, `FS-RED`), storno integral cu refacturarea, aprobarea notelor, nota în UBL (381/380), contarea reducerilor pe `709`.
  - Detaliile sunt în [V6 › Note de implementare](V6-RETURURI-STORNO.md#v61-05122026--returul-de-la-client-notele-de-credit-storno-și-refacturarea).
  - Rămas: decontul de rabat (V6-A7) trece la V2.2. SGR (V6-A11): returul `RC-SGR` și nota de garanție sunt implementate (07.12.2026); linia automată de garanție pe documentele V3–V5 nu.
  - Teste: `CreditNoteTests`, `ReturnCreditIntegrationTests`.
- **V6.2 (05.12.2026)**: implementat. Ecranele v6-01…v6-05, v6-07 și v6-08: lista și fișa returului (recepția, deciziile de calitate, nota de credit), cardul de stornare și de aprobare de pe factură, diferența de preț, reducerea pe valoare, lista notelor de credit, tabul de configurare „Retururi” (setările și politicile de retur; `GET/PUT /api/sales/return-settings`).
  - Detaliile sunt în [V6 › Note de implementare](V6-RETURURI-STORNO.md#v62-05122026--ecranele-v6-01v6-08).
  - Rămas: v6-06 (decontul de rabat) trece la V2.2, odată cu rabatul pe rulaj.
  - Corecție: validarea facturii într-o firmă fără setări de vânzări inițializate cădea cu 500; `InvoiceSender` le asigură acum înainte de citire.
  - Teste: `returns.test.ts`, `e2e/sales-returns.spec.ts`.
- **V2.2 (05.12.2026)**: implementat. Regulile de discount și bonusul în marfă, discountul manual cu plafoanele pe roluri, verificările de marjă și de cost, aprobarea excepțiilor prin circuitul V3.3, rabatul pe rulaj cu estimarea zilnică, decontul și nota de reducere (V6-A7), ecranele v2-03…v2-05, v2-07…v2-09 și v6-06.
  - Detaliile sunt în [V2 › Note de implementare](V2-PRETURI-DISCOUNTURI.md#v22-05122026--discounturile-excepțiile-de-preț-și-rabatul-pe-rulaj) și în [V6](V6-RETURURI-STORNO.md#v22-05122026--decontul-de-rabat-v6-a7).
  - Rămas: discounturile și excepțiile pe ofertă, proformă și factura fără sursă; discounturile de nivel document pe documente și prezentarea 3 (V2-A13); documentul MP (V2-A14); timpul din V2-A16.
  - Teste: `DiscountCalculatorTests`, `PricingTests`, `SalesDiscountIntegrationTests`, `InvoiceIntegrationTests` (V2-A12), `ReturnCreditIntegrationTests` (V6-A7), `discounts.test.ts`, `e2e/sales-discounts.spec.ts`.
- **V7.1 (05.12.2026)**: implementat. Faptul de vânzare scris la validarea facturii, marja provizorie și definitivă, țintele, comisioanele cu extrasul `CMS`, nivelul de servire, jurnalul de excepții, drumul documentului, tabloul de bord și ecranele de rapoarte, cu tabul de configurare.
  - Detaliile sunt în [V7 › Note de implementare](V7-RAPOARTE.md#v71-05122026--faptul-de-vânzare-marja-țintele-comisioanele-nivelul-de-servire-jurnalul-drumul-și-ecranele).
  - Rămas: rapoartele din catalog neimplementate (ABC, inactivi, istoricul prețurilor, promoții, order book, livrat nefacturat), vederile `vw_*`, trimiterea programată a rapoartelor, V7-A12 (volum), importul țintelor din Excel, închiderea automată a lunii din Stocuri.
  - Teste: `CommissionCalculatorTests`, `SalesAnalysisIntegrationTests`, `analysis.test.ts`, `e2e/sales-reports.spec.ts`.

## 5. Progres

- [x] V5.1 Factura (`FV-AV`, `FV-CV`, `FV-MAN`, `FV-LIV` cu avizul intern), TVA, scadențe, validarea și `FacturaEmisa` cu blocul de contare
- [x] V5.2 Avansul și regularizarea, facturarea în masă, facturarea recurentă, factura de consignație
- [x] V5.3 e-Factura emisă: XML-ul UBL CIUS-RO, stările, corecția după respingere
- [x] V5.4 Ecranele v5-01…v5-09
- [x] V5.5 Nomenclatoarele e-Factura, regulile de aplicare și șabloanele de scadențe
- [x] V5.6 PDF-ul facturii, e-mailul la validare, încasarea numerar
- [x] V5.7 Planurile recurente: indexarea, prorata, modificarea, prognoza
- [x] V6.1 Returul de la client, notele de credit, storno și refacturarea
- [x] V6.2 Ecranele v6-01…v6-08 (fără v6-06, la V2.2)
- [x] V2.2 Regulile de discount, excepțiile de preț și aprobarea lor, rabatul pe rulaj cu decontul (v6-06)
- [x] V7.1 Faptul de vânzare, marja, țintele, comisioanele, nivelul de servire, jurnalul de excepții, drumul documentului, tabloul de bord și ecranele

## 6. Decizii luate autonom

Deciziile ambigue luate fără consultare la implementarea V5, cu varianta cea mai conservatoare.

| Pas | Decizie | Motiv |
|---|---|---|
| V5.1 | VIES se mută din Achiziții în Nucleu (`IViesClient`, `ViesNumbers`) | Vânzările nu pot depinde de Achiziții (modulele comunică doar prin contracte) |
| V5.1 | `core.UneceUnit` și `core.CpvCode` se fac în V5.3 | Le folosește doar e-Factura; unitatea de măsură are deja codul UNECE |
| V5.1 | Factura cu livrare: avizul intern se scrie la salvarea ciornei, cu tranzacția `AV-CV` (linii din comandă) sau `AV-MAN` (articole), nu ambele | Validarea comună a avizului rămâne una singură; liniile amestecate ar cere două avize interne |
| V5.1 | Factura cu livrare nu are legătură spre avizul ei intern; consumă `INVOICE` pe linia comenzii | Avizul intern e facturat integral prin construcție; legătura ar dubla consumul |
| V5.1 | Regulile K și G se aplică doar bunurilor (articole stocabile); serviciile către străini rămân S | Locul prestării serviciilor cere reguli separate (art. 278 Cod fiscal), neacoperite de V5 |
| V5.1 | VIES fără răspuns refuză factura K (`52507`); rezultatul consultării se păstrează în jurnalul de audit | Scutirea fără cod valid verificat atrage TVA de plată; refuzul e varianta sigură |
| V5.1 | Plafonul de numerar se verifică doar pentru clienții persoane juridice, pe facturile validate din aceeași zi | Legea 70/2015 limitează încasările între persoane juridice și de la persoane fizice cu plafoane diferite; plafonul PF rămâne la Trezorerie |
| V5.1 | Codul fiscal lipsă se refuză doar la persoanele juridice (`52508`); persoana fizică fără CNP trece | e-Factura acceptă cumpărătorul persoană fizică fără CNP (cod generic) |
| V5.1 | Termenul e-Factura în V5.1 numără zilele lucrătoare fără sărbători; calendarul Nucleului se aplică în V5.3 | Termenul contează doar la trimitere (V5.3) |
| V5.1 | Contarea: componentele noi `DeliveredNet` și `DeliveredVat` (seed Finance `19`), iar registrul de TVA numără `DeliveredNet` ca bază | Registrul de TVA se construiește din componente; liniile din aviz trebuie să rămână în registru |
| V5.1 | `usp_Fact_Write` (V7) nu se scrie încă | V7 nu există |
| V5.1 | Stornarea refuzului la confirmarea livrării se datează cu cea mai mare dintre data livrării și data avizului | Ora livrării vine în UTC; după miezul nopții ora României data ei cădea înaintea avizului și confirmarea era refuzată |
| V5.1 | Filtrul pe dată al jurnalului de excepții din Achiziții (`OccurredAt` în UTC față de data locală) rămâne neschimbat; testul `FA_9921` pică doar între 00:00 și 02:00 ora locală | Schimbarea fusului orar în Achiziții iese din perimetrul V5 |
| V5.2 | Regularizarea avansului se face prin linii negative incluse în total; `AdvanceSettledAmount` rămâne 0, iar `AmountDue` = total | Totalul, rezumatul TVA și e-Factura (BG-25 cu linii negative) rămân consistente; exemplul `FV EXD 10262` dă 3.123,21 de plată |
| V5.2 | Regularizarea parțială a unei cote calculează TVA-ul ca bază × cotă; cea integrală preia TVA-ul facturat pe avans | Varianta conservatoare: regularizarea integrală anulează exact avansul |
| V5.2 | Facturarea în masă nu regularizează automat avansurile; doar le semnalează ca problemă a propunerii | Alegerea avansului e o decizie fiscală a operatorului |
| V5.2 | Trimiterea PDF-ului facturii pe email după rularea în masă nu se face | Nu există încă șablonul PDF al facturii |
| V5.2 | Reluarea unui plan suspendat sare perioadele a căror dată de facturare a trecut | Nicio factură retroactivă fără cererea operatorului |
| V5.2 | Facturile planurilor cu validare automată se validează în tranzacția lor, după crearea ciornei; o eroare lasă ciorna | O eroare de validare nu trebuie să piardă perioada facturată |
| V5.2 | Indexarea după curs, prorata liniilor, `PlanFacturareModificat` și prognoza planurilor sunt amânate | Nu sunt cerute de criteriile V5 |
| V5.2 | `FV-CSG` nu scrie legături de document spre raportul de consum; unicitatea e pe `ConsignmentReportId` | Raportul de consum nu e sursă de legături în V4 |
| V5.2 | `CustomerTerms.InvoiceSplitDays` (decadele) nu are încă interfață; se completează în V5.4 (făcut) | Ecranele sunt pasul V5.4 |
| V5.2 | Jobul de facturare în masă rulează orar și pornește firmele în ora `MassInvoicingTime` (minutele se ignoră) | Hangfire are o programare fixă; ora e granularitatea setării în machetă |
| V5.3 | Transmiterea în SPV nu se face din Vânzări. Portul `IEInvoiceGateway` are implementarea fără transmitere, iar indexul și răspunsul se înregistrează pe factură (încărcare manuală) | Decizia 2 din plan: transmiterea vine cu Integrări 02.14, pe același punct de intrare |
| V5.3 | Tipul facturii este 380 și pentru factura de avans | Varianta acceptată de CIUS-RO în practică; 386 nu e cerut de criteriile V5 |
| V5.3 | Persoana fizică primește mereu identificatorul de 13 zerouri | Acordul pentru transmiterea CNP-ului nu e înregistrat, iar CNP-ul e criptat în Nucleu |
| V5.3 | În București, localitatea `SECTORn` se deduce din localitate sau din adresă; altfel trimiterea e oprită local | ANAF respinge orice altă localitate pentru `RO-B` (BR-RO-100) |
| V5.3 | Se corectează doar referința cumpărătorului și codul articolului la client; adresa, județul și codul fiscal se corectează pe partener (Nucleu), iar XML-ul se regenerează la retrimitere | Datele partenerului au un singur loc de adevăr |
| V5.3 | Starea Întârziată înlocuiește De trimis, Respinsă și Eroare după termen; mesajele rămân pe încercare | Starea e una singură pe factură (V5 3.7) |
| V5.3 | `EInvoiceScopeRule`, `core.UneceUnit`, `core.CpvCode`, calendarul sărbătorilor, atașamentele, codul NC pe linie și traducerea regulilor ANAF sunt amânate | Nu sunt cerute de criteriile V5-A8 și V5-A11; codul NC are lista de clasificare de confirmat |
| V5.4 | Codurile de comportament duplicate cu Achizițiile se redenumesc în Vânzări (prefix `Sales`), nu se schimbă catalogul Nucleului să le deosebească după tipul documentului | Contractul Nucleului cere cod unic în instalare; redenumirea atinge doar modulul nou, iar seed-ul MERGE actualizează tranzacțiile existente |
| V5.4 | Setările facturării primesc API separat (`/api/sales/invoicing-settings`), pe același rând cu setările generale | Ecranul v5-09 e un tab separat; setările generale rămân neschimbate |
| V5.4 | Avansul fără comandă cere cota de TVA explicit în ecran; nu se preselectează cota standard | Serverul o cere (cota comenzii lipsește); alegerea cotei e o decizie fiscală |
| V5.4 | „Răspunsul ANAF” apare doar după „Trimite” sau pe factura încărcată | Serverul înregistrează răspunsul doar pe o încercare pregătită |
| V5.4 | Regulile e-Factura, șabloanele de scadență (v5-09), încasarea numerar și tipărirea (v5-07) nu au ecran în V5.4 | Tabelul regulilor e amânat din V5.3; șabloanele de scadență nu au încă API de administrare; încasarea e la Trezorerie, iar PDF-ul nu are încă șablon |
| V5.4 | Testele e2e Achiziții și Organizare care pică pe baza de dezvoltare (gestiunea fixă `2` inactivă, câmpul localitate devenit listă) rămân neschimbate | Nu țin de Vânzări; datele și ecranele lor sunt ale altor module |
| V5.5 | Transmiterea automată în SPV (OAuth ANAF, modul de trimitere la ore fixe) nu se face în Vânzări | Aparține modulului Integrări (02.14, decizia 2), încă inexistent; încărcarea rămâne manuală |
| V5.5 | Codul UN/ECE al UM se validează strict față de lista completă EN 16931 (BR-CL-23), nu doar față de subsetul uzual | ANAF respinge orice cod din afara listei; subsetul uzual servește doar căutarea |
| V5.5 | Regulile e-Factura și șabloanele de scadențe livrate nu se modifică (regula doar se activează/dezactivează); o schimbare de lege e o regulă nouă cu data de început | Istoricul rămâne corect pentru facturile vechi; o actualizare a seed-ului nu suprascrie alegerile firmei |
| V5.5 | XML-urile e-Factura se atașează idempotent după nume | O retrimitere a aceleiași încercări nu dublează atașamentul |
| V5.5 | Șablonul de scadențe e parametru opțional, la final, pe `SaveCustomerTerms` (ca `InvoiceSplitDays`) | Apelurile existente rămân valide |
| V5.5 | Sărbătorile legale se livrează pentru 2026–2030; anii următori se completează din ecran | Zilele libere noi se stabilesc prin lege; seed-ul nu poate ghici |
| V5.6 | Trimiterea facturii cere `Sales.Invoice.Validate`; nu se adaugă o permisiune nouă | Cine emite factura o poate trimite; o permisiune nouă ar cere seed și atribuiri |
| V5.6 | Emailul la validare se pune în coadă în tranzacția validării; o eroare la PDF sau la atașament oprește validarea | Ca la proformă: emailul pleacă după commit din outbox, iar factura validată are mereu PDF-ul trimis atașat |
| V5.6 | Fără adresă de email, validarea trece fără trimitere (nu se blochează) | Emailul e o comoditate, nu o condiție fiscală; factura se trimite apoi din fișă |
| V5.6 | Șablonul PDF pe client (`PrintTemplateId`) nu se folosește; PDF-ul are un singur model | Nucleul nu are încă șabloanele PDF configurabile (V1 `DocumentPdfTemplates`) |
| V5.6 | Încasarea numerar se face în Trezorerie, cu chitanța precompletată din factură; Vânzările nu scriu documente de casă | Granița modulelor (Vânzări → doar `Finance.Contracts`); plafonul și numerotarea rămân în F1 |
| V5.6 | „Încasează numerar” apare doar pentru facturile în lei | Casa lucrează în lei; încasarea în valută are cursul și diferențele ei, din Trezorerie |
| V5.5 | Codul CPV se salvează separat de restul fișei articolului (acțiune imediată) | Folosește API-ul dedicat cu verificarea proprietarului; nu schimbă contractul `SaveItem` |
| V5.7 | IPC-ul se introduce manual, o dată pe an, într-un tabel al instalării; la aniversare se aplică indicele anului precedent | Indicele e național și publicat de INS; nu există o sursă automată în proiect |
| V5.7 | Fără indice sau fără curs la aniversare, factura pleacă la prețul vechi, iar planul apare „De indexat”; nu se corectează retroactiv | Facturarea nu se blochează pentru o dată lipsă; corecția unei facturi emise e decizia operatorului |
| V5.7 | Indexarea după curs e simetrică (prețul și scade); referința inițială e cursul zilei de început a planului | Clauza de curs urmează variația; un prag sau doar creșterea ar fi o regulă comercială nespecificată |
| V5.7 | Prorata se calculează pe zile calendaristice și se aplică prețului (4 zecimale), nu cantității | Cantitatea rămâne cea din contract; zilele calendaristice sunt varianta uzuală în lipsa altei reguli |
| V5.7 | Indexarea din fișă are mereu sursa „manual” | Operatorul decide procentul; sursele automate rămân ale rulării |
| V5.7 | Prognoza nu anticipează IPC-ul și cursul, exclude planurile suspendate și folosește termenul de plată al planului (0 zile dacă lipsește) | Valorile necunoscute nu se ghicesc; planul suspendat nu facturează |
| V5.7 | Rândul prognozei se numește `BillingPlanForecastRow`, nu `ForecastRowDto` | Numele generic s-ar ciocni cu prognozele altor părți în `Erp.Sales.Contracts` |
| V5.7 | Planul care începe într-un an fără serie `PR` nu se poate activa (comportament existent, păstrat) | Numerotarea cere seria anului; seria se adaugă din Nucleu |
| V6.1 | Decontul de rabat pe rulaj (V6-A7, `52730`/`52731`) se face la V2.2 | Rabatul pe rulaj nu există până la V2.2; un decont fără regulile lui ar fi inventat |
| V6.1 | ~~Ambalajele SGR (`RC-SGR`, V6-A11, `52740`) nu se implementează în acest pas~~ Returul și nota de garanție implementate la 07.12.2026; linia automată de garanție pe V3–V5 rămâne deschisă | Ambalajele livrate se socotesc din articolele cu `DepositItemId` de pe avize, fără linia de garanție |
| V6.1 | Limita creditării se ține în SQL-ul modulului, pe `OriginalInvoiceLineId`, nu prin legături `CREDIT` în Nucleu | O singură verificare, sub blocarea facturii; legăturile nu acoperă creditarea pe valoare |
| V6.1 | Nota de credit e `Sales.Invoice` cu `IsReversal`; ciorna ei nu se editează, se șterge și se reface | Liniile vin din factura inițială; editarea liberă ar ocoli limita și cota |
| V6.1 | La storno integral factura inițială devine „Stornată”, avizele se redeschid; avizul intern al facturii cu livrare rămâne închis | Marfa a plecat; restul se rezolvă prin retur |
| V6.1 | Facturile din plan, de consignație, de avans și cu livrare nu se refacturează automat (`SALES_REINVOICE_UNSUPPORTED`) | Se refac din sursa lor, cu regulile ei |
| V6.1 | Returul e doar pentru articole stocabile; serviciile se creditează cu notă de storno | Returul mișcă stoc |
| V6.1 | O singură decizie pe linie, pentru toată cantitatea primită | Împărțirea unei linii pe mai multe decizii nu e specificată |
| V6.1 | Casarea se scrie ca descărcare `UNLOAD` din gestiunea de retur | Tipul `SCRAP` din specificație nu există în Stocuri |
| V6.1 | `RC-MAN` intră la costul introdus și nu se creditează pe retur | Fără aviz nu există factură de referință; nota se face pe valoare |
| V6.1 | Taxa de repunere în stoc, nota cumulată (`CreditMode` 2), ridicarea de la client și reclamația sunt doar câmpuri | Fără efect automat până la o regulă explicită |
| V6.1 | Politica cu aprobare prealabilă blochează recepția ciornei neautorizate | Varianta strictă a regulii din 3.6 |
| V6.1 | Aprobarea notelor se judecă după valoarea netă absolută în lei; `FS-RC` e scutită | Decizia de validare 7 |
| V6.1 | Nivelul de aprobare se calculează la validare și la trimiterea spre aprobare, după utilizatorul care o face | Ciorna poate fi validată direct de cineva cu plafon suficient |
| V6.1 | Reducerea pe perioadă în valută se acordă doar pe facturi | Baza pe cote a perioadei se calculează în lei |
| V6.1 | Structura UBL `CreditNote` (381) nu a fost verificată cu validatorul oficial ANAF | Verificarea cere validatorul extern; de făcut înainte de producție |
| V6.2 | Ecranul v6-06 (decontul de rabat) se face la V2.2 | Decontul nu există fără rabatul pe rulaj (vezi V6.1) |
| V6.2 | ~~Returul nou din interfață pornește doar din aviz (`RC-AV`); `RC-MAN` rămâne doar prin API~~ Înlocuit 07.12.2026: ecranul RC-MAN există (fără machetă, formular simplu) | Returul fără sursă cere costul introdus manual |
| V6.2 | Nota de credit ia seria implicită a tranzacției; fără selector de serie în ecrane | La fel ca facturile create din alte documente |
| V6.2 | Plafoanele de aprobare a notelor sunt doar afișate în tabul „Retururi”; se editează în regulile de aprobare existente | O singură sursă pentru regulile de aprobare |
| V6.2 | Fluxul complet de retur (recepție, decizii, notă) e acoperit de testele SQL, nu de e2e; e2e acoperă notele din factură, listele și configurarea | Scenariul cere un aviz livrat și stoc pregătit; e deja verificat în `ReturnCreditIntegrationTests` |
| V6.2 | Factura inițială a notei se afișează din antet sau, în lipsa lui, de pe linii | Diferența de preț și returul țin referința pe linie (V6.1), nu în `ReversedInvoiceId` |
| V6.2 | La validare, setările de vânzări ale firmei se creează dacă lipsesc (`EnsureAsync`) | Eroare 500 pe o firmă al cărei eveniment `FirmaModificata` nu fusese consumat; varianta fără efecte asupra firmelor existente |
| V2.2 | Regulile de discount și excepțiile de preț se aplică doar pe comanda de vânzare; oferta, proforma și factura fără sursă rămân cu prețul de listă și discountul manual | Comanda e documentul care fixează prețul (V2-A12); celelalte cer câte o schemă de păstrare proprie |
| V2.2 | Discounturile de nivel document sunt calculate de motor, dar nu se aplică pe documente; la fel prezentarea 3 (V2-A13) | Documentele nu au încă linii de reducere pe cote; o aplicare parțială ar strica totalurile de TVA |
| V2.2 | Linia de bonus în marfă nu se adaugă automat pe comandă; cantitatea gratuită e doar propusă și păstrată | Adăugarea automată schimbă rezervarea și livrarea; cere o decizie pe tratamentul fiscal al fiecărei reguli |
| V2.2 | Comanda cu excepții neaprobate trece în „De aprobat” prin circuitul V3.3, la confirmare, și sub o ofertă aprobată | Un singur circuit de aprobare; aprobarea ofertei nu acoperă excepții apărute după ea |
| V2.2 | Aprobarea excepțiilor folosește `Sales.Approval.Value` și nivelurile regulilor de tip 1; rolurile fără regulă de nivel 0 au plafonul 0 | Fără permisiune nouă; fără regulă nu există drept de discount manual |
| V2.2 | Reaprobarea se cere doar când discountul manual sau cel total depășește ce s-a aprobat | V2-A10: o scădere nu cere aprobare |
| V2.2 | Costul de comparat e costul mediu din Stocuri; sumele regulilor sunt în moneda documentului | Singurul cost disponibil prin contract; fără conversii ascunse |
| V2.2 | Citirea regulilor și a rabaturilor cere `Sales.Discount.View`; rolurile regulilor opționale sunt toate rolurile, fără `ADMIN` | Fără permisiune de citire separată pentru rabaturi |
| V2.2 | Rulajul rabatului e în lei, fără notele de rabat, micșorat de celelalte note de credit; baza „cantitate” atinge pragul pe cantitate și aplică procentul valorii nete | Rabatul nu se calculează din el însuși; acordul are un singur procent pe prag |
| V2.2 | `RebateAccrualEnabled` nu oprește estimarea afișată și nici decontul; provizionul de rabat nu se contează | Contarea provizionului nu e specificată; estimarea e doar informativă |
| V2.2 | Decontul se calculează automat din ziua `RebateSettlementDay` a lunii de după perioadă sau la cerere, oricând după încheierea ei | Notele de credit întârziate ale perioadei apucă să intre în rulaj |
| V2.2 | Nota de rabat e în lei, cu o linie pe cotă, și rămâne ciornă; ștergerea ei readuce decontul la „aprobat” | Validarea rămâne decizia omului; decontul nu se pierde |
| V2.2 | Aprobarea de preț (v2-08) se face în panoul de aprobare al comenzii și în lista existentă „De aprobat”; nivelurile sunt doar afișate în tabul de configurare | O singură listă de aprobări și o singură sursă pentru reguli |
| V2.2 | Motorul cere cursul doar când are cost de comparat | Un document în valută fără cost nu trebuie să cadă din lipsa cursului (regresie găsită de `SalesPricingIntegrationTests`) |
| V2.2 | V2-A16 e verificat ca număr de apeluri (prețuri, reguli, cost), nu ca timp | Timpul depinde de mașină; pragul de 300 ms cere un mediu de măsurare stabil |
| V7.1 | Toate liniile facturii intră în faptul de vânzare; agentul e cel al facturii, altfel al condițiilor clientului; canalul e al comenzii, altfel al condițiilor; „familia” este grupa de articole | Sunt datele existente pe documente; nu se inventează dimensiuni noi |
| V7.1 | Suma încasată a rândului se ține în termeni de valoare netă, proporțional cu încasarea facturii | Baza comisionului este netă; TVA-ul nu intră în comision |
| V7.1 | Marja devine definitivă printr-o comandă (`POST /fact/finalize`, cu `Sales.Fact.Reassign`), nu automat | Stocurile nu publică un eveniment de închidere a lunii; fără el, automatizarea ar fi inventată |
| V7.1 | Costul unui aviz încă nefacturat nu se corectează în fapt | Faptul există doar de la factură (decizia de validare 1) |
| V7.1 | Nivelul de servire se recalculează la citirea raportului; vânzările pierdute sunt doar restul închis al liniilor | Fără job și fără stare intermediară; anulările fără linie nu au cantitate de raportat |
| V7.1 | Numărul `CMS` se alocă în procedura extrasului; ajustarea manuală a extrasului rămâne 0 | Extrasul nu e document fiscal; ajustarea nu are flux specificat |
| V7.1 | Scopul „echipă” = agentul utilizatorului și agenții care îl au ca manager; utilizatorul fără agent și cu scop restrâns nu vede nimic | Varianta cea mai restrictivă a vizibilității |
| V7.1 | Notele de credit apar în drumul documentului atașate facturii inițiale | Nucleul nu ține o legătură de document între factură și nota de credit |
| V7.1 | În jurnalul de excepții se scriu: excepția de preț, aprobarea valorii comenzii, aprobarea notei de credit, deblocarea de credit și reatribuirea | Sunt aprobările care există azi în cod; celelalte tipuri din 3.7 nu au încă flux |
| V7.1 | Amânate: rapoartele ABC, clienți inactivi, istoricul prețurilor, promoții, order book și livrat nefacturat; vederile `vw_*`; trimiterea programată a rapoartelor; V7-A12; importul țintelor din Excel; exportul în alt format decât CSV | Pasul V7.1 acoperă nucleul din plan; restul cere decizii de format și un mediu de volum |
| V7.1 | În ecrane, ținta nouă se pune doar pe agent, iar pragurile și grupele excluse ale schemei se dau doar prin API; drumul documentului se cere după tip și identificator; ecranele nu au fost comparate cu machetele `v7-01…v7-08` | Ecrane minime, funcționale; restul nu schimbă datele |
| V7.1 | Setările Vânzărilor se creează la prima citire a tabului de rapoarte; calculul de comision folosește ziua 3 când firma nu are încă setări | Aceeași regulă ca la celelalte taburi; eroare 500 găsită de `e2e/sales-reports.spec.ts` |
| V7.1 | Stornarea parțială a avizului nu e acoperită în testul V7-A9 | Scenariul cere un flux de livrare mai lung decât pasul; de adăugat |

## 7. Rămas de făcut

Lista la zi a ce nu s-a făcut în pașii V6.1, V6.2, V2.2 și V7.1 (stare la 06.12.2026). Un rând se bifează când e livrat, cu pasul în care s-a făcut; motivele amânărilor sunt în secțiunea 6.

### V6 Retururi și storno

- [x] SGR (V6-A11): garanția de ambalaj pe retur și pe nota de credit (07.12.2026: `RC-SGR` și `FS-RC` de garanție; liniile automate de garanție pe V3–V5 rămân deschise, vezi decizia din RAMAS)
- [ ] Linia automată de garanție SGR pe aviz, factură și bon (V3–V5), după verificarea tratării categoriei `O` în e-Factura (BR-O-11, „de confirmat”) și a contării cu contabilul
- [ ] Validarea XML-ului UBL 381 al notei de credit cu validatorul ANAF actual
- [x] Ecran pentru RC-MAN (07.12.2026: din „Retur nou”, după client, cu dreptul `Sales.Return.WithoutSource`)
- [x] Test e2e pentru fluxul de retur (`e2e/sales-return-flow.spec.ts`: RC-AV cu nota de credit, RC-MAN cu costul introdus)

### V2 Prețuri și discounturi

- [x] Regulile de discount și excepțiile de preț pe ofertă, proformă și factura fără sursă (acum doar pe comandă)
- [ ] Discounturile de nivel document aplicate pe documente și prezentarea 3 (V2-A13)
- [ ] Documentul MP (V2-A14)
- [ ] Măsurarea timpului din V2-A16 (300 ms) pe un mediu stabil; acum e verificat doar numărul de apeluri
- [ ] Adăugarea automată a liniei de bonus în marfă pe comandă (cere decizia pe tratamentul fiscal)
- [ ] Contarea provizionului de rabat (`RebateAccrualEnabled`), după specificarea ei

### V7 Rapoarte

- [ ] Marja definitivă automat la închiderea lunii în Stocuri (cere evenimentul de închidere din Stocuri; acum e comandă manuală)
- [ ] Rapoartele din catalog: ABC, clienți inactivi, istoricul prețurilor, promoții, order book, livrat nefacturat
- [ ] Vederile `vw_SalesFact`, `vw_OrderBook`, `vw_OrderLineService`, `vw_CommissionStatement` pentru Raportare și CRM
- [ ] Trimiterea programată a rapoartelor (parte din V7-A10)
- [ ] Testul de volum V7-A12 (2 milioane de rânduri)
- [ ] Importul țintelor din Excel; exportul în alt format decât CSV
- [ ] Ecrane: ținte pe alte dimensiuni decât agentul; pragurile și grupele excluse ale schemei de comision (acum doar prin API)
- [ ] Drumul documentului: căutare după numărul documentului (acum după tip și identificator) și drumul pe lot
- [ ] Compararea ecranelor cu machetele `v7-01…v7-08`
- [ ] Stornarea parțială a avizului în testul V7-A9
- [ ] Ajustarea manuală a extrasului de comision (`AdjustmentRon`), după specificarea fluxului
- [ ] Celelalte tipuri de excepții din V7 3.7 în jurnal, pe măsură ce apar fluxurile lor

### Livrare

- [ ] Kit și tag pentru commiturile `cee82cc`, `7ba54e2`, `f441067` (GIT-06), dacă mai sunt necesare
- [ ] Kit semnat cu cheile de livrare (kiturile de acum sunt de test)
