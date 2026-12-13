# ERP · 02.01 Nucleu · Planul de completare (N1–N15)

Plan întocmit pe 13.12.2026, la cererea lui Aurelian („pentru nucleu nu avem făcut niciun plan; trebuie verificat ce mai trebuie făcut, ce se mai poate îmbunătăți”).
Nucleul a fost implementat pe măsură ce l-au cerut celelalte module (etapele inițiale, A0 din Achiziții, nivelul A din [RAMAS-DE-FACUT-GENERAL](../RAMAS-DE-FACUT-GENERAL.md) §12.1), fără un plan propriu.
Planul de față vine dintr-o comparație între [NUCLEU.md](NUCLEU.md) (§3–§12 și precizările de la final) și cod: `src/Modules/Core`, `src/Auth`, `src/Shared`, `src/Host`, `src/Worker` și `src/Web/erp-web`.
Comparația s-a făcut prin citire și căutări, fără rularea testelor. Starea din cod a fiecărui punct se reconfirmă la începutul pasului care îl face.

Ca la celelalte module, fiecare pas se termină cu testele lui (criteriile din §12), commit și push pe `main` (`build/eod.ps1`) și integrarea SQL trecută; kitul și tagul se fac numai la cerere (`GIT-06`).
Lista din §5 se citește și se actualizează la fiecare pas (decizia din 10.12.2026).

## 1. Ordinea

1. **N1 integritatea datelor**: sunt defecte reale, care pot strica date deja salvate.
2. **N2 retenția** și **N3 monitorul de integrări**: tabelele tehnice cresc fără limită, iar mesajele eșuate nu se pot relua din aplicație.
3. **N4 licența în Worker**: completează invariantul „modul nelicențiat = inactiv” (A6).
4. **N5–N7 contracte, evenimente și domeniul pe dimensiuni**: deblochează punctele care așteaptă în Mijloace fixe (M6 §8) și Vânzări.
5. **N8–N12 funcționalități lipsă din specificație**: GDPR, profilul meu, asistentul, rapoartele, cheile API.
6. **N13 ANAF periodic**, **N14 testele criteriilor**, **N15 alinierea documentației**. N14 și N15 se pot face oricând; N15 e doar documentație.

## 2. Decizii de pornire

1. **D1 (13.12.2026, Aurelian, varianta B cu trei corecții): citirea tabelelor `core` din celelalte module.** Măsurat la decizie: 577 din 1.385 de obiecte programabile ale celorlalte module citesc direct 49 de tabele `core`; între celelalte module nu există citiri directe. Se acceptă citirea directă, fără scriere, a tabelelor din lista închisă din NUCLEU §7 (46 de tabele), cu coloanele citite drept contract și seed-urile de catalog ca singură excepție de scriere. P1 (Scop și principii), invariantul din `AGENTS.md` și NUCLEU §7 au fost modificate la decizie. Rescrierea procedurilor pe vederi `core.v_*` (varianta A) nu se face. Cele trei corecții, scoase din listă: `ItemBarcode` (N1), `Outbox` și `InboxProcessed` (N6).
2. **D4 (13.12.2026, Aurelian, varianta C): nomenclatorul NC8.** `core.CnCode` rămâne cu un rând pe cod (modelul din nota A6.1), cu FK pe `ParentKey`. Se adaugă tabelul `core.CnCodeHistory`, cu o versiune pentru fiecare perioadă a unui cod (denumirea, UM suplimentară, `ValidFrom`, `ValidTo`, anul fișierului), scris de importul anual, ca nomenclatorul să se poată citi cum era la o dată trecută și ca un cod readus să-și păstreze perioadele vechi. Nu se fac versiunile pe rânduri din §7 (`UNIQUE (Code, ValidFrom)`, contradictoriu cu FK-ul pe `ParentKey`), indexul `(Kind, Code)` și `Key varchar(20)`. NUCLEU §7 a fost corectat la decizie (N1).
3. **D7 (13.12.2026, Aurelian): testele de volum la kit.** Testele `Category=Volume` (A18, C1-A10, F3-A13) rulează la orice kit (`-Kit`, inclusiv kitul de test), cu `-AllSql` și cu `-FullSql`; nu la livrarea obișnuită. Înlocuiește decizia din 09.12.2026 (doar kitul clientului). Aplicat la decizie în `build/eod.ps1`, `GIT-04`, `TESTE.md` și `CLAUDE.md`.
4. **D3 (13.12.2026, Aurelian, varianta B): drepturile SQL.** Rolurile pe schemă create de bootstrap (`role_core` … `role_rpt`, inclusiv `role_fa`) rămân cum sunt, iar utilizatorul aplicației e membru în toate. Nu se dau drepturi între module pe obiecte și nu se face mediul cu loginuri separate din §7: toate schemele au proprietarul `dbo`, deci lanțul de proprietate face ca drepturile să nu prindă o procedură care citește tabelele altui modul. Granița P1 se verifică printr-un test pe dependențele reale ale obiectelor (`sys.sql_expression_dependencies`), cu lista închisă din D1 (N14). §7 din NUCLEU.md și 08 §5.6 au fost corectate la decizie.

Ce cere decizia responsabilului proiectului e în §5.3; punctele care depind de ea sunt scoase din pași în §5.2 și nu încep până la răspuns. Restul pașilor se fac autonom (§5.1).

## 3. Pașii

| Pas | Conținut | Criterii | Stare |
| --- | --- | --- | --- |
| N1 | **Integritatea datelor.** `usp_UomSet_Save` refuză cu `50011` schimbarea factorilor, a UM de bază sau ștergerea unei linii când un articol cu setul are `FirstUsedAt` (acum rescrie liniile și actualizează `Item.BaseUomId` și pe articolele folosite). `ItemBarcode.VariantId` devine obligatoriu: migrarea completează codurile existente cu varianta implicită a articolului, apoi `NOT NULL`, index pe `VariantId`, `@VariantId` obligatoriu în `usp_ItemBarcode_Save`. Unicitatea variantei implicite în bază: index unic filtrat `(ItemId) WHERE Axis1ValueId IS NULL` (acum `UQ_ItemVariant_Axes` e filtrat pe `IS NOT NULL`, deci nu o acoperă) și `CK_ItemVariant_Slots` (sloturile ocupate în ordine). Implicitele pe circuit unice pe `ItemUom` (indexuri filtrate, ca pe `UomSetLine`). Indexuri pe FK-urile fără index: `Partner.IntraGroupCompanyId`, `Partner.MergedIntoId`, `Item.MergedIntoId`, `Item.DepositItemId`, `Item.CpvCode`, `ItemAllowedValue(ValueId)`, `ItemGroupDefaultValue(ValueId)`, `ValueListGroup(ParentId)`, un index care începe cu `ItemVariant.ItemId`. FK `UnitOfMeasure.UneceCode` → `UneceUnit`. Corecția D1: funcția publică `core.fn_ItemBarcode_Resolve` (listă de coduri → articol, variantă, UM, factor), pe care trec `inv.usp_InventoryCode_Resolve`, `purch.usp_SupplierMatch_Load` și `sales.usp_CustomerMatch_Load`. Istoricul NC8 (D4): migrarea creează `core.CnCodeHistory` (`Key`, `Code`, `ValidFrom`, `ValidTo`, denumirile, `SupplementaryUom`, `SourceVersion`; UX `(Key, ValidFrom)`, index `(Code, ValidFrom)`) și o completează cu o versiune pentru fiecare cod existent, din rândul curent; FK `CnCode.ParentKey` → `Key` (după verificarea orfanilor). `usp_NomenclatureImport_Apply` închide versiunea curentă și deschide una nouă la cod modificat (denumire sau UM suplimentară), închide la cod eliminat și deschide o versiune nouă la cod readus, fără să șteargă perioadele vechi. `usp_CnCode_IsValid` verifică valabilitatea la dată pe istoric (un cod readus rămâne valabil în perioadele vechi); procedura publică nouă `usp_CnCode_AtDate` (denumirea și UM suplimentară la o dată), pentru Intrastat (Stocuri S7.7) și declarațiile pe perioade trecute; ecranul NC8 arată istoricul codului. Testul A6-A11 completat cu istoricul | A24, invariantul 13 din §3.3 | De făcut |
| N2 | **Retenția (§4.9).** Joburi în Worker, cu durate în setări (spec: „tehnice configurabile”): outbox procesat după 30 de zile (`usp_Outbox_Purge`), `InboxProcessed` pe aceeași fereastră, `IdempotencyKey` după 24 de ore (și `usp_IdempotencyKey_Claim` ignoră cheia mai veche de 24 de ore), `LoginEvent` după un an, atașamentele trimise de programările de rapoarte (rămas din A4.3). Ștergere în loturi, fără blocarea tabelelor | §4.9, §4.1 | De făcut |
| N3 | **Monitorul de integrări (§4.5, §10, §11.1).** Lista outbox-ului cu filtre (stare, tip, perioadă), detaliul mesajului, `usp_Outbox_Retry` pentru cele `Failed` (cu audit), contorul de eșuate pe tabul „Integrări” din Configurare › Sistem, permisiunea `Core.Integration.Monitor` (acum livrată, dar nefolosită). Health-check-ul ceasului serverului față de SQL (alertă peste 2 minute, §4.6) | — | De făcut |
| N4 | **Licența în Worker și consumatori (§4.4 p.3).** `OutboxDispatcher` sare peste consumatorii modulelor nelicențiate (mesajul rămâne, se livrează după activare), joburile Hangfire ale modulelor nelicențiate nu rulează (verificare la execuție, licența se reîncarcă la 5 minute). Evenimentul `LicentaActualizata` la încărcarea licenței. Testul de pornire cu licență parțială (endpoint-uri, meniu, joburi) | A6, A7 | De făcut |
| N5 | **Evenimente (§5).** `ArticolModificat` primește `ItemFamilyId` și se publică și din `SetItemFamily` și `SaveItemModel`. `CodNcArticolModificat` la schimbarea NC8 pe articol, familie sau variantă (importul anual publică acum `NomenclatorFiscalModificat` cu `Kind = CnCode`, nedocumentat). Consumatorii `PartenerUnificat` / `ArticolUnificat` se stabilesc în §5.3 D6 (§5.2). `VariantaArticolModificata` **nu** se publică (decizia din 08.12.2026, RAMAS-DE-FACUT-GENERAL) | — | De făcut |
| N6 | **Contracte publice (§6).** `IItemVariantService` complet: `FindByBarcodeAsync` (cu `usp_ItemVariant_FindByBarcode` publică: variantă + UM + factor), `GetAsync`, `GetGridAsync`, `SnapshotAsync` / `ItemVariantSnapshotDto`. `MarkUsedAsync` pe listă (TVP) și apelat la validarea oricărui document cu variante, nu doar din registrul de stoc (acum facturile de servicii nu blochează varianta, modelul și familia). `CompanySnapshotDto` cu punctul de lucru (`branchId`) și contul bancar implicit (antetul documentelor, §9 „Mențiuni obligatorii”). `BnrRatesJob` scrie prin `IExchangeRateWriter`, nu prin SQL și anvelopă copiate. Corecțiile D1: funcția sau vederea publică a evenimentelor în așteptare din outbox, pe care trec `fin.usp_AccountingPeriod_SetStatus`, `fin.usp_PeriodClose_Check`, `fin.usp_PostingInTransit_Claim`, `fin.usp_PostingInTransit_Summary` și `inv.usp_Reconciliation_PendingEvents`; scrierea în `core.InboxProcessed` din `fin.usp_PostingInTransit_Claim` printr-o procedură publică a Nucleului | A27 | De făcut |
| N7 | **Domeniul rolului pe dimensiuni (§3.4, §4.1).** `HasPermission(permission, DimensionRef? scope)` aplică `DimensionScope` din atribuire (acum `HttpCurrentContext` și `OutboxDispatcher` ignoră `scope`), filtrul pe listele care declară dimensiunea. Primul consumator: responsabilul de loc din Mijloace fixe (M6 §8, PLAN-MIJLOACE-FIXE §5.5) | — | De făcut |
| N8 | **GDPR (§9).** „Anonimizează persoana” pe partenerul persoană fizică (`Core.Partner.Anonymize` există doar ca permisiune): datele personale din nomenclator, contacte și adrese înlocuite, documentele fiscale neschimbate, audit. Exportul datelor unei persoane (art. 15/20) | A19 | De făcut |
| N9 | **Profilul meu (§11.2, macheta 08).** Ruta și meniul din antet; limba, firma implicită, preferințele de notificare (există în bază), sesiunile proprii cu închidere (acum doar administratorul, `/users/{id}/sessions`) | — | De făcut |
| N10 | **Asistentul de configurare (§11.2, macheta 10).** Pașii Nucleului (firma, serii, utilizatori, SMTP), apoi pașii modulelor licențiate (Mijloace fixe, CRM, BI din precizări), steagul de setup existent | — | De făcut |
| N11 | **Rapoartele Nucleului (§10).** Articole incomplete pentru e-Factura, lista transversală a variantelor (familie, grupă, atribute), parteneri incompleți (CUI invalid, fără județ) lângă dubluri, exportul jurnalului de audit prin `IReportExporter`, sumarul familiilor (articole, variante, blocare); familiile ca tab în Configurare (§11) în locul rutei separate. Câmpurile lipsă din fișe: codul de taxare inversă internă pe articol (`Item.DomesticReverseChargeCode`, citit de Vânzări, dar nescris nicăieri) și sigla firmei (`LogoAttachmentId` cu FK spre `core.Attachment`, încărcare, folosire în PDF în locul `Branding:LogoPath`) | — | De făcut |
| N12 | **Cheile API (§9, §4.6, AGENTS.md).** `ids.ApiKey` (amprenta cheii, nu cheia), handler-ul de autentificare, contul tehnic/POS, revocarea, cheile refuzate la dezactivarea contului, ecranul din Utilizatori; tipurile „Formular web” (CRM) și „Ecran” (BI) rămân pentru modulele lor. Se citește întâi specificația de autentificare (08 §8) | — | De făcut |
| N13 | **ANAF periodic (§9).** Job de reîmprospătare `VatOnCollection` și `AnafInactive` pe partenerii activi, în loturi, cu notificare la schimbare (acum doar la căutare manuală și import) | — | De făcut |
| N14 | **Testele criteriilor (§12).** Noi: A15 (100.000 de parteneri și articole, p95 sub 500 ms), A23 (`CORE_FISCAL_CODE_NOT_LICENSED` pe câmpul CUI, grupul cu un CUI lipsă), A25 (20 de validări concurente pe aceeași combinație), A27 (după N6). De completat: A2 printr-o comandă reală de validare (acum alocă direct), A11 cursul de închidere, A13 scanarea jurnalelor Serilog, A26 adăugarea de valori după blocare. Trăsăturile `02.01-A…` lipsă pe testele existente: A1, A7, A12, A21 (testele „brasov”); trăsătura A6 mutată de pe testul OpenAPI pe testul din N4. Test că permisiunile declarate în cod există în seed (catalogul vine din seed, nu e generat din cod, §3.4). Testul graniței dintre module în SQL (D3): pe baza de test, `sys.sql_expression_dependencies` nu are referințe dintr-un obiect al unui modul spre tabelele altei scheme, în afară de `core.v_*`, funcțiile și procedurile publice și lista închisă din NUCLEU §7 (D1); nicio scriere în `core` în afara seed-urilor de catalog; acoperă și interogările Dapper din `Infrastructure` (căutare în cod) | A2, A6, A7, A11–A13, A15, A21, A23, A25–A27 | De făcut |
| N15 | **Alinierea specificației cu codul**, numai documentație: §4.4 licența stă în bază, nu în `erp.lic`; §4.7 Data Protection în loc de DPAPI; §5 evenimentele existente nedocumentate (`UtilizatorBlocat`, `PartenerUnificat`, `ArticolUnificat`) și Auth fără consumator pentru `UtilizatorDezactivat` (sesiunile se închid sincron); §6 semnăturile reale (`IPrecisionService`, `ICompanyDirectory`, `IItemCatalog` în loc de `IItemLookup`, `ILicenseInfo`, `IExchangeRateWriter`) și contractele adăugate (`IEmailOutbox`, `IImportJobs`, `IReportExporter`, `IPeriodLock`, `IDocumentLinkService`, `IWorkingCalendar` etc.); §7 tabelul codurilor (50017–50022 au alt sens în `SqlErrors.cs`; 50023–50087 lipsesc; exemplul `THROW 50018/50019` din §3.3.1 e greșit, codul folosește 50083, 50080, 50081); §8 permisiunile din seed lipsă din tabel; denumirile (`IntraGroupCompanyId`, `ModuleCode`, `DimensionType`, `RequestType`, `ItemBarcode.VariantId`, `IsGroupParent` înlocuit de `CompanyGroup.ParentCompanyId`); scoaterea precizării MF `AppliesToAssetGroupIds`, contrazisă de precizarea din 09.12 | — | De făcut |

## 4. Note de implementare

Se completează la livrarea fiecărui pas.

## 5. Rămase de făcut (verificat la 13.12.2026)

### 5.1 Lucru care se poate face autonom

Nu depinde de nicio decizie din §5.3 și nu așteaptă alt modul. Pașii întregi: N2, N3, N4, N6, N7, N8, N9, N10, N11, N12, N13. Pașii N1, N5, N14 și N15 se fac autonom, fără părțile scoase în §5.2.

Puncte mici, fără pas propriu (intră în pasul indicat):

- `Item.CnCode` `nvarchar(10)` fără CHECK, față de `varchar(8)` cu CHECK pe familie și variantă (N1).
- Seria anului nou se creează automat doar din anul imediat anterior cu `AutoRollover = 1`; după un an lipsă, prima validare dă `50001` (N1, cu mesaj care spune ce serie să adauge).
- `usp_Partner_Save` aruncă `50018` generic pentru codul duplicat; cod propriu `CORE_PARTNER_DUPLICATE_CODE` (N1).
- Rolul AUDITOR din Nucleu are lista de permisiuni fixă; Vânzările și Mijloacele fixe folosesc `LIKE N'%.View'` (N1, în seed).
- `50028` (procedură publică apelată fără tranzacție) nu e mapat și dă 500; e intenționat (eroare de programare), de documentat (N15).
- `CnCode` fără `RowVersion` / `CreatedAt` / `CreatedBy`; copiii rescriși integral (`UomSetLine`, `ItemUom`, `ItemAttribute`, `ItemAllowedValue`, `ItemFamily*`) fără audit propriu: de documentat ca abatere sau de completat (N15).
- `/account/forgot` e o pagină statică fără flux; de verificat față de 08 §8 (N12).

### 5.2 Lucru care așteaptă o decizie

Se scoate din pas și nu se începe până la răspunsul din §5.3. După răspuns, punctul intră în pasul indicat.

| Punct | Pasul | Decizia |
| --- | --- | --- |
| Precizia `DocumentLink.Amount` / `AmountRon` (migrare dacă devine `decimal(19,2)`, altfel corectarea regulii în spec) | N15 | D2 |
| Localitatea obligatoriu din SIRUTA pe firmă, sediu, locație și partener (migrare de completare a `CitySirutaCode`, apoi obligatoriu) | N1 | D5 |
| Consumatorii `PartenerUnificat` / `ArticolUnificat` în Vânzări, Achiziții, Finanțe | N5 | D6 |
| Autentificarea Windows (`/account/windows`, `UserExternalLogin`) | — (pas nou, dacă se aprobă) | D8 |

### 5.3 Decizii pentru responsabilul proiectului

| # | Întrebare | Situația | Pași afectați |
| --- | --- | --- | --- |
| D1 | ~~Celelalte module citesc tabelele `core` direct, în procedurile lor?~~ | **Hotărât 13.12.2026: varianta B cu trei corecții** (§2): lista închisă din NUCLEU §7; corecțiile în N1 și N6, testul în N14 | N1, N6, N14 |
| D2 | `DocumentLink.Amount` / `AmountRon`: `decimal(19,4)` (cum spune §3.6.2 și cum e în cod) sau `decimal(19,2)` (regula SQL pentru valori)? | Contradicție în specificație | N15 |
| D3 | ~~Rolurile SQL pe modul din §7 se fac sau se scot din specificație?~~ | **Hotărât 13.12.2026: varianta B** (§2): rolurile pe schemă rămân, granița se verifică prin testul de dependențe (N14) | N14 |
| D4 | ~~`core.CnCode` cu versiuni de valabilitate sau un rând pe cod?~~ | **Hotărât 13.12.2026: varianta C** (§2): un rând pe cod plus `core.CnCodeHistory` (N1) | N1 |
| D5 | Localitatea obligatoriu din nomenclatorul SIRUTA (§3.1) sau text liber rezolvat automat (`usp_City_Resolve`, cum e acum)? | `City` e text `NOT NULL`, `CitySirutaCode` opțional | N1 |
| D6 | Cine consumă `PartenerUnificat` / `ArticolUnificat`? | Contractul spune că Vânzările, Achizițiile și Finanțele își mută documentele pe partenerul păstrat, dar nu există consumatori; documentele validate sunt imutabile, deci probabil doar ciornele și nomenclatoarele modulelor | N5 |
| D7 | ~~Testele de volum (A18) rulează la kitul de test?~~ | **Hotărât 13.12.2026: da, la orice kit** (§2); aplicat în `build/eod.ps1` | — |
| D8 | Autentificarea Windows (`/account/windows`, `UserExternalLogin`), opțională în §9: se face? | Nu există | — |

### 5.4 Dependențe de alte module

- **BI** (neimplementat): `ReportSchedule.ReportPackId`, `WaitForEvent`, `ParamsJson`; `IHomeWidgetProvider`; setarea `ReportingConnection`; cheile de dispozitiv „Ecran”.
- **CRM** (neimplementat): rolul de partener `Prospect`; cheile API „Formular web” (după N12).
- **Vânzări / Finanțe**: `IPartnerExposureProvider` are doar implementarea implicită `NoPartnerExposure` (0), deci limita de credit se compară doar cu documentul curent; implementarea reală ține de sold (Finanțe) și comenzi deschise (Vânzări).
- **Finanțe**: `CursValutarActualizat` nu are consumator (reevaluarea, §5).
- **Mijloace fixe**: notificările pentru bunul terților negăsit și confirmarea anuală (M7.3, M6.5); vederea responsabilului de loc (N7).
- **Vânzări**: șabloanele PDF configurabile pe document (`PrintTemplateId`, V5.6) și legătura factură → notă de credit (V7.1) nu există în Nucleu; de reconfirmat cu Vânzările înainte de a intra într-un pas.

### 5.5 Limitări acceptate

- Ecranele pentru țări, județe și localități nu există; §3.5 le cere doar livrate cu kitul și actualizabile.
- `IX_ItemVariant_NameSearch` lipsește intenționat (căutarea variantelor e pe fragment, migrarea `2026.12.182`).
