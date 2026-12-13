# ERP · 02.01 Nucleu · Planul de completare (N1–N15)

Plan întocmit pe 13.12.2026, la cererea lui Aurelian („pentru nucleu nu avem făcut niciun plan; trebuie verificat ce mai trebuie făcut, ce se mai poate îmbunătăți”).
Nucleul a fost implementat pe măsură ce l-au cerut celelalte module (etapele inițiale, A0 din Achiziții, nivelul A din [RAMAS-DE-FACUT-GENERAL](../RAMAS-DE-FACUT-GENERAL.md) §12.1), fără un plan propriu.
Planul de față vine dintr-o comparație între [NUCLEU.md](NUCLEU.md) (§3–§12 și precizările de la final) și cod: `src/Modules/Core`, `src/Auth`, `src/Shared`, `src/Host`, `src/Worker` și `src/Web/erp-web`.
Comparația s-a făcut prin citire și căutări, fără rularea testelor. Starea din cod a fiecărui punct se reconfirmă la începutul pasului care îl face.

Ca la celelalte module, fiecare pas se termină cu testele lui (criteriile din §12), commit și push pe `main` (`build/eod.ps1`) și integrarea SQL trecută; kitul și tagul se fac numai la cerere (`GIT-06`).
Lista din §5 se citește și se actualizează la fiecare pas (decizia din 10.12.2026).

## 1. Ordinea

1. **N1 integritatea datelor**: sunt defecte reale, care pot strica date deja salvate; la sfârșitul ei (N1.8–N1.11), localitatea SIRUTA obligatorie (D5), care cere completarea datelor existente.
2. **N2 retenția** și **N3 monitorul de integrări**: tabelele tehnice cresc fără limită, iar mesajele eșuate nu se pot relua din aplicație.
3. **N4 licența în Worker**: completează invariantul „modul nelicențiat = inactiv” (A6).
4. **N5–N7 evenimente, contracte și domeniul pe dimensiuni** (N5.3–N5.7: unificarea dublurilor în module, D6): deblochează punctele care așteaptă în Mijloace fixe (M6 §8) și Vânzări.
5. **N8–N12 funcționalități lipsă din specificație**: GDPR, profilul meu, asistentul, rapoartele, cheile API.
6. **N13 ANAF periodic**, **N14 testele criteriilor**, **N15 alinierea documentației**. N14 și N15 se pot face oricând; N15 e doar documentație.

## 2. Decizii de pornire

1. **D1 (13.12.2026, Aurelian, varianta B cu trei corecții): citirea tabelelor `core` din celelalte module.** Măsurat la decizie: 577 din 1.385 de obiecte programabile ale celorlalte module citesc direct 49 de tabele `core`; între celelalte module nu există citiri directe. Se acceptă citirea directă, fără scriere, a tabelelor din lista închisă din NUCLEU §7 (46 de tabele), cu coloanele citite drept contract și seed-urile de catalog ca singură excepție de scriere. P1 (Scop și principii), invariantul din `AGENTS.md` și NUCLEU §7 au fost modificate la decizie. Rescrierea procedurilor pe vederi `core.v_*` (varianta A) nu se face. Cele trei corecții, scoase din listă: `ItemBarcode` (N1.2), `Outbox` și `InboxProcessed` (N6.5).
2. **D2 (13.12.2026, Aurelian, varianta A): precizia valorii în legături.** `DocumentLink.Amount` / `AmountRon` devin `decimal(19,2)`, ca valorile documentelor (`SQL-07`), cu regula restului: preluarea care închide sursa ia exact diferența. Prețurile și cantitățile nu sunt atinse: prețul rămâne pe linia documentului (`decimal(19,6)`), cantitatea în `Qty` (`decimal(19,6)`, de exemplu 1,325 kg). La decizie, cele 30 de locuri care creează legături trimit numai cantitate sau valori cu 2 zecimale. Cota exactă (`Ratio`) pentru consumul parțial pe valoare se adaugă doar dacă apare un caz care o cere. Sub-pasul N1.6; NUCLEU §3.6.2 a fost corectat la decizie.
3. **D3 (13.12.2026, Aurelian, varianta B): drepturile SQL.** Rolurile pe schemă create de bootstrap (`role_core` … `role_rpt`, inclusiv `role_fa`) rămân cum sunt, iar utilizatorul aplicației e membru în toate. Nu se dau drepturi între module pe obiecte și nu se face mediul cu loginuri separate din §7: toate schemele au proprietarul `dbo`, deci lanțul de proprietate face ca drepturile să nu prindă o procedură care citește tabelele altui modul. Granița P1 se verifică printr-un test pe dependențele reale ale obiectelor (`sys.sql_expression_dependencies`), cu lista închisă din D1 (N14.6). §7 din NUCLEU.md și 08 §5.6 au fost corectate la decizie.
4. **D4 (13.12.2026, Aurelian, varianta C): nomenclatorul NC8.** `core.CnCode` rămâne cu un rând pe cod (modelul din nota A6.1), cu FK pe `ParentKey`. Se adaugă tabelul `core.CnCodeHistory`, cu o versiune pentru fiecare perioadă a unui cod (denumirea, UM suplimentară, `ValidFrom`, `ValidTo`, anul fișierului), scris de importul anual, ca nomenclatorul să se poată citi cum era la o dată trecută și ca un cod readus să-și păstreze perioadele vechi. Nu se fac versiunile pe rânduri din §7 (`UNIQUE (Code, ValidFrom)`, contradictoriu cu FK-ul pe `ParentKey`), indexul `(Kind, Code)` și `Key varchar(20)`. NUCLEU §7 a fost corectat la decizie (N1.5).
5. **D5 (13.12.2026, Aurelian, varianta A): localitatea din SIRUTA.** În România, localitatea are obligatoriu codul SIRUTA pe toate cele șase adrese (firma, adresele firmei, punctele de lucru, locațiile, partenerul și adresele lui); în străinătate rămâne text. Se acceptă costul: completarea datelor existente, alegerea manuală a adreselor nerezolvate, rândurile de import fără potrivire refuzate. Sub-pașii N1.8–N1.11; NUCLEU §3.1 și §9 au fost precizate la decizie.
6. **D6 (13.12.2026, Aurelian, varianta C): unificarea dublurilor.** Partenerii: consumatori ai lui `PartenerUnificat` în Vânzări, Achiziții, Finanțe, Stocuri și Mijloace fixe mută ciornele, documentele deschise și datele proprii pe păstrat; validatele rămân; soldul, fișa și rapoartele grupează pe partenerul efectiv; Finanțele leagă încasările de documentele celui unit. Articolele: unificarea refuzată cu stoc sau rezervări, ciornele mutate, rapoartele pe articolul efectiv; fără documente de stoc generate automat. Sub-pașii N5.3–N5.7; regula e în NUCLEU §5.
7. **D7 (13.12.2026, Aurelian): testele de volum la kit.** Testele `Category=Volume` (A18, C1-A10, F3-A13) rulează la orice kit (`-Kit`, inclusiv kitul de test), cu `-AllSql` și cu `-FullSql`; nu la livrarea obișnuită. Înlocuiește decizia din 09.12.2026 (doar kitul clientului). Aplicat la decizie în `build/eod.ps1`, `GIT-04`, `TESTE.md` și `CLAUDE.md`.

Deciziile D1–D8 au fost luate pe 13.12.2026 (D8, autentificarea Windows, a fost mutată în RAMAS-DE-FACUT-GENERAL); tabelul lor e în §5.3. O decizie nouă se adaugă aici și în §5.3, iar punctele care depind de ea se scot în §5.2.

## 3. Pașii

Fiecare parte (N1–N15) are sub-pași; fiecare sub-pas se livrează separat, cu testele lui.

| Pas | Conținut | Criterii | Stare |
| --- | --- | --- | --- |
| **N1** | **Integritatea datelor** | | |
| N1.1 | Setul de UM: `usp_UomSet_Save` refuză cu `50011` schimbarea factorilor, a UM de bază sau ștergerea unei linii când un articol cu setul are `FirstUsedAt` (acum rescrie liniile și actualizează `Item.BaseUomId` și pe articolele folosite) | invariantul 13 din §3.3 | ✓ Făcut (13.12.2026) |
| N1.2 | Codurile de bare: `ItemBarcode.VariantId` obligatoriu (migrarea completează codurile existente cu varianta implicită a articolului, apoi `NOT NULL`, index pe `VariantId`, `@VariantId` obligatoriu în `usp_ItemBarcode_Save`). Corecția D1: funcția publică `core.fn_ItemBarcode_Resolve` (listă de coduri → articol, variantă, UM, factor), pe care trec `inv.usp_InventoryCode_Resolve`, `purch.usp_SupplierMatch_Load` și `sales.usp_CustomerMatch_Load` | A27 | ✓ Făcut (13.12.2026) |
| N1.3 | Variantele în bază: index unic filtrat `(ItemId) WHERE Axis1ValueId IS NULL` pentru varianta implicită (acum `UQ_ItemVariant_Axes` e filtrat pe `IS NOT NULL`), `CK_ItemVariant_Slots` (sloturile ocupate în ordine), index care începe cu `ItemVariant.ItemId`; implicitele pe circuit unice pe `ItemUom` (indexuri filtrate, ca pe `UomSetLine`) | A24 | ✓ Făcut (13.12.2026), fără indexul variantei implicite (mutat în N14.7) |
| N1.4 | Chei și indexuri: indexuri pe FK-urile fără index (`Partner.IntraGroupCompanyId`, `Partner.MergedIntoId`, `Item.MergedIntoId`, `Item.DepositItemId`, `Item.CpvCode`, `ItemAllowedValue(ValueId)`, `ItemGroupDefaultValue(ValueId)`, `ValueListGroup(ParentId)`); FK `UnitOfMeasure.UneceCode` → `UneceUnit`; `Item.CnCode` trece pe `varchar(8)` cu CHECK de 8 cifre, ca pe familie și variantă | — | ✓ Făcut (13.12.2026) |
| N1.5 | Istoricul NC8 (D4): `core.CnCodeHistory` (`Key`, `Code`, `ValidFrom`, `ValidTo`, denumirile, `SupplementaryUom`, `SourceVersion`; UX `(Key, ValidFrom)`, index `(Code, ValidFrom)`), completat cu o versiune pentru fiecare cod existent; FK `CnCode.ParentKey` → `Key` (după verificarea orfanilor). `usp_NomenclatureImport_Apply` închide și deschide versiuni (cod modificat, eliminat, readus) fără să șteargă perioadele vechi; `usp_CnCode_IsValid` pe istoric; procedura publică `usp_CnCode_AtDate` (denumirea și UM suplimentară la o dată, pentru Intrastat S7.7); istoricul în ecranul NC8; testul A6-A11 completat | A6-A11 | ✓ Făcut (13.12.2026) |
| N1.6 | Precizia legăturilor (D2): migrarea verifică întâi că nicio legătură nu are în `Amount` / `AmountRon` zecimale nenule după a doua (altfel se oprește, cu lista), apoi le trece pe `decimal(19,2)`, cu tipurile tabelare și procedurile care le folosesc (recreate); procedura de consum aplică regula restului (preluarea care închide sursa ia diferența exactă); test pe trei preluări de 33,33 dintr-o linie de 100,00 | — | ✓ Făcut (13.12.2026) |
| N1.7 | Mesaje, coduri și roluri: seria anului nou creată automat și după un an lipsă, sau mesaj care spune ce serie să se adauge (acum `50001` criptic); cod propriu `CORE_PARTNER_DUPLICATE_CODE` în `usp_Partner_Save` (acum `50018` generic), cu mesajul pe câmpul cod; rolul AUDITOR primește în seed orice permisiune `Core.*.View` (`LIKE`, ca la Vânzări și Mijloace fixe), nu o listă fixă | — | ✓ Făcut (13.12.2026) |
| N1.8 | Localitatea SIRUTA (D5), datele existente: migrarea completează `CitySirutaCode` pe cele șase tabele de adrese (`Company`, `CompanyAddress`, `Branch`, `Location`, `Partner`, `PartnerAddress`) cu `fn_CityMatch`, pentru adresele din România, și raportează câte rămân; lista „Adrese fără localitate SIRUTA”, cu propunerile cele mai apropiate și alegerea pe loc, cu permisiunea entității | — | ✓ Făcut (13.12.2026) |
| N1.9 | Localitatea SIRUTA, regula: `usp_City_Resolve` refuză adresa din România fără localitate din nomenclator, cu `CORE_CITY_REQUIRED` pe câmpul localitate (editarea unei adrese vechi nerezolvate cere alegerea); `CHECK (CountryCode <> 'RO' OR CitySirutaCode IS NOT NULL)` pe fiecare tabel, `WITH NOCHECK` cât mai există adrese nerezolvate, verificat pe date după completare | A9, A21 | ✓ Făcut (13.12.2026), fără `CHECK` (mutat în N14.8) |
| N1.10 | Localitatea SIRUTA în import și ANAF: rândul de import cu localitate negăsită devine eroare, cu propunerile în raport; la completarea de la ANAF localitatea negăsită rămâne de ales înainte de salvare | A18 | ✓ Făcut (13.12.2026) |
| N1.11 | Localitatea SIRUTA în UI: alegerea obligatorie pentru România pe toate formularele de adresă (firmă, punct de lucru, locație, partener, adresele lor), cu filtrul pe județ | — | ✓ Făcut (13.12.2026) |
| **N2** | **Retenția (§4.9)**, cu joburi în Worker, ștergere în loturi și duratele în setări („tehnice configurabile”) | | |
| N2.1 | Outbox-ul procesat după 30 de zile (`usp_Outbox_Purge`) și `InboxProcessed` pe aceeași fereastră; setările de retenție | §4.9 | De făcut |
| N2.2 | `IdempotencyKey`: `usp_IdempotencyKey_Claim` ignoră cheia mai veche de 24 de ore, iar jobul o șterge | §4.1, A16 | De făcut |
| N2.3 | `LoginEvent` după un an | §4.9 | De făcut |
| N2.4 | Atașamentele trimise de programările de rapoarte (rămas din A4.3) | §4.9 | De făcut |
| **N3** | **Monitorul de integrări (§4.5, §10, §11.1)** | | |
| N3.1 | API-ul outbox-ului: lista cu filtre (stare, tip, perioadă), detaliul mesajului, `usp_Outbox_Retry` pentru cele `Failed` (cu audit), cu permisiunea `Core.Integration.Monitor` (acum livrată, dar nefolosită) | — | De făcut |
| N3.2 | Tabul „Integrări” din Configurare › Sistem, cu contorul de eșuate | — | De făcut |
| N3.3 | Health-check-ul ceasului serverului față de SQL (alertă peste 2 minute, §4.6) | — | De făcut |
| **N4** | **Licența în Worker și consumatori (§4.4 p.3)** | | |
| N4.1 | `OutboxDispatcher` sare peste consumatorii modulelor nelicențiate (mesajul rămâne și se livrează după activare) | A6 | De făcut |
| N4.2 | Joburile Hangfire ale modulelor nelicențiate nu rulează (verificare la execuție; licența se reîncarcă la 5 minute) | A6 | De făcut |
| N4.3 | Evenimentul `LicentaActualizata` la încărcarea licenței | — | De făcut |
| N4.4 | Testul de pornire cu licență parțială (endpoint-uri, meniu, joburi) și refuzul la pornire cu mesaj clar | A6, A7 | De făcut |
| **N5** | **Evenimente (§5) și unificarea dublurilor în module (D6)** | | |
| N5.1 | `ArticolModificat` primește `ItemFamilyId` și se publică și din `SetItemFamily` și `SaveItemModel`. `VariantaArticolModificata` **nu** se publică (decizia din 08.12.2026, RAMAS-DE-FACUT-GENERAL) | — | De făcut |
| N5.2 | `CodNcArticolModificat` la schimbarea NC8 pe articol, familie sau variantă, inclusiv din importul anual (acum `NomenclatorFiscalModificat` cu `Kind = CnCode`, nedocumentat) | — | De făcut |
| N5.3 | Contractul de veto al unificării (de exemplu `IMergeCheck`, după modelul `IMasterDataBlockCheck`), apelat de `MergePartners` și `MergeItems` înainte de scriere; Stocurile refuză unificarea articolului cu stoc sau rezervări (cod nou, mesaj cu gestiunile) | — | De făcut |
| N5.4 | Consumatori idempotenți (inbox) ai lui `PartenerUnificat` în Vânzări, Achiziții, Finanțe, Stocuri și Mijloace fixe: ciornele, documentele deschise și datele proprii ale modulului (condițiile și catalogul furnizorului, condițiile și prețurile clientului) trec pe păstrat; la conflict rămân cele ale păstratului; validatele nu se ating | — | De făcut |
| N5.5 | Consumatori ai lui `ArticolUnificat` pentru ciorne și datele proprii (catalogul furnizorului, listele de prețuri) | — | De făcut |
| N5.6 | Partenerul și articolul efectiv (funcție publică a Nucleului peste `MergedIntoId`, urmând lanțul); soldul și fișa partenerului din Finanțe pe partenerul efectiv, iar încasările și plățile se leagă de documentele celui unit | — | De făcut |
| N5.7 | Rapoartele pe partener și pe articol ale modulelor pe partenerul și articolul efectiv; ecranul Dubluri (CFG-15) arată ce se mută și motivul refuzului | — | De făcut |
| **N6** | **Contracte publice (§6)** | | |
| N6.1 | `IItemVariantService` complet: `FindByBarcodeAsync` (cu `usp_ItemVariant_FindByBarcode` publică: variantă + UM + factor), `GetAsync`, `GetGridAsync`, `SnapshotAsync` / `ItemVariantSnapshotDto` | A27 | De făcut |
| N6.2 | `MarkUsedAsync` pe listă (TVP), apelat la validarea oricărui document cu variante, nu doar din registrul de stoc (acum facturile de servicii nu blochează varianta, modelul și familia) | A26 | De făcut |
| N6.3 | `CompanySnapshotDto` cu punctul de lucru (`branchId`) și contul bancar implicit (antetul documentelor, §9 „Mențiuni obligatorii”) | — | De făcut |
| N6.4 | `BnrRatesJob` scrie prin `IExchangeRateWriter`, nu prin SQL și anvelopă copiate | A11 | De făcut |
| N6.5 | Corecțiile D1: funcția sau vederea publică a evenimentelor în așteptare din outbox, pe care trec `fin.usp_AccountingPeriod_SetStatus`, `fin.usp_PeriodClose_Check`, `fin.usp_PostingInTransit_Claim`, `fin.usp_PostingInTransit_Summary` și `inv.usp_Reconciliation_PendingEvents`; scrierea în `core.InboxProcessed` din `fin.usp_PostingInTransit_Claim` printr-o procedură publică a Nucleului | — | De făcut |
| **N7** | **Domeniul rolului pe dimensiuni (§3.4, §4.1)** | | |
| N7.1 | `HasPermission(permission, DimensionRef? scope)` aplică `DimensionScope` din atribuire (acum `HttpCurrentContext` și `OutboxDispatcher` ignoră `scope`), iar pipeline-ul transmite domeniul | — | De făcut |
| N7.2 | Filtrul pe listele care declară dimensiunea; primul consumator: responsabilul de loc din Mijloace fixe (M6 §8, PLAN-MIJLOACE-FIXE §5.5) | — | De făcut |
| **N8** | **GDPR (§9)** | | |
| N8.1 | „Anonimizează persoana” pe partenerul persoană fizică (`Core.Partner.Anonymize` există doar ca permisiune): datele personale din nomenclator, contacte și adrese înlocuite, documentele fiscale neschimbate, audit | A19 | De făcut |
| N8.2 | Exportul datelor unei persoane (art. 15 și 20) | — | De făcut |
| **N9** | **Profilul meu (§11.2, macheta 08)** | | |
| N9.1 | Ruta și meniul din antet; limba, firma implicită, preferințele de notificare (există în bază) | — | De făcut |
| N9.2 | Sesiunile proprii, cu închidere (acum doar administratorul, `/users/{id}/sessions`) | — | De făcut |
| **N10** | **Asistentul de configurare (§11.2, macheta 10)** | | |
| N10.1 | Pașii Nucleului (firma, serii, utilizatori, SMTP), cu steagul de setup existent | A1 | De făcut |
| N10.2 | Pașii modulelor licențiate (Mijloace fixe, CRM, BI din precizări), afișați după licență | — | De făcut |
| **N11** | **Rapoartele Nucleului (§10) și câmpurile lipsă din fișe** | | |
| N11.1 | Articole incomplete pentru e-Factura | — | De făcut |
| N11.2 | Lista transversală a variantelor (familie, grupă, atribute) | — | De făcut |
| N11.3 | Parteneri incompleți (CUI invalid, fără județ, fără localitate SIRUTA, legat de lista din N1.8) lângă dubluri | — | De făcut |
| N11.4 | Exportul jurnalului de audit prin `IReportExporter` | — | De făcut |
| N11.5 | Familiile ca tab în Configurare (§11) în locul rutei separate, cu sumarul lor (articole, variante, blocare) | — | De făcut |
| N11.6 | Codul de taxare inversă internă pe articol (`Item.DomesticReverseChargeCode`, citit de Vânzări, dar nescris nicăieri): salvare și câmp în fișă | — | De făcut |
| N11.7 | Sigla firmei: `LogoAttachmentId` cu FK spre `core.Attachment`, încărcarea și folosirea în PDF în locul `Branding:LogoPath` | — | De făcut |
| **N12** | **Cheile API și autentificarea (§9, §4.6, AGENTS.md)**; se citește întâi 08 §8 | | |
| N12.1 | `ids.ApiKey` (amprenta cheii, nu cheia), handler-ul de autentificare, contul tehnic/POS, revocarea, cheile refuzate la dezactivarea contului; tipurile „Formular web” (CRM) și „Ecran” (BI) rămân pentru modulele lor | — | De făcut |
| N12.2 | Ecranul cheilor în Utilizatori | — | De făcut |
| N12.3 | `/account/forgot`: acum pagină statică fără flux; fluxul cerut de 08 §8 sau pagina scoasă | — | De făcut |
| **N13** | **ANAF periodic (§9)** | | |
| N13.1 | Job de reîmprospătare `VatOnCollection` și `AnafInactive` pe partenerii activi, în loturi, cu notificare la schimbare (acum doar la căutare manuală și import) | — | De făcut |
| **N14** | **Testele criteriilor (§12)** | | |
| N14.1 | A15: căutarea pe 100.000 de parteneri și articole, p95 sub 500 ms | A15 | De făcut |
| N14.2 | A23 (`CORE_FISCAL_CODE_NOT_LICENSED` pe câmpul CUI, grupul cu un CUI lipsă), A25 (20 de validări concurente pe aceeași combinație), A27 (după N6.1) | A23, A25, A27 | De făcut |
| N14.3 | Completări: A2 printr-o comandă reală de validare (acum alocă direct), A11 cursul de închidere, A13 scanarea jurnalelor Serilog, A26 adăugarea de valori după blocare | A2, A11, A13, A26 | De făcut |
| N14.4 | Trăsăturile `02.01-A…` lipsă pe testele existente: A1, A7, A12, A21 (testele „brasov”); trăsătura A6 mutată de pe testul OpenAPI pe testul din N4.4 | A1, A6, A7, A12, A21 | De făcut |
| N14.5 | Test că permisiunile declarate în cod există în seed (catalogul vine din seed, nu e generat din cod, §3.4) | — | De făcut |
| N14.6 | Testul graniței dintre module în SQL (D3): pe baza de test, `sys.sql_expression_dependencies` nu are referințe dintr-un obiect al unui modul spre tabelele altei scheme, în afară de `core.v_*`, funcțiile și procedurile publice și lista închisă din NUCLEU §7 (D1); nicio scriere în `core` în afara seed-urilor de catalog; acoperă și interogările Dapper din `Infrastructure` (căutare în cod) | — | De făcut |
| N14.7 | Varianta implicită unică (din N1.3): testele modulelor (Mijloace fixe, Gestiune, Achiziții, Vânzări, circa 25 de fișiere) nu mai inserează direct variante suplimentare fără axe pe articole care au deja varianta implicită; folosesc varianta implicită sau variante cu axe (`usp_ItemVariant_Ensure`); apoi indexul unic filtrat `UX_ItemVariant_Default (ItemId) WHERE Axis1ValueId IS NULL`, cu verificarea dublurilor înainte | A24 | De făcut |
| N14.8 | Localitatea SIRUTA în bază (din N1.9): testele modulelor (circa 100 de fișiere din toate modulele) inserează direct firme, parteneri, puncte de lucru și locații din România fără `CitySirutaCode`; trec pe localități cu cod (sau prin procedurile Nucleului); apoi `CHECK (CountryCode <> 'RO' OR CitySirutaCode IS NOT NULL)` pe cele șapte tabele de adrese (inclusiv `CompanyVersion`), `WITH NOCHECK` cât mai există adrese nerezolvate (lista N1.8) | A9, A21 | De făcut |
| **N15** | **Alinierea specificației cu codul** (numai documentație) | | |
| N15.1 | §4–§6: licența stă în bază, nu în `erp.lic` (§4.4); Data Protection în loc de DPAPI (§4.7); evenimentele existente nedocumentate (`UtilizatorBlocat`, `PartenerUnificat`, `ArticolUnificat`) și Auth fără consumator pentru `UtilizatorDezactivat` (sesiunile se închid sincron) (§5); semnăturile reale (`IPrecisionService`, `ICompanyDirectory`, `IItemCatalog` în loc de `IItemLookup`, `ILicenseInfo`, `IExchangeRateWriter`) și contractele adăugate (`IEmailOutbox`, `IImportJobs`, `IReportExporter`, `IPeriodLock`, `IDocumentLinkService`, `IWorkingCalendar` etc.) (§6) | — | De făcut |
| N15.2 | §7, codurile de eroare: 50017–50022 au alt sens în `SqlErrors.cs`; 50023–50087 lipsesc; exemplul `THROW 50018/50019` din §3.3.1 e greșit (codul folosește 50083, 50080, 50081); `50028` (procedură publică apelată fără tranzacție, 500) documentat ca intenționat | — | De făcut |
| N15.3 | §8 și denumirile: permisiunile din seed lipsă din tabel; `IntraGroupCompanyId`, `ModuleCode`, `DimensionType`, `RequestType`, `ItemBarcode.VariantId`, `IsGroupParent` înlocuit de `CompanyGroup.ParentCompanyId`; scoaterea precizării MF `AppliesToAssetGroupIds`, contrazisă de precizarea din 09.12 | — | De făcut |
| N15.4 | Abaterile de audit: `CnCode` fără `RowVersion` / `CreatedAt` / `CreatedBy`; copiii rescriși integral (`UomSetLine`, `ItemUom`, `ItemAttribute`, `ItemAllowedValue`, `ItemFamily*`) fără audit propriu: documentate ca abatere sau completate | — | De făcut |

## 4. Note de implementare

Se completează la livrarea fiecărui pas.

**N1.1 (13.12.2026).** `core.usp_UomSet_Save`: cât timp un articol din set are `FirstUsedAt`, fiecare linie existentă trebuie să rămână cu aceeași UM, același factor și aceeași bază, altfel `50011` (`CORE_UOM_FACTOR_LOCKED`). Se pot adăuga UM noi și schimba implicitele pe circuit. Test: `Set_of_a_used_item_keeps_its_units_factors_and_base_but_accepts_new_units` (factor schimbat, linie scoasă, bază mutată refuzate; UM nouă acceptată).

**N1.2 (13.12.2026).** Migrarea `2026.12.260_ItemBarcode_VariantRequired` trece codurile fără variantă pe varianta implicită (fără axe) sau pe prima variantă, apoi `VariantId NOT NULL`, FK compus refăcut și `IX_ItemBarcode_VariantId`. `usp_ItemBarcode_Save`: fără variantă dată păstrează varianta codului existent sau ia varianta implicită; un articol fără variantă implicită cere alegerea (`50021`); în UI, opțiunea goală devine „varianta implicită a articolului”. `usp_Item_Merge` mută codurile pe varianta implicită a păstratului; dacă păstratul nu are una, codurile rămân pe articolul unit. Funcția publică `core.fn_ItemBarcode_Resolve` (numai coduri active ale variantelor active, factorul din excepția articolului, apoi din set, apoi 1) o folosesc `inv.usp_InventoryCode_Resolve` (acum întoarce varianta codului, nu doar varianta unică), `purch.usp_SupplierMatch_Load` și `sales.usp_CustomerMatch_Load` (înainte întorceau toate variantele active ale articolului). Teste: `A_barcode_belongs_to_a_variant_resolves_with_its_unit_factor_and_follows_a_merge` și verificarea din modelul articolului (cod fără variantă refuzat pe articol cu axe).

**N1.3 (13.12.2026).** Migrarea `2026.12.261_ItemVariant_ItemUom_Constraints`: `CK_ItemVariant_Slots` (slotul 2 cere slotul 1, slotul 3 cere slotul 2; migrarea se oprește dacă există date care îl încalcă), `IX_ItemVariant_ItemId` (nefiltrat, cu axele și `IsActive` incluse), `UX_ItemUom_Sales/Purchase/Pos` (filtrate; dublurile vechi păstrează prima linie). Indexul unic al variantei implicite nu s-a pus: codul de producție nu creează a doua variantă fără axe, dar testele din alte module o fac direct în SQL; intră în N14.7. Test: `Variant_axis_slots_fill_in_order_and_item_unit_exceptions_keep_one_default_per_circuit`.

**N1.4 (13.12.2026).** Migrarea `2026.12.262_Core_ForeignKeyIndexes_CnCode`: cele opt indexuri pe cheile străine (filtrate pe `NOT NULL` la coloanele opționale), `FK_UnitOfMeasure_UneceUnit` (codurile UM existente care lipsesc din listă se adaugă, ca în seed), `Item.CnCode varchar(8)` cu `CK_Item_CnCode`; varianta nu avea CHECK și a primit `CK_ItemVariant_CnCode` (migrarea curăță spațiile și se oprește la coduri invalide). Seed-ul listei UN/ECE a devenit `09_UneceUnits.sql`, ca pe o instalare curată să ruleze înaintea UM-urilor (generatorul și V5 actualizate). Test: `Item_nc8_code_has_eight_digits_and_units_use_an_accepted_unece_code`.

**N1.5 (13.12.2026).** Migrarea `2026.12.263_Create_CnCodeHistory`: tabela (FK pe `Key` spre `CnCode`, UX `(Key, ValidFrom)`, index filtrat `(Code, ValidFrom)`), o versiune pentru fiecare cod existent, apoi `FK_CnCode_Parent` (părinții lipsă devin rădăcini, ca nodul să rămână vizibil). Pe o instalare nouă istoricul îl completează seed-ul `43_CnCode_History.sql`, după seed-ul codurilor. `usp_NomenclatureImport_Apply`: verifică întâi că părintele unui rând acceptat există sau vine acceptat în lot (`50021`, nu eroarea FK), apoi închide versiunea codurilor eliminate și pe cea anterioară a codurilor noi, readuse sau modificate, și deschide una de la 1 ianuarie. `usp_CnCode_IsValid` citește istoricul (un cod scos rămâne valabil în perioada lui). `usp_CnCode_AtDate` e expusă în contractul `ITradeNomenclatureQuery.GetCnCodeAtDateAsync`; `usp_CnCode_History` alimentează `GET /api/core/cn-codes/{key}/history` și panoul „Istoricul codului” din ecranul NC8 (clic pe un cod NC8). Tipurile OpenAPI au fost completate numai cu ruta nouă: regenerarea completă schimba ordinea a sute de rute. Teste: A6-A11 completat (`02.01-N1.5`: validitate și denumire la o dată, două perioade la codul redenumit, una la cel respins) și `CnCodesPage.test.tsx`. Limitare rămasă: seed-ul `43_CnCode_2026.sql` sare un rând al cărui cod există sub altă cheie; un copil al lui ar încălca `FK_CnCode_Parent`, dar numai pe o bază în care importul a schimbat cheile codurilor din 2026 (nu se întâmplă: cheile eliminate rămân, cu `ValidTo`).

**N1.6 (13.12.2026).** Migrarea `2026.12.264_DocumentLink_AmountScale2`: se oprește cu primele 20 de legături care au zecimale nenule după a doua, apoi trece `Amount` / `AmountRon` pe `decimal(19,2)` (indexurile care le includ sunt refăcute) și recreează `core.DocumentLinkLineList` cu valorile pe `(19,2)`. Procedurile care folosesc tipul (`usp_DocumentLink_Consume`, `usp_DocumentLink_Available`) sunt șterse în migrare și recreate de Programmability. Regula restului, în `usp_DocumentLink_Consume`: pe o sursă măsurată în cantitate, legătura unică a destinației care ajunge la toată cantitatea liniei ia valoarea liniei minus valorile preluate deja (numai dacă toate preluările anterioare au valoare și restul e pozitiv). Sursele măsurate în valoare se închid oricum exact. Test: `The_receipt_that_closes_the_order_line_takes_the_exact_remaining_value` (33,33 + 33,33 + 33,34).

**N1.7 (13.12.2026).** `usp_NumberSeries_Next` creează seria anului din ultima serie cu reînnoire anuală dintr-un an anterior (nu doar din anul precedent); fără ea, mesajul `50001` numește tipul documentului, anul și seria de adăugat. `usp_Partner_Save` aruncă `50088` = `CORE_PARTNER_DUPLICATE_CODE` (și generatorul de coduri din serie folosește același cod); formularul partenerului pune mesajul pe câmpul cod (codul e adăugat în tabelul codurilor de eroare din NUCLEU). Seed-ul `03_RolePermissions.sql` dă rolului AUDITOR orice `Core.%.View` (nu și `Core.Partner.ViewPersonalData`). Teste: `New_year_series_is_created_from_the_last_year_with_a_series_even_after_a_year_without_documents`, mesajul verificat în testul seriei lipsă, codul în testul partenerilor.

**N1.8 (13.12.2026).** Completarea este seed-ul idempotent `17_AddressCitySiruta.sql`, nu o migrare: migrările rulează înaintea funcțiilor, deci nu pot folosi `fn_CityMatch` la o instalare curată. Seed-ul leagă adresele din România fără cod, cu nume unic în județ, pe șapte tabele (cele șase plus `CompanyVersion`, versiunile datelor firmei) și afișează câte rămân. Lista nerezolvatelor: `usp_AddressCity_Unresolved`. Zona organizației cere `Core.Company.Manage` pe firma curentă; zona partenerilor cere `Core.Partner.Manage` și vede numai partenerii accesibili, fără cei unificați. Fiecare adresă vine cu cel mult trei propuneri din județ, după primele litere. Alegerea: `usp_AddressCity_Set` verifică proprietarul (`50027`) și județul (`50022`), pune numele oficial și codul, iar la sediul firmei actualizează și versiunile cu același text. API: `GET /api/core/addresses/unresolved/{organization|partners}` și `PUT /api/core/addresses/{organization-city|partner-city}`, auditate `Core.Address.SetCity`. Ecranul Configurare › „Adrese fără localitate SIRUTA” oferă propunerile și căutarea în județ. Teste: integrare `A_romanian_address_without_a_siruta_city_is_listed_with_proposals_and_resolved_in_place`, `Company_seat_without_a_siruta_city_is_listed_and_resolved_together_with_its_versions`; Vitest `AddressCityPage.test.tsx`.

**N1.9 (13.12.2026).** `usp_City_Resolve` aruncă `50089` = `CORE_CITY_REQUIRED` (400) când adresa din România rămâne fără cod: numele nu există sau nu e unic în județ. Bucureștiul cere sectorul. Regula acoperă și editarea unei adrese vechi nerezolvate, pentru că toate cele șase proceduri de salvare trec prin `usp_City_Resolve`. Formularele primesc mesajul pe câmpul `city`, prin `applyServerErrors` (comun tuturor formularelor de adresă). Codul e adăugat în tabelul erorilor din NUCLEU. `CHECK`-ul pe tabele nu s-a pus: și cu `WITH NOCHECK`, rândurile noi sunt verificate, iar circa 100 de fișiere de test din toate modulele inserează direct adrese din România fără cod; intră în N14.8. Teste: `Romanian_address_with_a_city_missing_from_siruta_is_refused_and_an_old_unresolved_one_must_be_chosen_on_edit`, testul localităților (ambiguu și negăsit refuzate), Vitest `forms.test.ts`. Testele Core care salvau firme cu „București” folosesc acum „Sectorul 1”.

**N1.10 (13.12.2026).** Migrarea `2026.12.265_Create_CityMatchList` adaugă tipul `core.CityMatchList`. `core.fn_CityProposals` dă cel mult șase propuneri din județ: întâi satele omonime, apoi același început de nume; prefixele „Mun.”, „Oraș” etc. se ignoră, iar în București apar sectoarele. Funcția e folosită și de lista din N1.8. `core.usp_City_MatchMany` leagă dintr-o dată localitățile unui import, cu `fn_CityMatch`, ca la salvare. Importul de parteneri (`ResolveCitiesAsync`, după validare și după completarea ANAF) face eroare pe rând, cu propunerile, din orice localitate din România negăsită, ambiguă sau lipsă. Rândul bun ia numele oficial și `CitySirutaCode`, păstrat în rândul jobului și trimis la salvare. „Preia de la ANAF” (`LookupAnafCompany`) întoarce `CitySirutaCode` și numele oficial când localitatea e unică în județ; altfel formularul partenerului pune pe câmpul localitate mesajul să fie aleasă din listă. `CityField` păstrează codul pus odată cu județul (nu îl mai șterge la schimbarea județului din completarea ANAF). Teste: integrare `Romanian_row_with_a_city_missing_from_siruta_is_an_error_with_proposals_and_a_found_city_takes_its_code`, testul ANAF al importului (localitatea legată), testul `LookupAnafCompany` (unică și ambiguă); Vitest `partnerModel.test.ts`.

**N1.11 (13.12.2026).** Regula comună `requireCountyForRomania` a devenit `requireRomanianAddress` (`components/forms.ts`). Pentru România cere județul, apoi localitatea aleasă din lista SIRUTA a județului (`citySirutaCode`), cu mesajul pe câmpul localitate. Se aplică pe firmă, punct de lucru, locație (numai dacă s-a ales România), adresele firmei, fișa partenerului și adresele lui (aceeași schemă ca adresele firmei). Lista localităților e deja filtrată pe județ (`CityField`). Teste Vitest: regulile adresei în `OrgForms.test.tsx`; fișa partenerului cu localitatea ANAF ambiguă (`PartnerForm.test.tsx`, mock-ul `CityField` simulează alegerea din listă).

## 5. Rămase de făcut (verificat la 13.12.2026)

### 5.1 Lucru care se poate face autonom

Toate deciziile din §5.3 sunt luate (13.12.2026), iar niciun sub-pas nu așteaptă alt modul: toți sub-pașii din §3 se fac autonom. Constatările mărunte din comparația inițială au fost trecute ca sub-pași (N1.4, N1.7, N12.3, N15.2, N15.4).

### 5.2 Lucru care așteaptă o decizie

Se completează pe măsura rezolvării pașilor: un punct care cere o decizie se scoate din sub-pasul lui, se trece aici și nu se începe până la răspunsul din §5.3; după răspuns intră în sub-pasul indicat și se scoate de aici.

| Punct | Sub-pasul | Decizia |
| --- | --- | --- |

### 5.3 Decizii pentru responsabilul proiectului

| # | Întrebare | Situația | Pași afectați |
| --- | --- | --- | --- |
| D1 | ~~Celelalte module citesc tabelele `core` direct, în procedurile lor?~~ | **Hotărât 13.12.2026: varianta B cu trei corecții** (§2): lista închisă din NUCLEU §7; corecțiile în N1.2 și N6.5, testul în N14.6 | N1.2, N6.5, N14.6 |
| D2 | ~~`DocumentLink.Amount` / `AmountRon`: `decimal(19,4)` sau `decimal(19,2)`?~~ | **Hotărât 13.12.2026: varianta A** (§2): `decimal(19,2)` cu regula restului | N1.6 |
| D3 | ~~Rolurile SQL pe modul din §7 se fac sau se scot din specificație?~~ | **Hotărât 13.12.2026: varianta B** (§2): rolurile pe schemă rămân, granița se verifică prin testul de dependențe (N14.6) | N14.6 |
| D4 | ~~`core.CnCode` cu versiuni de valabilitate sau un rând pe cod?~~ | **Hotărât 13.12.2026: varianta C** (§2): un rând pe cod plus `core.CnCodeHistory` (N1.5) | N1.5 |
| D5 | ~~Localitatea obligatoriu din SIRUTA sau text liber rezolvat automat?~~ | **Hotărât 13.12.2026: varianta A** (§2): obligatoriu în România pe toate adresele | N1.8–N1.11 |
| D6 | ~~Cine consumă `PartenerUnificat` / `ArticolUnificat`?~~ | **Hotărât 13.12.2026: varianta C** (§2): consumatori pentru parteneri în cinci module, articolele refuzate cu stoc | N5.3–N5.7 |
| D7 | ~~Testele de volum (A18) rulează la kitul de test?~~ | **Hotărât 13.12.2026: da, la orice kit** (§2); aplicat în `build/eod.ps1` | — |
| D8 | ~~Autentificarea Windows (`/account/windows`, `UserExternalLogin`), opțională în §9: se face?~~ | **Hotărât 13.12.2026:** mutată în [RAMAS-DE-FACUT-GENERAL](../RAMAS-DE-FACUT-GENERAL.md) §3 și §12.1 (A7), în afara planului Nucleului | — |

### 5.4 Dependențe de alte module

- **Vânzări / Finanțe**: `IPartnerExposureProvider` are doar implementarea implicită `NoPartnerExposure` (0), deci limita de credit se compară doar cu documentul curent; implementarea reală ține de sold (Finanțe) și comenzi deschise (Vânzări).
- **Finanțe**: `CursValutarActualizat` nu are consumator (reevaluarea, §5).
- **Mijloace fixe**: notificările pentru bunul terților negăsit și confirmarea anuală (M7.3, M6.5); vederea responsabilului de loc (N7).
- **Vânzări**: șabloanele PDF configurabile pe document (`PrintTemplateId`, V5.6) și legătura factură → notă de credit (V7.1) nu există în Nucleu; de reconfirmat cu Vânzările înainte de a intra într-un pas.

### 5.5 Limitări acceptate

- Ecranele pentru țări, județe și localități nu există; §3.5 le cere doar livrate cu kitul și actualizabile.
- `IX_ItemVariant_NameSearch` lipsește intenționat (căutarea variantelor e pe fragment, migrarea `2026.12.182`).
