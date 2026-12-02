# ERP · 02.04 Achiziții · Planul de implementare (A0–A7)

Plan întocmit și aprobat de Aurelian (02.12.2026), din documentele validate [A1](A1-CONFIGURARE.md) … [A7](A7-RAPOARTE-TRASABILITATE.md) și din [Nucleu §3.6](../01-nucleu/NUCLEU.md).
Ca la Finanțe și Stocuri, fiecare pas e mic: commit, push pe `main`, CI verde, nota de implementare în documentul părții și rândul în [README](README.md).
Plaja de erori a modulului e `53000–53999`, împărțită pe părți (README). Ce rămâne nefăcut la sfârșitul unui pas se trece în nota pasului.

## 1. Ordinea

```
A0 Nucleu §3.6 ──► A1 Configurare ──► A3 Comenzi ──► A4 Recepție ──► A5 Facturi ──► A6 Import și costuri
                                                                                 └─► A2 Necesar și oferte ──► A7 Rapoarte
```

Ordinea diferă de numerotarea documentelor: întâi lanțul de bază comandă → NIR → factură (fluxul complet, cu stocul, contarea prin `408` și blocarea
la plată), apoi importul, apoi amonte (A2), care e opțional în flux (comanda se poate face manual) și are originea MRP fără modulul ei.
Regulile de aprobare (`PurchaseApprovalRule`, A2 §3.2) se aduc în A3, fiindcă le folosesc comenzile și facturile; tranzacțiile `CF-OF` și `CF-NC`
se activează odată cu A2. Criteriile care folosesc date demo din altă parte (de exemplu A3-A1 pornește de la `OF 0192`) se testează la partea
care aduce datele.

## 2. Decizii de pornire (02.12.2026)

1. **Ordinea** de mai sus, cu regulile de aprobare în A3.
2. **Inbox-ul e-Factura** (A5.4) se face cu încărcarea manuală a XML-ului sau a arhivei ZIP descărcate din SPV; jobul de descărcare (02.14,
   `EFacturaPrimita`) vine cu modulul de integrări, pe același punct de intrare.
3. **Tranzacțiile în Stocuri.** În A0 doar Achizițiile folosesc tipurile de tranzacții; documentele existente ale Stocurilor se aduc la regula 1
   din Nucleu §3.6 printr-un pas separat, ulterior.
4. **Rapoartele A7** se fac cu exportul Excel și PDF, ca la Stocuri S7.5; vizualizările salvate și trimiterea programată (motorul de rapoarte
   mutat în Nucleu) rămân amânate, ca la Stocuri.

## 3. Pașii

| Pas | Conținut | Criterii |
| --- | --- | --- |
| A0.1 | Nucleu §3.6: `core.TransactionType`, `TransactionTypeSource`, `TransactionTypeRole`, `DocumentLink`, `DocumentLineClosure`, `DocumentStatusLog`; procedurile de disponibil, consum (cu blocare), stare, drum, închidere de linie, verificarea liniilor preluate și istoricul stărilor; erorile `50041–50048`; `Core.TransactionType.Manage`; contractele (`ITransactionBehavior`, `ILinkableDocumentSource`, `ITransactionTypeService`, `IDocumentLinkService`, `IDocumentStatusLog`) | A1-A3…A6 (partea din Nucleu) |
| A0.2 | Configurare › Documente › Tranzacții (a1-01: listă, copiere, drepturi pe roluri, implicita rolului, `50047`, `50048`), asistentul de generare comun (a1-02) și validarea comună a comenzilor de generare | A1-A2 (partea din Nucleu) |
| A1.1 | Proiectele `Erp.Purchasing.*`, schema `purch`, `PurchaseSettings`, tipurile de documente, cele 28 de tranzacții livrate, grupurile de consum, permisiunile și rolurile, `BuyerAssignment` | A1-A1, A2, A13, A14 |
| A1.2 | `SupplierTerms`; catalogul furnizorului cu potrivirea în cascadă (§4.3) și învățarea | A1-A7, A8, A9 |
| A1.3 | Prețurile furnizorilor (praguri, înlocuirea listelor, prețul propus) și importul din Excel | A1-A10, A11 |
| A1.4 | Ecranele a1-03…a1-06 | — |
| A3.1 | Comanda: antet, linii, livrări eșalonate, stări, aprobarea pe praguri (regulile din A2 §3.2), trimiterea prin outbox, `IPurchaseOrderSupply` | A3-A2, A3, A4, A8, A1-A12 |
| A3.2 | Confirmarea cu diferențe, reviziile, închiderea și anularea, jobul de reamintiri | A3-A5, A6, A7, A9, A10 |
| A3.3 | `IPurchaseCommitments` și rândul din prognoza F5 | A3-A11 |
| A3.4 | Ecranele a3-01…a3-05 | — |
| A4.1 | Avizul furnizorului, NIR-ul din comandă sau aviz, validarea (stoc și legături în aceeași tranzacție), contarea prin `408`, `IReceivedNotInvoiced` | A4-A1, A2, A6, A10, A11 |
| A4.2 | Loturi, termene, serii și carantină; recepția oarbă; diferențele, comisia și PV-ul | A4-A3, A4, A5 |
| A4.3 | Recepția la amănunt, stornarea NIR-ului, returul la furnizor, confirmarea serviciilor | A4-A7, A8, A9 |
| A4.4 | Ecranele a4-01…a4-05, cu tipăritura NIR-ului | — |
| A5.1 | Factura `FF-NIR` / `FF-CF` / `FF-REC`, dublurile, TVA-ul (taxare inversă, TVA la încasare), validarea, `FacturaFurnizorValidata` aliniat cu adaptorul din Finanțe | A5-A2, A5, A7, A10 |
| A5.2 | Potrivirea comandă–NIR–factură, toleranțele, blocarea la plată, aprobarea facturilor fără comandă, repartizarea pe centre de cost | A5-A3, A4, A6 |
| A5.3 | Avansuri și regularizare, note de credit, stornare, pasul de închidere `GOODS_IN_TRANSIT` | A5-A8, A9, A11, A12 |
| A5.4 | Inbox-ul e-Factura cu încărcare manuală (decizia 2) și ecranele a5-01…a5-06 | A5-A1 |
| A6.1 | Nomenclatoarele INS și NC8 în Nucleu, unealta de seed, importul anual cu propuneri de modificare, NC8 moștenit de la familie | A6-A9…A11, A14, A15 |
| A6.2 | Achiziția intracomunitară (VIES, exigibilitatea) și factura de import din afara UE | A6-A5, A6, A13 |
| A6.3 | DVI-ul, taxele propuse după țară, facturile auxiliare, NIR-ul de import cu costul pe componente, `CA-NIR`, dosarele de import | A6-A1…A4, A12 |
| A6.4 | `IImportCostReader` (deblochează Intrastat-ul amânat din Stocuri S7.7) și ecranele a6-01…a6-09 | A6-A7 |
| A2.1 | Referatul cu aprobarea pe niveluri | A2-A1…A5 |
| A2.2 | Calculul necesarului (referate, stoc minim); originea MRP rămâne punct de legătură până la 02.08 | A2-A6, A7, A9, A10 (A8 parțial) |
| A2.3 | Cereri de ofertă, oferte (Excel semnat), compararea și atribuirea, `CF-OF` / `CF-NC` | A2-A11…A14, A3-A1 |
| A2.4 | Ecranele a2-01…a2-06 | — |
| A7.1 | Drumul documentului și al liniei, jurnalul de excepții (scris de A3–A6 în aceeași tranzacție) | A7-A6, A7 |
| A7.2 | Performanța lunară, scorul și clasele, propunerea termenului real, `BuyerDataScope` | A7-A1…A4, A8, A9 |
| A7.3 | Evaluarea furnizorilor (EVF) | A7-A5 |
| A7.4 | Analiza achizițiilor (ABC, istoric prețuri), tabloul de bord, catalogul rapoartelor cu export Excel / PDF | — |

Testul `TST-09` (bază case sensitive pe server case insensitive) se acoperă la fiecare parte prin rularea testelor de integrare pe containerul comun.

## 4. Note de implementare

Notele pașilor se adaugă aici, în ordinea implementării.

- **A0.1 (02.12.2026)**: implementat. Detaliile și precizările față de schiță sunt în [Nucleu §3.6.7](../01-nucleu/NUCLEU.md). Codurile de eroare ale legăturilor s-au mutat de pe `50023–50030` (ocupate) pe `50041–50048`, în toate documentele. Testele `DocumentLinkIntegrationTests` acoperă partea din Nucleu a criteriilor A1-A3…A6, cu o sursă de documente în memorie; criteriile complete se închid la A1.1 și A4.1, cu documentele reale.
- **A0.2 (02.12.2026)**: implementat. Ecranul Configurare › Documente › Tranzacții (`a1-01`; slug `tranzactii`, permisiunea `Core.TransactionType.Manage`), asistentul de generare (`a1-02`, componenta `GenerationWizard`) și validarea comună a comenzilor de generare. Detaliile sunt în [Nucleu §3.6.8](../01-nucleu/NUCLEU.md). Testele `TransactionTypeAdminIntegrationTests` acoperă criteriul A1-A2 (copierea, `50047`, `50048`) și partea din Nucleu a A1-A3 (toleranța, `50045`), cu o sursă de documente în memorie; `transactionsApi.test.ts` acoperă logica ecranului și a asistentului. Cererile trimise la A1.1 și A3.1: fiecare modul își declară comportamentele (`ITransactionBehavior`), sursele (`ILinkableDocumentSource`, acum cu `Module` și cu `Label`/`Unit` pe linii) și, dacă are documente fără sursă, o probă de folosire (`ITransactionUsageProbe`), apoi derivă comenzile de generare din `GenerateFromSourcesCommand<TDest>`.
- **A1.1 (02.12.2026)**: implementat. Proiectele `Erp.Purchasing.*` (Api, Application, Contracts, Domain, Infrastructure, Tests) în soluție, în `Erp.Host`, `Erp.Worker` și testele de arhitectură; schema `purch` cu migrația `2026.12.107` (`PurchaseSettings`, `BuyerAssignment`), procedurile `purch.usp_PurchaseSettings_Get/Ensure/Save` și `purch.usp_BuyerAssignment_List/Save/Delete`, seed-urile permisiunilor, ale tipurilor de documente, ale rolurilor (Șef achiziții, Achizitor, Contabil furnizori, plus dreptul Gestionarului) și cele 28 de tranzacții livrate cu sursele lor. Detaliile sunt în [A1, nota de implementare](A1-CONFIGURARE.md). Testele `PurchasingConfigurationIntegrationTests` și `PurchaseBehaviorTests` acoperă A1-A1 și partea din A1-A13 care ține de declarația comportamentelor; maparea câmpurilor sursă → destinație (variantă, UM, cantitate, preț) se testează când apar documentele (A3.1, A4.1), fiindcă azi nu există linii de destinație. Probele de folosire (`ITransactionUsageProbe`) și sursele (`ILinkableDocumentSource`) vin tot cu documentele.
- **A1.2 (02.12.2026)**: implementat. Migrația `2026.12.108` (`SupplierTerms`, `SupplierItem`, `SupplierItemMatchRule`, `SupplierUomMap`), procedurile `purch.usp_SupplierTerms_Get/List/Save`, `usp_SupplierItem_List/ListForVariant/Save/SetActive/Learn`, `usp_SupplierItemMatchRule_*`, `usp_SupplierUomMap_*` și `usp_SupplierMatch_Load`; `ISupplierCatalog` (condițiile, catalogul pe variantă, `MatchAsync`, `LearnAsync`) cu potrivirea în cascadă ca logică pură (`SupplierMatcher`, o singură cursă spre bază per document). Detaliile sunt în [A1, nota de implementare](A1-CONFIGURARE.md). Teste: `SupplierMatcherTests` (A1-A7, tabel de cazuri), `SupplierCatalogIntegrationTests` (A1-A8, A1-A9, condițiile furnizorului, drepturile). Evenimentele `CatalogFurnizorModificat` (salvare, activare/dezactivare, învățare) și `FurnizorBlocat` (doar la schimbarea stării) se scriu în outbox; consumatorul `DeactivateCatalogForPartner` (`PartenerModificat`, înregistrat în Worker) dezactivează rândurile partenerului care nu mai e furnizor activ; `ArticolModificat` nu cere consumator, fiindcă varianta inactivă se vede prin legătura cu Nucleul. Rămase pentru pașii următori: pasul 7 al cascadei (linia comenzii deschise, A3), notificarea achizitorului la `AnafInactive`, dezactivarea listelor de prețuri la pierderea rolului (A1.3), motivul de deblocare cu jurnalul de excepții (A7), `LastPrice` (A5), ecranele (A1.4).
- **A1.3 (02.12.2026)**: implementat. Migrația `2026.12.109` (`SupplierPriceList`, `SupplierPriceListLine`), procedurile `purch.usp_SupplierPriceList_List/Get/Save/Activate/Close/Delete/DeactivateForPartner`, `usp_SupplierPrice_Load` și `usp_SupplierImport_Resolve`; `ISupplierPriceProvider` (propunerea de preț: pragul cel mai mare ≤ cantitatea în UM de bază, apoi ultimul preț, conversia monedei la cursul zilei) cu alegerea ca logică pură (`SupplierPriceSelector`); importurile Excel ale catalogului și ale listelor de prețuri; evenimentul `PreturiFurnizorModificate`; consumatorul `PartenerModificat` închide și listele de prețuri. Detaliile și precizările sunt în [A1, nota A1.3](A1-CONFIGURARE.md). Teste: `SupplierPriceSelectorTests` (A1-A10), `SupplierPriceIntegrationTests` (A1-A11, A1-A10 din bază, importurile, consumatorul, drepturile). Rămase pentru pașii următori: contractul-cadru ca sursă 1 a prețului (A3), listele din oferta acceptată (`SourceQuotationId`, A2), notificarea achizitorului la `AnafInactive`, ecranele (A1.4).
- **A1.4 (02.12.2026)**: implementat. Ecranele a1-04 (Catalog furnizori), a1-05 (Prețuri furnizori) și a1-06 (Configurare › Achiziții › Generale) sunt în aplicația web, cu grupul de meniu Achiziții › Furnizori; a1-03 este componenta reutilizabilă `DocumentTrailPanel` și endpoint-ul `GET /api/core/document-links/trail` din Nucleu (limitat la firma curentă). Panoul se montează pe ecranul Comenzii la A3.4. Detaliile sunt în [A1, nota A1.4](A1-CONFIGURARE.md).
- **A3.1 (02.12.2026)**: implementat. Comanda manuală (`CF-MAN`) cu linii și livrări eșalonate, regulile și jurnalul de aprobare (aduse din A2, decizia 1), aprobarea pe praguri, trimiterea cu PDF și email în outbox, `IPurchaseOrderSupply` și evenimentul `ComandaFurnizorEmisa`; migrația `2026.12.110`, erorile `53103`, `53104`, `53106` și `53201–53213`. Decizia de aprobare cere `Purch.Order.View` (pipeline-ul refuză comenzile fără permisiune), iar valorile comenzii le calculează handlerul. Detaliile și ce rămâne sunt în [A3, nota A3.1](A3-COMENZI.md). Teste: `PurchaseOrderRulesTests`, `PurchaseOrderIntegrationTests` (A3-A2, A3-A3, A3-A4, A3-A8, A1-A12).
- **A3.2 (02.12.2026)**: implementat. Confirmarea cu diferențe (cantitate, dată, preț) și deciziile ei, reviziile cu reaprobare și refacerea versiunii refuzate, închiderea și redeschiderea restului, anularea cu emailul către furnizor, jobul zilnic de reamintiri idempotent; migrația `2026.12.111`, comanda ca sursă de legături (`ILinkableDocumentSource`) și evenimentele `ComandaFurnizorConfirmata`, `ComandaFurnizorModificata`, `ComandaFurnizorInchisa`. Închiderea automată la NIR și consumatorii de evenimente rămân la A4–A5. Detaliile sunt în [A3, nota A3.2](A3-COMENZI.md). Teste: `PurchaseOrderLifecycleIntegrationTests` (A3-A5, A3-A6, A3-A7, A3-A9).
- **A3.3 (02.12.2026)**: implementat. `IPurchaseCommitments` (comandat − facturat, cu TVA, avans la data comenzii, restul la livrare + termen de plată) și rândul „Comenzi la furnizor (angajamente)” din prognoza F5, cu angajamentele neconfirmate separat, în afara soldului. Criteriul A3-A11 are test în Achiziții; vezi [A3 §A3.3](A3-COMENZI.md).
- **A3.4 (02.12.2026)**: implementat. Ecranele a3-01 (Comenzi, cu formularul comenzii manuale), a3-02 (fișa comenzii cu aprobarea și `DocumentTrailPanel`), a3-03 (Trimiterea), a3-04 (Confirmarea) și a3-05 (Revizii) sunt în aplicația web, iar `Configurare › Achiziții` afișează setările A3 ale firmei. Rămân în afara pasului: previzualizarea PDF și importul Excelului de confirmare (fără endpoint), fișa furnizorului cu `ConfirmationRequired`/`AutoEmailSupplier`. Detaliile sunt în [A3 §A3.4](A3-COMENZI.md).
