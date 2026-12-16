# Rămase generale

Lista unică a tot ce a rămas de făcut în proiect, strânsă la cererea lui Aurelian (15.12.2026) din listele părților. Listele părților rămân sursa detaliilor; un punct se închide întâi în lista lui, apoi aici (starea și pasul). Aurelian a cerut în aceeași zi ca punctele să fie rezolvate într-o sesiune autonomă, fără întrebări, cu deciziile luate de Claude în numele lui; aceste decizii se scriu la punctul lor ca **propuneri aplicate, de revăzut**, nu ca decizii validate.

**Nepreluate, cu motivul:** limitările acceptate din planuri (hotărâte, nu de făcut); anexele lui Sommarskog despre servere legate, CLR și Service Broker (standarde §7, T4: tehnologii nefolosite în proiect).

**Surse:** [Nucleu, plan §5](02-module-principale/01-nucleu/PLAN-NUCLEU.md) · [Finanțe, RAMAS-DE-FACUT](02-module-principale/02-finante-contabilitate/RAMAS-DE-FACUT.md) · [Vânzări, plan §7](02-module-principale/03-vanzari/PLAN-VANZARI.md) · [Achiziții, plan §5](02-module-principale/04-achizitii/PLAN-ACHIZITII.md) · [Stocuri, plan §8](02-module-principale/05-stocuri/PLAN-STOCURI.md) · [Mijloace fixe, plan §5](02-module-principale/15-mijloace-fixe/PLAN-MIJLOACE-FIXE.md) · [lista pe dependențe](02-module-principale/RAMAS-DE-FACUT-GENERAL.md) (§12, cu Integrările și modulele nefăcute) · [Bune practici: revizuirea §4](bune-practici/PLAN-REVIZUIRE.md), [standardele §7](bune-practici/PLAN-STANDARDE.md) · [revizia ecranelor](../revizie/REVIZIE_ECRANE.md) (toate cele 173 de ecrane revizuite; trei puncte rămase).

**Stări:** `De făcut` · `De revăzut` (propunere aplicată, așteaptă părerea lui Aurelian) · `Făcut` (cu pasul și data) · `Blocat` (cu ce lipsește). Ordinea din fiecare secțiune e ordinea de lucru.

## 1. Se pot face din depozit, fără nimic din afară

### 1.1 Unelte, standarde și teste de interfață

| # | Punct | Sursă | Stare |
| --- | --- | --- | --- |
| R1 | `sales.usp_SalesAgent_Save`: `UPDATE`-ul și `SELECT`-ul final filtrează numai după `Id`, fără `CompanyId` (`SP-25`) | Standarde §7 (T10) | Făcut (G1, 15.12.2026) |
| R2 | `SalesCustomerIntegrationTests` și `SalesCreditIntegrationTests` calculează „azi” ca UTC+2 (`NET-29`) | Standarde §7 (T10) | Făcut (G1, 15.12.2026) |
| R3 | `AgentsPage.tsx`: numele agentului are `maxLength={100}`, coloana are 150 | Standarde §7 (T10) | Făcut (G1, 15.12.2026) |
| R4 | `build/eod.ps1` judecă Pester după `FailedCount`: un fișier de test care nu se încarcă nu oprește livrarea | Standarde §7 (T9) | Făcut (G2, 15.12.2026) |
| R5 | `build/ReviewChecks.psm1` nu rulează verificarea Prettier și nici testele E2E (jurnalul revizuirii nu le dovedește); ieșirea cu 2 fără cerință și șablonul `-Init` nu au test | Standarde §7 (T9, T11) | Făcut (G2, 15.12.2026: Prettier și testele; E2E e R82) |
| R6 | Fișierele din `e2e` citesc răspunsurile cu tipuri scrise de mână, care pot contrazice contractul (sume declarate `number`) | Standarde §7 (T11) | Făcut (G3, 15.12.2026: toate tipurile scrise de mână comparate cu contractul; nicio zecimală declarată `number`, fără schimbări de cod) |
| R7 | `sales-pricing.spec.ts` și `sales-reports.spec.ts` pică rulate singure (depind de ordinea suitei) | Revizuire §4 | Făcut (G3, 15.12.2026: testele cer singure setările de vânzări) |
| R8 | Verificarea automată a regulii `UI-03b`: regenerarea tipurilor API și compararea cu `schema.d.ts` în mediul E2E | Standarde §7 (DS26, F5) | Făcut (G5, 15.12.2026: `npm run check:api`, rulat de `test-e2e.ps1` înaintea testelor) |
| R9 | Data UTC folosită ca „azi” nu e prinsă automat (`NET-29` verifică numai fusul) | Standarde §7 (T7) | Făcut (G4, 15.12.2026: test de arhitectură peste surse; testele iau ziua României, iar cinci locuri care verifică SQL iau ziua UTC a serverului din `SqlServerDay`; SQL e R85) |
| R10 | Afișările și estimările din interfață care citesc încă zecimalele text cu `Number` (valoarea liniei înainte de salvare, procente) Măsurat la 15.12.2026: 1.142 de apeluri `Number(` în 278 de fișiere, numai o parte pe sume; **Hotărât de Aurelian la 16.12.2026: previzualizare de pe server** (fără bibliotecă zecimală în browser; calculul rămâne într-un singur loc). Măsurat la 16.12.2026: circa 85 de rânduri cu aritmetică pe `Number(...)` în 49 de fișiere (Vânzări 26, Stocuri 22, Finanțe 19, Achiziții 9, Mijloace fixe 4, altele 5), dintre care o parte sunt cantități sau procente, nu sume. Regula aplicată: înmulțirile, procentele și rotunjirile vin de la server (câmp gata calculat sau rută de previzualizare); adunările și scăderile valorilor primite rămân în interfață, exacte (`format/money`). ~~Vânzări~~ (G23), ~~Stocuri~~ (G24), ~~Finanțe~~ (G25), ~~Achiziții~~ (G26), ~~Mijloace fixe și altele~~ (G27) făcute la 16.12.2026; `check:decimal` refuză aritmetica pe `Number(zecimal)` în toată interfața | Revizuire §4 | Făcut (G23–G27, 16.12.2026) |
| R11 | Durata lint-ului cu tipuri în pre-commit și pe mașina GitHub, nemăsurată; restul regulilor din `strict-type-checked` și `stylistic-type-checked` (V3) | Standarde §7 (T11) | De făcut |
| R12 | Conversiile `String(...)` scoase la T11 se sprijină numai pe tipurile generate: de probat cu suita E2E completă | Standarde §7 (T11) | Făcut (G6, 15.12.2026: suita E2E completă rulată de două ori după T11: 30 din 31, apoi 31 din 31; testul picat o dată e R88) |
| R81 | Din revizuirea G1: câmpul `Today` nefolosit în `SalesCreditIntegrationTests`; `SalesAnalysisIntegrationTests` citește `sales.SalesAgent` fără `CompanyId`; `DateTime.UtcNow` ca moment în `DeliveryLogisticsIntegrationTests` (de văzut dacă regula `TimeProvider` se aplică testelor) | Revizuirea G1 | Făcut (G7, 15.12.2026; `DateTime.UtcNow` ca moment rămâne: `Directory.Build.props` exceptează proiectele de teste de la `NET-15`) |
| R82 | Testele E2E nu intră în `prepare-review` (durează zeci de minute), deci jurnalul revizuirii nu le dovedește: lăsate în afară la G2, propunere aplicată; de revăzut de Aurelian | Standarde §7 (T11); G2 | De revăzut |
| R83 | Tabloul de bord al vânzărilor rămâne pe „Se încarcă…” când serverul răspunde 409 „Vânzările nu sunt inițializate pentru firmă” (firmă creată fără evenimentul de firmă, cum e cea demonstrativă): de arătat eroarea sau de inițializat la citire | Pasul G3 | Făcut (G10, 16.12.2026: erorile de client nu se mai reîncearcă, deci mesajul apare imediat pe toate ecranele) |
| R84 | Textul „Verificare” al regulii `NET-29` spune încă „data UTC folosită ca «azi», manual la revizuire”; de la G4 o prinde testul `TodaySourceTests`. Fișier de reguli: se schimbă la o revizuire cerută de Aurelian | Pasul G4 | De revăzut |
| R85 | „Azi” din ceas în afara lui `RomaniaTime` (`NET-29`): 14 proceduri și view-uri, două exporturi din aplicație, anul din ceas în trei proceduri, joburile de noapte programate după miezul nopții UTC, testele pereche | Revizuirea G4 | Făcut (G8 și G9, 15–16.12.2026) |
| R86 | Textul „Verificare” al regulii `UI-03b` și anexa de rulare (`Verificari_Rulare.md`) nu pomenesc încă `npm run check:api`, făcut la G5. Fișiere de reguli: se schimbă la o revizuire cerută de Aurelian | Pasul G5 | De revăzut |
| R87 | Din revizuirea G5: ~~`build/test-e2e.ps1` lasă `ASPNETCORE_ENVIRONMENT` și `DOTNET_ENVIRONMENT` setate în sesiunea apelantului~~ (făcut la G7; curățarea șterge variabilele, nu le readuce la valoarea de dinaintea rulării); rămâne: `check-api.mjs` nu are test automat și rulează numai din `test-e2e.ps1` (nu în `eod.ps1` sau în pre-commit) | Revizuirea G5 | De făcut |
| R88 | `fixed-assets-m7.spec.ts` e instabil: la scanarea pe telefon, notificarea „găsit” nu a apărut în 5 s într-o rulare a suitei complete din trei rulări ale testului (singur și în a doua rulare completă a trecut); cauza nestabilită | Pasul G6 | De făcut |
| R89 | Nu există regulă SQL pentru „azi” (calculat în SQL cu `AT TIME ZONE N'GTB Standard Time'` sau primit de la aplicație): la G8 s-a ales calculul în SQL, propunere aplicată, de revăzut de Aurelian. Numele de fus a fost unificat la G9 (`E. Europe Standard Time` nu mai apare în `Programmability`; testul de arhitectură îl refuză) | Pasul G8 | De revăzut |
| R90 | Din revizuirea G9, rămase după G11: `NET-29` exceptează numai `Erp.Licensing`, dar ziua locală e folosită și în `LicenseInfo.cs`, `LicenseRefresher.cs` și `GeneratorViewModel.cs` (de lămurit de Aurelian dacă excepția le acoperă: e text de regulă); o firmă nou creată primește 409 „neinițializat” până când Worker-ul consumă evenimentul de firmă, iar de la G10 mesajul apare imediat (de urmărit la o rulare E2E completă). Făcute la G10: gruparea pe lună din `inv.usp_InventoryCount_Accuracy`, comentariile din Worker, mențiunea din ADM-01; la G11: testul pe data din numele exporturilor, `retry: false` în cele patru teste Vitest | Revizuirea G9 | De făcut |
| R91 | `inv.usp_InventoryCount_StatusReport` numără inventarele anului cu `YEAR(c.ReferenceAt)` pe valoarea UTC: un inventar cu referința pe 31.12 după 22:00 UTC intră în anul vechi, deși ziua României e în anul nou (`NET-29`, aceeași speță ca luna reparată la G10) | Revizuirea G10 | Făcut (G11, 16.12.2026) |
| R92 | Din revizuirea G11: `GetInventoryStatusReport` și `GetStockAccuracy` nu au validator de formă, iar de la G11 un an sau o dată de capăt (`year` 0, 1, 9999; `from=0001-01-01`, `to=9999-12-31`) dă eroare SQL, deci 500 în loc de 400 (`NET-10`); subinterogările din `inv.usp_InventoryCount_StatusReport` pe `inv.InventoryCount` nu filtrează după `CompanyId` (`SP-25`, `SQL-16`; izolarea se ține prin gestiune) | Revizuirea G11 | Făcut (G12, 16.12.2026) |
| R93 | Din revizuirea G12: rutele nu declară toate răspunsul 400 în OpenAPI. Măsurat la 16.12.2026 pe `openapi/erp-api.json` (rute cu 400 declarat / total): `GET` 203 / 632 (Nucleu 8 / 91, Finanțe 156 / 161, Mijloace fixe 31 / 114, Integrări 1 / 7, Stocuri 4 / 63, Achiziții 2 / 77, Vânzări 1 / 117), scrieri 770 / 858 (lipsesc: Nucleu 18, Stocuri 12, Achiziții 50, Vânzări 3, Integrări 2, cont 3). Rămâne de hotărât de Aurelian dacă declararea devine regulă (`NET-10`) și, dacă da, un pas pe modul | Revizuirea G12 | De făcut (cere decizie; măsurat G22) |
| R94 | Codul TOTP greșit nu e limitat la activarea 2FA și la regenerarea codurilor de rezervă din `TwoFactorApi` (parola greșită blochează contul, codul greșit nu numără încercări); de hotărât dacă intră în aceeași blocare; mesajul „Autentificați-vă.” din `TwoFactorApi.CurrentAsync` e literal în cod, nu în `AccountText.resx` | Pasul G13 | Făcut (G14, 16.12.2026; de revăzut de Aurelian: codul greșit intră în blocarea parolei). |
| R95 | Din pasul și revizuirea G14 (autentificare): protecția la reutilizarea aceluiași cod TOTP în aceeași fereastră; `AccountFlow.FailedAsync` ignoră rezultatul lui `AccessFailedAsync` (la cereri simultane numără numai una, ca la autentificare); dezactivarea 2FA cere numai parola (la conturile cu 2FA neobligatoriu, sesiunea și parola ajung pentru o cheie nouă și coduri noi), de hotărât dacă cere și cod; cu 2FA activ, parola corectă de la dezactivare și de la schimbarea parolei nu readuce încercările eșuate la zero (de confirmat la rulare); `UserAccountStore.cs:85` are `ModifiedBy = user.CoreUserId ?? 1` (`NET-23`); fără test: blocarea din coduri la codurile de rezervă și redirecționarea paginii `/account/2fa` la blocare | Pasul G14 | De făcut |
| R96 | Din revizuirea G17: ~~`RecordSupplierInvoicePayment` fără `RequireTransaction` (`NET-22`)~~ făcut (G18); `purch.SupplierPerformanceMonth` și `purch.LeadTimeProposal` (migrarea `2026.12.130`, livrată) nu au coloanele de audit și nici excepția `SQL-19` consemnată; ~~A7 §7 fără `purch.SupplierQualityEvent`~~ făcut (G22); de confirmat cu Aurelian că un lot respins se notează o singură dată, și la a doua respingere | Revizuirea G17 | De făcut |
| R97 | Din revizuirea G18 (listele de alegere a costurilor de import): `purch.usp_SupplierInvoice_List` (`TOP 1000`) și `purch.usp_CustomsDeclaration_List` (`TOP 500`, toate stările) pot ascunde o factură de cost sau un DVI validat mai vechi, iar lista NIR-urilor nu e paginată pe server (`UI-10`); NIR-ul de stornare apare în listă și e refuzat abia de server; formularele a6-02/a6-03 țin starea în `useState`, nu în React Hook Form + Zod (`UI-04`); așezarea listelor de verificat vizual | Revizuirea G18 | De făcut |
| R98 | Din pasul G19: `IMasterDataBlockCheck.CheckPartnerAsync` (blocările și limita de credit a Nucleului) nu e apelat de niciun modul; Vânzările verifică prin `ICreditCheck`, cu limita din condițiile clientului. De hotărât dacă limita Nucleului (`core`) și cea a Vânzărilor se unifică sau una dispare | Pasul G19 | De făcut (cere decizie) |
| R99 | Din revizuirea G20: ~~F4 §3.6 nealiniat cu tabela `FxRevaluationRun`~~ făcut (G22); `fin.usp_Partner_Merge` actualizează pe toate firmele fără predicatul `CompanyId IN (SELECT Id FROM core.Company)` din `SQL-16c` (de verificat indecșii migrării `2026.12.267`); testul marcajului „de regenerat” nu probează mai multe firme | Revizuirea G20 | De făcut |
| R100 | Din revizuirea G21: `NET-22` cere `session.RequireTransaction()` în consumatori, dar la 16.12.2026 numai 13 fișiere cu consumatori o au; alte circa 40 (între ele `SalesFactEvents`, `FreezeSupplierPerformance`, `RegisterInvoices`, `PostEvents`, `PostStockEvents`, `PostFixedAssetEvents`) scriu prin `session.Transaction` sau prin store-uri, bazându-se pe tranzacția dispecerului. De ales: aplicare fișier cu fișier sau o garanție centrală (dispecerul refuză livrarea fără tranzacție, cu test de arhitectură); `sales.usp_Fact_Finalize` finalizează toate lunile până la cea închisă, indiferent dacă o lună anterioară e redeschisă în Finanțe (de confirmat) | Revizuirea G21 | De făcut |
| R101 | Din revizuirea G23: lista planurilor de facturare calcula `PeriodAmount` în SQL, altfel decât fișa planului și factura. La verificare: rotunjea deja fiecare linie, dar SQL Server scurta produsul cantitate × preț la 11 zecimale înainte de rotunjire, deci putea diferi cu un ban. **Rezolvat**: `sales.usp_BillingPlan_List` întoarce liniile, iar valoarea o calculează `BillingIndexation.PeriodAmount`, ca pe fișă | Revizuirea G23 | Făcut (G33, 16.12.2026) |
| R102 | Din revizuirea G26: valoarea estimată a referatului se rotunjea diferit la salvare (suma, apoi rotunjirea) și la trimitere și decizie (fiecare linie, în SQL, fără modul de rotunjire al firmei). **Rezolvat**: o singură regulă, fiecare linie rotunjită prin `IPrecisionService`, calculată în aplicație (`RequestValues`); returnarea și retragerea refac valoarea la cantitatea solicitată (rămânea cea micșorată de aprobator) | Revizuirea G26 | Făcut (G33, 16.12.2026) |
| R103 | Din revizuirea G26: firma fără rând în `purch.PurchaseSettings` avea toleranțe de preț diferite: setările și previzualizarea luau 0,5% și 10 lei, iar confirmarea (53211), salvarea și revizia comenzii (53204) luau 0. **Rezolvat**: cele trei proceduri citesc `purch.fn_PriceTolerance`, cu valorile implicite ale tabelului; celelalte setări au fost comparate și aveau deja valorile tabelului | Revizuirea G26 | Făcut (G34, 16.12.2026) |
| R104 | Din revizuirea G26: un element `null` într-o listă din cerere (`{"lines":[null]}`) nu e tratat de validatorii cu `RuleForEach(...).Must(l => ...)` și pare să dea 500 în loc de 400 (`NET-10`); tiparul e în previzualizările din Vânzări și Achiziții și în validatorul returului. De confirmat printr-un test și de tratat unitar. **Rezolvat la citirea cererii** (`RequiredValues`): orice listă al cărei tip nu admite elemente goale le refuză cu 400 pe element, în toate modulele, fără verificări în validatori; trei comenzi din Mijloace fixe, care citeau lista în constructor, corectate în G30 și G32 | Revizuirea G26 | Făcut (G29, 16.12.2026) |
| R105 | Din revizuirea G26: returul integral al unei linii de NIR cu mai multe loturi și cantități fracționare poate fi refuzat (53318): suma loturilor, rotunjite fiecare la șase zecimale, poate fi cu 0,000001 sub cantitatea liniei (două loturi de 0,4 cu factorul 0,333331 dau 0,266664 față de 0,266665). Exista și înainte de G26. **Hotărât de Aurelian la 16.12.2026: diferența se pune pe ultimul lot al liniei**, la salvarea NIR-ului, numai când loturile acoperă toată cantitatea acceptată; NIR-urile validate rămân cum sunt | Revizuirea G26 | Făcut (G28, 16.12.2026) |
| R106 | Din revizuirea G26: o cantitate uriașă trimisă direct la API poate depăși tipul `decimal` și da 500 în loc de 400 (`NET-10`) în `SaveSupplierReturn` (cantitate × factor, cantitate × preț) și în suma alegerilor din validarea comună a generării (`GenerationValidator`). De limitat în validatori, ca la previzualizări (`PreviewLimits`), eventual împreună cu R104. **Rezolvat** prin aceeași plajă (`PreviewLimits`): alegerile, în validarea comună; cantitatea, prețul, valoarea liniei și totalul, la salvarea returului. Restul salvărilor: R109 | Revizuirea G26 | Făcut (G29, 16.12.2026) |
| R107 | Din revizuirea G27: toleranța tranzacției (`SaveTransactionType`) se validează numai ca interval 0–100, nu și ca număr de zecimale; peste patru, coloana `decimal(9,4)` nu le păstrează, deci valoarea salvată diferă tăcut de cea scrisă. De refuzat în validator (400) | Revizuirea G27 | De făcut |
| R108 | Din revizuirea G27: rotunjiri cu `Math.Round` sau `decimal.Round` pe bani și cantități, în afara `IPrecisionService` și fără marcaj de excepție (`NET-14`), în cod mai vechi: de exemplu `StockReports.cs`, `FxReports.cs`, `CashFlow.cs`, `CostEngine.cs`, și conversia returului la șase zecimale din G26 (`SupplierReturnHandlers.cs`). De inventariat, apoi trecute pe `IPrecisionService` sau marcate cu motiv | Revizuirea G27 | De făcut |
| R109 | Din pasul G29: celelalte salvări de documente cu cantități și prețuri introduse (comenzi, NIR, avize și facturi în Achiziții; oferte, comenzi, avize, facturi, retururi și planuri de facturare în Vânzări; în parte Stocuri și Mijloace fixe) verifică numai semnul, nu și mărimea: o valoare uriașă trimisă direct la API poate depăși tipul `decimal` sau coloana și da 500 în loc de 400 (`NET-10`). De aplicat plaja din `PreviewLimits`, ca la retur (R106), modul cu modul. **Rezolvat în două locuri comune**, nu modul cu modul: mărimea fiecărei zecimale la citirea cererii (`DecimalText`, 400 pe câmp), iar produsele și totalurile care nu încap în tip sau în coloană în pasul tranzacției (400 `CORE_VALUE_TOO_LARGE`, erorile SQL 8115 și 8114); probat în Achiziții, Vânzări, Stocuri și Mijloace fixe | Pasul G29 | Făcut (G31, 16.12.2026) |
| R110 | Din pasul G29: o listă obligatorie lipsă sau `null` în cerere (`{"documentIds":null}`) dă 500 în loc de 400 (`NET-10`) unde validatorul îi citește direct numărul sau elementele: confirmat la `GetGenerationLinesValidator` (`DocumentIds.Count`). De căutat și celelalte locuri (`Must` pe lista întreagă, `Select` în endpoint) și de tratat unitar, ca elementele goale (R104). **Rezolvat la citirea cererii** (`RequiredValues`): listele și obiectele declarate fără `?` sunt cerute, cu 400 pe câmp, în toate modulele; contractul OpenAPI le marca deja obligatorii | Pasul G29 | Făcut (G30, 16.12.2026) |
| R111 | Din pasul G30: `AddInvoicesToConstruction`, `AddStockIssuesToConstruction` și `GenerateAssetIntakesFromInvoices` (Mijloace fixe) își calculează alegerile din linii, dar moștenesc `Picks`, care apare în contract și poate fi trimis de client. Validarea comună a generării ar verifica atunci alegerile trimise, nu liniile folosite de handler (rămâne verificarea din `ConsumeAsync`). **Rezolvat**: alegerile se calculează din linii, prin implementarea explicită a lui `IGenerateFromSources`; `Picks` nu mai e în contract | Pasul G30 | Făcut (G32, 16.12.2026) |
| R112 | Din pasul G33: alte proceduri rotunjesc în SQL produsul cantitate × preț, cu două zecimale fixe, fără modul de rotunjire al firmei și cu produsul scurtat la 11 zecimale înainte de rotunjire: `sales.usp_BillingPlan_Index` (valoarea dinainte și de după indexare, care în plus ia și liniile încă nevalabile), `sales.usp_Fact_Write`, `purch.usp_PurchaseNeed_List`, `purch.usp_Rfq_Save` (fără rotunjirea liniei) și procedurile de inventariere și de preț cu amănuntul din Stocuri (`inv.usp_InventoryCount_*`, `inv.usp_RetailPriceChange_Validate`, `inv.usp_StockMovement_Post`, `inv.usp_StockDocument_Save`). De inventariat care valori au pereche în aplicație sau ajung în contabilitate, apoi mutate pe `IPrecisionService` sau păstrate cu motiv. În aplicație, `InvoiceCalculator.Money` (facturi, planuri de facturare) rotunjește și el fix la doi bani, fără modul firmei; legat de R108 | Pasul G33 | De făcut |
| R113 | Din revizuirea G33: în procedurile `purch.usp_PurchaseRequest_*`, instrucțiunile de după verificarea inițială filtrau antetul numai după `Id`, fără `CompanyId` (`SP-25`). Fără scurgere de date: verificarea inițială oprește altă firmă cu 53017. **Rezolvat** în `_Submit`, `_Decide`, `_SetStatus`, `_Save` și `_RefreshClosed` | Revizuirea G33 | Făcut (G34, 16.12.2026) |
| R114 | Din pasul G34: același tipar ca la R113 (`WHERE Id = @Id;` fără `CompanyId`, după o verificare inițială pe firmă) apare în circa 330 de proceduri din toate modulele, după o căutare în text: Vânzări 89, Mijloace fixe 73, Finanțe 60, Stocuri 50, Achiziții circa 42, Nucleu 17, Integrări 2. Căutarea nu prinde citirile din `core.DocumentLink` și `core.DocumentLineClosure` fără firmă (de exemplu în `purch.usp_PurchaseRequest_SetStatus` și `_RefreshClosed`, unde linia e deja verificată); de inclus și ele. De verificat întâi dacă vreuna nu are verificarea inițială (aceea ar fi defect real), apoi de ales: corectarea tuturor, modul cu modul, sau o excepție aprobată la `SP-25`; și o verificare automată în `check-sql-scripts.ps1` | Pasul G34 | De făcut |
| R70 | `eslint.config.js` ia regulile din `recommendedTypeChecked` prin ultimul element al setului: de legat de numele configurării, nu de poziție | Standarde §7 (T11) | Făcut (G7, 15.12.2026) |
| R71 | `prepare-review.ps1` rulează din nou compilarea și testele pe care le rulează și `eod.ps1` (timpul unui pas cu cod crește cu durata lor) | Standarde §7 (T9) | De făcut |
| R72 | Proba agentului de revizuire, cazurile neprobate: un defect fără model corect alături, `NET-14`, o migrare, un diff mare, o excepție cu motiv slab | Standarde §7 (T10) | De făcut |
| R73 | `core.usp_ItemVariant_Generate` e probată numai prin comandă; ajutorul `Use` din testele Nucleului apelează serviciile fără tranzacție | Standarde §7 (T4b) | Făcut (G15, 16.12.2026: `Use` rulează în tranzacție; procedura are un singur apelant, comanda, care rulează în tranzacția pipeline-ului) |
| R74 | Regulile `SEC` nu au nicio sursă citită în bibliografie (OWASP are numai pagina de SQL injection) | Standarde §7 (T5) | De făcut |
| R75 | Row-Level Security ca a doua plasă și mecanismul de criptare din `SP-20`: de tratat în documentul 06 Securitate | Standarde §7 (T4) | De făcut |

### 1.2 Autentificare și Nucleu

| # | Punct | Sursă | Stare |
| --- | --- | --- | --- |
| R13 | Regenerarea codurilor de rezervă fără dezactivarea 2FA | Revizia ecranelor, AUTH și GEN-02 | Făcut (G13, 16.12.2026; de revăzut de Aurelian: se cer și parola, și codul TOTP) |
| R14 | Recuperarea parolei prin e-mail (link valabil 30 de minute) | Revizia ecranelor, AUTH-05 | De făcut |
| R15 | `SaveUserPermissionOverrides` și `SaveRole`: aria (excepții pe toate firmele și roluri ale instalării modificate de managerul de roluri al unei firme) | Revizia ecranelor, ADM-02 | Făcut (era deja în cod din revizia CFG-09, cu test; constatat și bifat în ADM-02 la 16.12.2026) |
| R16 | Domeniul atribuirii de rol (`DimensionScope`) aplicat în `HttpCurrentContext`; vederea responsabilului de loc din Mijloace fixe restrânsă la locațiile lui | Nucleu §5.4; Mijloace fixe §5.5 | De făcut |
| R17 | `IPartnerExposureProvider` real: soldul din Finanțe și comenzile deschise din Vânzări la limita de credit | Nucleu §5.4 | Făcut (G19, 16.12.2026) |
| R18 | Notificările pentru bunul terților negăsit și pentru confirmarea anuală; consumatorii evenimentelor de inventariere MF | Nucleu §5.4; Mijloace fixe §5.5 | De făcut |
| R19 | Autentificarea Windows (`/account/windows`, `UserExternalLogin`), opțională | Lista pe dependențe, A7; AUTH-01 | De făcut |
| R20 | Consumatorul `CursValutarActualizat` (reevaluarea) | Nucleu §5.4 | Făcut (G20, 16.12.2026) |
| R21 | Șabloanele PDF configurabile pe document (`PrintTemplateId`) | Nucleu §5.4; Vânzări V5.6 | De făcut |
| R76 | Legătura factură → notă de credit (V7.1) nu există în Nucleu; de reconfirmat cu Vânzările înainte de a intra într-un pas | Nucleu §5.4 | De făcut |

### 1.3 Vânzări

| # | Punct | Sursă | Stare |
| --- | --- | --- | --- |
| R22 | Vederile `vw_SalesFact`, `vw_OrderBook`, `vw_OrderLineService`, `vw_CommissionStatement` pentru Raportare și CRM | Vânzări §7 | De făcut |
| R23 | Marja definitivă automat la închiderea lunii în Stocuri | Vânzări §7 | Făcut (G21, 16.12.2026; de revăzut de Aurelian, decizia 7 a sesiunii autonome din 15–16.12.2026: `LunaStocInchisa` se publică la închiderea definitivă a perioadei, `PerioadaContabilaInchisa`; fără modulul Stocuri activ rămâne numai comanda manuală) |
| R24 | Ajustarea manuală a extrasului de comision (`AdjustmentRon`) | Vânzări §7 | De făcut |
| R25 | Linia de bonus în marfă adăugată automat pe comandă | Vânzări §7 | De făcut |
| R26 | Contarea provizionului de rabat (`RebateAccrualEnabled`) | Vânzări §7 | De făcut |
| R27 | Punctul de frontieră și biroul vamal pe declarația e-Transport | Lista pe dependențe §12.6 | De făcut |
| R28 | Regimul TVA pe `FV-MF` (normal, scutit, taxare inversă), mențiunea pe factură; stornarea integrală a unei `FV-MF` după o diferență de preț (D4b) | Mijloace fixe §5.1, §5.5 | De făcut |
| R29 | Testul de volum V7-A12 și măsurarea V2-A16 (300 ms) | Vânzări §7 | De făcut |

### 1.4 Achiziții și Stocuri

| # | Punct | Sursă | Stare |
| --- | --- | --- | --- |
| R30 | NC8 moștenit de la familia de articole; `ItemTradeInfo` pe articol în documentele de achiziție | Achiziții §5, A6 | Făcut (era deja în cod: Nucleu A3, 06.12.2026; constatat la 16.12.2026, planul Achizițiilor adus la zi) |
| R31 | Înlocuitorii aprobatorilor și retrimiterea aprobărilor (`ApprovalReminderHours`); e-mailurile de mulțumire și de anulare; notificarea la termenul de răspuns | Achiziții §5, A2 | Făcut (era deja în cod: înlocuitori, reamintiri, e-mailuri, notificarea termenului; constatat la 16.12.2026, planul Achizițiilor adus la zi) |
| R32 | `NeedDefaultWarehouseScope` în setările de achiziții: cere specificație (A2 §3.6 spune numai „toate”, fără modelul setării: toate/listă de gestiuni). Alegerea liniilor de cost din liste: făcută (G18, 16.12.2026) | Achiziții §5 | De făcut (cere specificație) |
| R33 | Nodurile din Stocuri și Finanțe pe drumul documentului; adâncimea 12 | Achiziții §5, A7 | De făcut |
| R34 | Evenimentele `RetragereValidata` și `LotStareSchimbata` în nota de calitate a furnizorului | Achiziții §5, A7 | Făcut (G17, 16.12.2026) |
| R35 | Marcajul de imobilizare pe linia necesarului; contractul cu furnizorul legat de bunul terților | Mijloace fixe §5.5 | De făcut |
| R36 | S7.6: D406 stocuri (`ISaftSectionProvider`, `PhysicalStock`, ecranul s7-03) | Stocuri §8 | De făcut |
| R37 | S7.7: Intrastat (praguri, declarația lunară, corecții, XML, ecranul s7-04) | Stocuri §8 | De făcut |
| R38 | Intrarea S2 a plusului de obiecte de inventar; `BarcodeCamera` în inventarul stocurilor | Mijloace fixe §5.5 | De făcut |

### 1.5 Finanțe și Mijloace fixe

| # | Punct | Sursă | Stare |
| --- | --- | --- | --- |
| R39 | Registrul inventar: valorile din inventarierile Stocurilor și Mijloacelor fixe și din confirmările de sold, arhivarea PDF | Finanțe 2.14 | De făcut |
| R40 | D406 stocuri la cerere, prin `ISaftStockSource` (cu R36) | Finanțe 2.13 | De făcut |
| R41 | Din Mijloace fixe către C4: `7584` impozabil și scos din baza micro, amortizarea fiscală a bunurilor donate, plafonul de 3‰ al sponsorizării, valorile fiscale în D101 | Mijloace fixe §5.5 | De făcut |
| R42 | Planul de conturi IFRS cerut la activarea regimului `IFRS` (D8 varianta a); șabloanele de note recurente pe clasa 8; încasarea imputărilor | Mijloace fixe §5.5 | De făcut |
| R43 | Antetul complet al XML-ului situațiilor financiare (S1002/S1003/S1005) | Finanțe 2.15 | De făcut |
| R44 | Citirea automată a rapoartelor „P300 ETVA – detaliat” | Finanțe 2.12 | De făcut |
| R45 | Teste fără criteriu acoperit: F3-A1 (proprietate), F5-A2 (concurență), F4-A3 (integrare), F2-A21 | Finanțe §3 | De făcut |
| R46 | Teste de performanță: F3-A14, F4-A11, F5-A13, C4-A9 | Finanțe §3 | De făcut |
| R47 | Teste de collation (`TST-09`) numite pe criterii: F3-A15, F4-A13, F5-A14, A2-A15, A7-A10, C1–C5 | Finanțe 3.5; Achiziții §5 | De făcut |
| R48 | Mijloace fixe: E2E pentru fluxurile cu documente, testele de volum (A9, M6-A5, M3-A9), testul sursei „investiție în curs” | Mijloace fixe §5.1 | De făcut |
| R49 | Scanarea inventarului offline cu service worker (fostul G1): pagina „Scanare” deschisă și fără rețea, eventual și poza atașată offline, trimisă la reconectare. **De decis** (propunerile din 13.12.2026; Claude le aplică în sesiunea autonomă ca propuneri, de revăzut de Aurelian): paginile disponibile offline (propus: numai scanarea); biblioteca (propus: `vite-plugin-pwa`, MIT, sau service worker propriu); scanările la sesiunea expirată (propus: așteaptă reautentificarea aceluiași utilizator); pozele offline sau doar online (dacă offline: micșorate la 1.600 px JPEG, cel mult 50 pe inventar); certificatul site-ului instalat pe telefoanele comisiei (de adăugat în ghidul de instalare) | Mijloace fixe §5.1, E20; M7.2 | De făcut |

## 2. Module întregi

| # | Modul | Starea de azi | Stare |
| --- | --- | --- | --- |
| R50 | 02.13 Raportare și BI: BI1–BI5 | Specificație completă, fără cod | De făcut |
| R51 | 02.12 CRM: CR1–CR5 | Specificație completă, fără cod | De făcut |
| R52 | 02.10 POS (închide Finanțe 2.3, raportul Z) | Numai schiță | De făcut: specificație, apoi cod |
| R53 | 02.06 WMS | Numai schiță | De făcut: specificație, apoi cod |
| R54 | 02.07 TMS | Numai schiță | De făcut: specificație, apoi cod |
| R55 | 02.08 Producție/MRP (închide `NecesarCalculat`, citirile utilajelor) | Numai schiță | De făcut: specificație, apoi cod |
| R56 | 02.09 HR și salarizare (închide Finanțe 2.9 și 2.16, predarea la încetare) | Numai schiță | De făcut: specificație, apoi cod |
| R57 | 02.11 Construcții | Numai schiță | De făcut: specificație, apoi cod |

## 3. Cer ceva din afara depozitului

Nu se pot închide din sesiunea autonomă: procedura `erp-autonomous` oprește lucrul la servere reale, chei, legislație fără sursă oficială citită și fișiere pe care nu le avem.

| # | Punct | Ce lipsește | Sursă |
| --- | --- | --- | --- |
| R58 | Kituri semnate cu cheile de livrare | Cheile de livrare | Vânzări §7 |
| R59 | Validarea cu validatoarele ANAF reale: D406 lunar, D100, D300/D394/D390, UBL 381, situațiile financiare; D101 pe structura 2026 | DUKIntegrator și Java pe un server; structurile publicate de ANAF | Finanțe 4.3–4.5, 2.12; Vânzări §7; Mijloace fixe §5.4 |
| R60 | Schema e-Transport v2, răspunsurile `upload`/`stareMesaj`, punctele deschise din 02.14 §9.2, formatul CSV P300; marcajul art. 2 pct. 9 lit. g) și j) din OUG 41/2022 | Documentația oficială ANAF (portalul nu a răspuns) | Lista pe dependențe §12.6 |
| R61 | Ajustarea TVA dedus la lipsa imputată (D1b) | Textul în vigoare al art. 304–305 din Codul fiscal și al normelor pct. 78–80 | Mijloace fixe §5.1 |
| R62 | Linia automată de garanție SGR pe aviz, factură și bon | Tratarea categoriei `O` în e-Factura (BR-O-11) și contarea, confirmate | Vânzări §7 |
| R63 | Legea 70/2015 (plafoanele de numerar) în forma în vigoare | Sursa oficială | Finanțe 4.1 |
| R64 | Fișiere reale MT940 și CAMT.053; conectarea la API-urile băncilor (PSD2) | Fișiere și acces de la bănci | Finanțe 4.2, 2.10 |
| R65 | Importul XML al nomenclatoarelor INS, altele decât NC8 | Fișierele XML ale INS | Achiziții §5 |
| R66 | Verificarea UIT (`53322`) la marcajul e-Transport pe articol | Marcajul (depinde de R60) | Lista pe dependențe §12.5 |
| R67 | Testul e-Factura cu Schematronul oficial; lista mențiunilor de la art. 319 alin. (20) față de tiparul facturii; OPANAF 1783/2021, OUG 120/2021, Legea contabilității | Artefactele și actele, citite din sursa oficială | Standarde §7 (T7) |
| R68 | Verificarea vizuală a ecranelor M1, M4–M7 și a PDF-urilor | Un om care se uită la ecran | Mijloace fixe §5.1 |
| R69 | E2E pentru installer | VM Windows dedicată | Instrucțiunea de teste |
| R77 | Repunerea refuzului de scriere în folderele de reguli (rândurile comentate din `.claude/settings.json`, DS28) | Aurelian, la sfârșitul sesiunii autonome | Standarde §7 |
| R78 | Încărcarea instrucțiunilor pe domenii în Claude Code numai la fișierele potrivite (punțile cu `paths`): neverificată. Refuzul din permisiuni nu acoperă comenzile din terminal, iar Copilot nu are echivalent | O conversație nouă cu `/memory`, înainte de a deschide vreun fișier; pentru terminal nu există mecanism | Standarde §7 (T8) |
| R79 | Autofactura (tipul 389), de lămurit la specificația Vânzărilor; consolidarea din 11.12.2026 a Codului fiscal, necitită; validatorul DUK pentru D406 | Regula fiscală hotărâtă de Aurelian; sursa oficială (portalul a dat eroare) | Standarde §7 (T7) |
| R80 | Formularea punctului de checklist despre lista „Rămase de făcut” și a pasului 9 din `erp-vertical-slice`, completate la T2; ștergerea `Docs/PLAN_Bune_practici.md` | Confirmarea lui Aurelian | Standarde §7 (T2) |

## 4. Reguli

- Un punct `Făcut` rămâne în tabel cu pasul și data până la sfârșitul sesiunii în care s-a închis, apoi se scoate (rămâne în lista părții lui, tăiat).
- Un punct nou, apărut într-un pas, se adaugă întâi în lista părții, apoi aici.

## 5. Starea după sesiunea autonomă (15–16.12.2026)

Sesiunea a livrat pașii G0–G22 (jurnalul: `.claude/work/PROGRESS.md`, deciziile luate în numele lui Aurelian: `.claude/work/DECISIONS.md`, raportul: `.claude/work/REPORT.md`). Punctele `De făcut` de mai sus rămân deschise din motivele de mai jos; niciunul nu e deschis numai în note.

| De ce rămâne | Puncte |
| --- | --- |
| Cere o decizie a lui Aurelian (regulă, cale sau contract nehotărât) | R90 (întinderea excepției de licență `NET-29`), R93 (400 în OpenAPI ca regulă), R95 (dezactivarea 2FA numai cu parolă și restul), R98 (cele două limite de credit), R100 (`NET-22`: fișier cu fișier sau garanție centrală), R25 (tratamentul fiscal al bonusului în marfă), R49 (scanarea offline), R76 |
| Cere specificație înaintea codului | R24 (ajustarea extrasului de comision), R26 (provizionul de rabat), R32 (`NeedDefaultWarehouseScope`), R22 (coloanele vederilor publicate: se hotărăsc odată cu Raportarea și CRM-ul, R50–R51), R52–R57 (module numai schiță) |
| Pas propriu, mare (o parte de modul sau un flux întreg) | R14 (recuperarea parolei prin e-mail), R16, R18, R19, R21, R28, R33, R35–R44, R50, R51 |
| Teste de volum, performanță sau collation, care cer mediu stabil și timp de rulare | R29, R45–R48, R72 |
| Unelte și standarde, fără efect asupra produsului | R11, R71, R74, R75, R87 (rest), R96 (rest), R97, R99 (rest) |
| Blocat de mediu în această sesiune | R88 și orice verificare E2E: `build/test-e2e.ps1` nu a putut compila în Debug cât timp un `Erp.Host` și un `Erp.Worker` de dezvoltare, pornite în afara sesiunii, țineau fișierele; E2E nu a rulat după pașii G10–G21 |
| De revăzut de Aurelian (propuneri aplicate) | R82, R84, R86, R89, DS28, deciziile 4–7 din `.claude/work/DECISIONS.md` (runda oprită pentru materiale, R13, R94, R23) |
