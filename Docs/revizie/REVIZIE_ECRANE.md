# Revizia ecranelor (BE, FE, SQL)

Lista de lucru pentru analiza, corectarea și îmbunătățirea fiecărui ecran. Generată din rutele frontend-ului ([routes.tsx](../../src/Web/erp-web/src/app/routes.tsx)) și registrul tab-urilor de configurare ([configTabs.tsx](../../src/Web/erp-web/src/config/configTabs.tsx)) la 2026-12-03, plus paginile serverului de identitate ([Erp.Auth/Pages/Account](../../src/Auth/Erp.Auth/Pages/Account/)).

Stare pe coloane: ⬜ neînceput · 🔄 în lucru · ✅ revizuit și verificat · ➖ nu se aplică. Ordinea de lucru: cea din document. Pentru fiecare ecran: analiză → fișa cu lista de corecții și îmbunătățiri în [ecrane/](ecrane/) (link în coloana Note) → implementare și bifare → verificare. La final, punctele rămase nefăcute se reiau pe listele comune: FE — stări de încărcare, eroare și gol, validare, permisiuni, texte i18n cu diacritice; BE — handler, validator, autorizare, tranzacție/outbox, teste; SQL — procedura, indecșii, filtrul pe `CompanyId`, precizia valorilor `decimal`.

| Modul | Ecrane |
|---|---|
| [Autentificare (server de identitate, Razor)](#auth) | 6 |
| [Generale (acasă, cont)](#gen) | 2 |
| [Administrare](#adm) | 3 |
| [Administrare › Configurare (tab-uri)](#cfg) | 27 |
| [Nomenclatoare](#nom) | 5 |
| [Stocuri](#stc) | 41 |
| [Finanțe](#fin) | 46 |
| [Achiziții](#ach) | 43 |
| **Total** | **173** |

<a id="auth"></a>
## AUTH — Autentificare (server de identitate, Razor)

Pagini Razor din `Erp.Auth` (nu sunt rute React), adăugate la 2026-12-03; textele în [AccountText.resx](../../src/Auth/Erp.Auth/AccountText.resx), fluxul comun în [AccountFlow.cs](../../src/Auth/Erp.Auth/Web/AccountFlow.cs). Coloana FE = pagina Razor.

| ID | Ecran | Rută | Pagină | FE | BE | SQL | Note |
|---|---|---|---|---|---|---|---|
| AUTH-01 | Autentificare | `/account/login` | [Login](../../src/Auth/Erp.Auth/Pages/Account/Login.cshtml) | ✅ | ✅ | ✅ | [fișa](ecrane/AUTH.md) |
| AUTH-02 | Cod 2FA la autentificare | `/account/login-2fa` | [LoginWith2fa](../../src/Auth/Erp.Auth/Pages/Account/LoginWith2fa.cshtml) | ✅ | ✅ | ✅ | [fișa](ecrane/AUTH.md) |
| AUTH-03 | Activarea 2FA obligatorie | `/account/2fa` | [TwoFactor](../../src/Auth/Erp.Auth/Pages/Account/TwoFactor.cshtml) | ✅ | ✅ | ➖ | [fișa](ecrane/AUTH.md) |
| AUTH-04 | Schimbarea parolei | `/account/password` | [Password](../../src/Auth/Erp.Auth/Pages/Account/Password.cshtml) | ✅ | ✅ | ✅ | [fișa](ecrane/AUTH.md) |
| AUTH-05 | Am uitat parola | `/account/forgot` | [Forgot](../../src/Auth/Erp.Auth/Pages/Account/Forgot.cshtml) | ✅ | ➖ | ➖ | [fișa](ecrane/AUTH.md) |
| AUTH-06 | Ieșire | `/account/logout` | [Logout](../../src/Auth/Erp.Auth/Pages/Account/Logout.cshtml) | ✅ | ✅ | ✅ | [fișa](ecrane/AUTH.md) |

<a id="gen"></a>
## GEN — Generale (acasă, cont)

| ID | Ecran | Rută | Fișier FE | FE | BE | SQL | Note |
|---|---|---|---|---|---|---|---|
| GEN-01 | Acasă | `/` | [HomePage](../../src/Web/erp-web/src/home/HomePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/GEN-01.md) |
| GEN-02 | Autentificare în doi pași | `/cont/2fa` | [TwoFactorPage](../../src/Web/erp-web/src/account/TwoFactorPage.tsx) | ✅ | ✅ | ➖ | [fișa](ecrane/GEN-02.md) |

<a id="adm"></a>
## ADM — Administrare

| ID | Ecran | Rută | Fișier FE | FE | BE | SQL | Note |
|---|---|---|---|---|---|---|---|
| ADM-01 | Firme și structură | `/admin/firme` | [OrgPage](../../src/Web/erp-web/src/org/OrgPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ADM-01.md) |
| ADM-02 | Utilizatori | `/admin/utilizatori` | [UsersPage](../../src/Web/erp-web/src/users/UsersPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ADM-02.md) |
| ADM-03 | Angajați | `/admin/angajati` | [EmployeesPage](../../src/Web/erp-web/src/employees/EmployeesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ADM-03.md) |

<a id="cfg"></a>
## CFG — Administrare › Configurare (tab-uri)

| ID | Ecran | Rută | Fișier FE | FE | BE | SQL | Note |
|---|---|---|---|---|---|---|---|
| CFG-01 | Serii | `/admin/config/serii` | [SeriesTab](../../src/Web/erp-web/src/config/SeriesTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-01.md) |
| CFG-02 | Licență | `/admin/config/licenta` | [LicenseTab](../../src/Web/erp-web/src/config/LicenseTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-02.md) |
| CFG-03 | Tipuri de adrese | `/admin/config/tipuri-adrese` | [AddressTypesTab](../../src/Web/erp-web/src/config/AddressTypesTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-03.md) |
| CFG-04 | Grupe de parteneri | `/admin/config/grupe-parteneri` | [PartnerGroupsTab](../../src/Web/erp-web/src/config/PartnerGroupsTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-04.md) |
| CFG-05 | Setări | `/admin/config/setari` | [SettingsTab](../../src/Web/erp-web/src/config/SettingsTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-05.md) |
| CFG-06 | Proprietăți | `/admin/config/proprietati` | [PropertiesTab](../../src/Web/erp-web/src/config/PropertiesTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-06.md) |
| CFG-07 | Import | `/admin/config/import` | [ImportTab](../../src/Web/erp-web/src/config/ImportTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-07.md) |
| CFG-08 | Nomenclatoare | `/admin/config/nomenclatoare` | [NomenclaturesTab](../../src/Web/erp-web/src/config/NomenclaturesTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-08.md) |
| CFG-09 | Roluri | `/admin/config/roluri` | [RolesTab](../../src/Web/erp-web/src/roles/RolesTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-09.md) |
| CFG-10 | Cursuri valutare | `/admin/config/cursuri` | [ExchangeRatesTab](../../src/Web/erp-web/src/rates/ExchangeRatesTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-10.md) |
| CFG-11 | Dimensiuni | `/admin/config/dimensiuni` | [DimensionsTab](../../src/Web/erp-web/src/dimensions/DimensionsTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-11.md) |
| CFG-12 | Precizie | `/admin/config/precizie` | [PrecisionTab](../../src/Web/erp-web/src/precision/PrecisionTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-12.md) |
| CFG-13 | Tranzacții | `/admin/config/tranzactii` | [TransactionsTab](../../src/Web/erp-web/src/transactions/TransactionsTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-13.md) |
| CFG-14 | Audit | `/admin/config/audit` | [AuditTab](../../src/Web/erp-web/src/audit/AuditTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-14.md) |
| CFG-15 | Dubluri | `/admin/config/dubluri` | [DuplicatesTab](../../src/Web/erp-web/src/config/DuplicatesTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-15.md) |
| CFG-16 | Atribute variante | `/admin/config/atribute` | [AttributesTab](../../src/Web/erp-web/src/config/AttributesTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-16.md) |
| CFG-17 | Trezorerie | `/admin/config/finante-trezorerie` | [TreasurySettingsTab](../../src/Web/erp-web/src/finance/TreasurySettingsTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-17.md) |
| CFG-18 | Rate de referință BNR | `/admin/config/finante-rate-referinta` | [ReferenceRatesTab](../../src/Web/erp-web/src/finance/ReferenceRatesTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-18.md) |
| CFG-19 | Solduri inițiale | `/admin/config/finante-solduri-initiale` | [OpeningBalancesTab](../../src/Web/erp-web/src/finance/OpeningBalancesTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-19.md) |
| CFG-20 | Valută | `/admin/config/finante-valuta` | [FxSettingsTab](../../src/Web/erp-web/src/finance/FxSettingsTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-20.md) |
| CFG-21 | Stocuri · Generale | `/admin/config/stocuri-generale` | [StockConfigTabs](../../src/Web/erp-web/src/inventory/StockConfigTabs.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-21.md) |
| CFG-22 | Stocuri · Documente | `/admin/config/stocuri-documente` | [StockConfigTabs](../../src/Web/erp-web/src/inventory/StockConfigTabs.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-22.md) |
| CFG-23 | Stocuri · Loturi și serii | `/admin/config/stocuri-loturi` | [StockConfigTabs](../../src/Web/erp-web/src/inventory/StockConfigTabs.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-23.md) |
| CFG-24 | Stocuri · Clienți | `/admin/config/stocuri-clienti` | [StockConfigTabs](../../src/Web/erp-web/src/inventory/StockConfigTabs.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-24.md) |
| CFG-25 | Stocuri · Inventar | `/admin/config/stocuri-inventar` | [StockConfigTabs](../../src/Web/erp-web/src/inventory/StockConfigTabs.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-25.md) |
| CFG-26 | Stocuri · Rapoarte și declarații | `/admin/config/stocuri-rapoarte` | [StockConfigTabs](../../src/Web/erp-web/src/inventory/StockConfigTabs.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-26.md) |
| CFG-27 | Achiziții · Generale | `/admin/config/achizitii-generale` | [PurchaseSettingsTab](../../src/Web/erp-web/src/purchasing/PurchaseSettingsTab.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/CFG-27.md) |

<a id="nom"></a>
## NOM — Nomenclatoare

| ID | Ecran | Rută | Fișier FE | FE | BE | SQL | Note |
|---|---|---|---|---|---|---|---|
| NOM-01 | Parteneri | `/nomenclatoare/parteneri` | [PartnersPage](../../src/Web/erp-web/src/partners/PartnersPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/NOM-01.md) |
| NOM-02 | Coduri NC8 | `/configurare/nomenclatoare/nc8` | [ImportPages](../../src/Web/erp-web/src/purchasing/ImportPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/NOM-02.md) |
| NOM-03 | Import nomenclatoare INS | `/configurare/nomenclatoare/import-ins` | [ImportPages](../../src/Web/erp-web/src/purchasing/ImportPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/NOM-03.md) |
| NOM-04 | Nomenclatoare comerț exterior | `/configurare/nomenclatoare/comert-exterior` | [ImportPages](../../src/Web/erp-web/src/purchasing/ImportPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/NOM-04.md) |
| NOM-05 | Articole | `/nomenclatoare/articole` | [ItemsPage](../../src/Web/erp-web/src/items/ItemsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/NOM-05.md) |

<a id="stc"></a>
## STC — Stocuri

| ID | Ecran | Rută | Fișier FE | FE | BE | SQL | Note |
|---|---|---|---|---|---|---|---|
| STC-01 | Gestiuni | `/stocuri/gestiuni` | [WarehousesPage](../../src/Web/erp-web/src/inventory/WarehousesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-01.md) |
| STC-02 | Depozite | `/stocuri/depozite` | [DepotsPage](../../src/Web/erp-web/src/inventory/DepotsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-02.md) |
| STC-03 | Note de predare | `/stocuri/note-predare` | [StockDocumentsPage](../../src/Web/erp-web/src/inventory/StockDocumentsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-03.md) |
| STC-04 | De primit | `/stocuri/de-primit` | [ReceiptsPage](../../src/Web/erp-web/src/inventory/ReceiptsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-04.md) |
| STC-05 | Încărcări și descărcări | `/stocuri/incarcari-descarcari` | [StockDocumentsPage](../../src/Web/erp-web/src/inventory/StockDocumentsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-05.md) |
| STC-06 | Bonuri de consum | `/stocuri/bonuri-consum` | [StockDocumentsPage](../../src/Web/erp-web/src/inventory/StockDocumentsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-06.md) |
| STC-07 | Custodie | `/stocuri/custodie` | [StockDocumentsPage](../../src/Web/erp-web/src/inventory/StockDocumentsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-07.md) |
| STC-08 | Note de predare produse | `/stocuri/predare-produse` | [StockDocumentsPage](../../src/Web/erp-web/src/inventory/StockDocumentsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-08.md) |
| STC-09 | Registrul de mișcări | `/stocuri/registru` | [MovementsPage](../../src/Web/erp-web/src/inventory/MovementsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-09.md) |
| STC-10 | Loturi | `/stocuri/loturi` | [LotsPage](../../src/Web/erp-web/src/inventory/LotsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-10.md) |
| STC-11 | Alegerea loturilor | `/stocuri/loturi/alegere` | [LotProposalPage](../../src/Web/erp-web/src/inventory/LotProposalPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-11.md) |
| STC-12 | Disponibil | `/stocuri/disponibil` | [AvailabilityPage](../../src/Web/erp-web/src/inventory/AvailabilityPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-12.md) |
| STC-13 | Disponibil proiectat | `/stocuri/disponibil/proiectat` | [ProjectedAvailabilityPage](../../src/Web/erp-web/src/inventory/ProjectedAvailabilityPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-13.md) |
| STC-14 | Rezervări | `/stocuri/rezervari` | [ReservationsPage](../../src/Web/erp-web/src/inventory/ReservationsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-14.md) |
| STC-15 | Preluare rezervări | `/stocuri/rezervari/preluare` | [TakeOverPage](../../src/Web/erp-web/src/inventory/TakeOverPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-15.md) |
| STC-16 | Inventare | `/stocuri/inventar` | [InventoryCountsPage](../../src/Web/erp-web/src/inventory/InventoryCountsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-16.md) |
| STC-17 | Liste de numărare | `/stocuri/inventar/lista` | [CountListPage](../../src/Web/erp-web/src/inventory/CountListPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-17.md) |
| STC-18 | Diferențe de inventar | `/stocuri/inventar/diferente` | [CountDifferencesPage](../../src/Web/erp-web/src/inventory/CountDifferencesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-18.md) |
| STC-19 | Finalizare inventar | `/stocuri/inventar/finalizare` | [CountFinalizePage](../../src/Web/erp-web/src/inventory/CountFinalizePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-19.md) |
| STC-20 | Norme și grupe de confuzie | `/stocuri/inventar/norme` | [CountNormsPage](../../src/Web/erp-web/src/inventory/CountNormsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-20.md) |
| STC-21 | Rapoarte de inventar | `/stocuri/inventar/rapoarte` | [CountReportsPage](../../src/Web/erp-web/src/inventory/CountReportsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-21.md) |
| STC-22 | Cereri în așteptare | `/stocuri/cereri-asteptare` | [WaitingRequestsPage](../../src/Web/erp-web/src/inventory/WaitingRequestsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-22.md) |
| STC-23 | Serii | `/stocuri/serii` | [SerialsPage](../../src/Web/erp-web/src/inventory/SerialsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-23.md) |
| STC-24 | Trasabilitate | `/stocuri/trasabilitate` | [LotTracePage](../../src/Web/erp-web/src/inventory/LotTracePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-24.md) |
| STC-25 | Retrageri | `/stocuri/retrageri` | [RecallsPage](../../src/Web/erp-web/src/inventory/RecallsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-25.md) |
| STC-26 | Schimbări de lot | `/stocuri/schimbari-lot` | [LotChangesPage](../../src/Web/erp-web/src/inventory/LotChangesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-26.md) |
| STC-27 | Expirări | `/stocuri/rapoarte/expirari` | [ExpiriesPage](../../src/Web/erp-web/src/inventory/ExpiriesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-27.md) |
| STC-28 | Balanța de stocuri | `/stocuri/rapoarte/balanta` | [StockBalancePages](../../src/Web/erp-web/src/inventory/StockBalancePages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-28.md) |
| STC-29 | Stocul la o dată | `/stocuri/rapoarte/stoc-la-data` | [StockBalancePages](../../src/Web/erp-web/src/inventory/StockBalancePages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-29.md) |
| STC-30 | Stocul pe interval | `/stocuri/rapoarte/stoc-pe-interval` | [StockBalancePages](../../src/Web/erp-web/src/inventory/StockBalancePages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-30.md) |
| STC-31 | Fișa de magazie | `/stocuri/rapoarte/fisa-magazie` | [StockBalancePages](../../src/Web/erp-web/src/inventory/StockBalancePages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-31.md) |
| STC-32 | Concordanța cu contabilitatea | `/stocuri/rapoarte/concordanta` | [StockAnalysisPages](../../src/Web/erp-web/src/inventory/StockAnalysisPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-32.md) |
| STC-33 | Vechimea stocului | `/stocuri/rapoarte/vechime` | [StockAnalysisPages](../../src/Web/erp-web/src/inventory/StockAnalysisPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-33.md) |
| STC-34 | Stoc sub minim | `/stocuri/rapoarte/sub-minim` | [StockAnalysisPages](../../src/Web/erp-web/src/inventory/StockAnalysisPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-34.md) |
| STC-35 | Rotația stocului | `/stocuri/rapoarte/rotatie` | [StockAnalysisPages](../../src/Web/erp-web/src/inventory/StockAnalysisPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-35.md) |
| STC-36 | Costuri adăugate | `/stocuri/evaluare/costuri-adaugate` | [LandedCostsPage](../../src/Web/erp-web/src/inventory/LandedCostsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-36.md) |
| STC-37 | Modificări de preț | `/stocuri/evaluare/modificari-pret` | [RetailPriceChangesPage](../../src/Web/erp-web/src/inventory/RetailPriceChangesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-37.md) |
| STC-38 | Descărcare amănunt | `/stocuri/evaluare/descarcare-amanunt` | [RetailDischargePage](../../src/Web/erp-web/src/inventory/RetailDischargePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-38.md) |
| STC-39 | Straturi de cost | `/stocuri/evaluare/straturi` | [CostLayersPage](../../src/Web/erp-web/src/inventory/CostLayersPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-39.md) |
| STC-40 | Schimbare metodă | `/stocuri/evaluare/schimbare-metoda` | [ValuationChangePage](../../src/Web/erp-web/src/inventory/ValuationChangePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-40.md) |
| STC-41 | Recalculare cost | `/stocuri/evaluare/recalculare` | [CostRecalcPage](../../src/Web/erp-web/src/inventory/CostRecalcPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/STC-41.md) |

<a id="fin"></a>
## FIN — Finanțe

| ID | Ecran | Rută | Fișier FE | FE | BE | SQL | Note |
|---|---|---|---|---|---|---|---|
| FIN-01 | Conturi de trezorerie | `/finante/trezorerie/conturi` | [TreasuryAccountsPage](../../src/Web/erp-web/src/finance/TreasuryAccountsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-01.md) |
| FIN-02 | Casa | `/finante/trezorerie/casa` | [CashDeskPage](../../src/Web/erp-web/src/finance/CashDeskPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-02.md) |
| FIN-03 | Document de casă | `/finante/trezorerie/casa/document` | [CashDocumentPage](../../src/Web/erp-web/src/finance/CashDocumentPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-03.md) |
| FIN-04 | Registrul de casă | `/finante/trezorerie/registru` | [CashRegisterPage](../../src/Web/erp-web/src/finance/CashRegisterPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-04.md) |
| FIN-05 | Avansuri spre decontare | `/finante/trezorerie/avansuri` | [AdvancesPage](../../src/Web/erp-web/src/finance/AdvancesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-05.md) |
| FIN-06 | Deconturi de cheltuieli | `/finante/trezorerie/deconturi` | [ExpenseReportsPage](../../src/Web/erp-web/src/finance/ExpenseReportsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-06.md) |
| FIN-07 | Extrase bancare | `/finante/banca/extrase` | [BankStatementsPage](../../src/Web/erp-web/src/finance/BankStatementsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-07.md) |
| FIN-08 | Extras de cont | `/finante/banca/extras-de-cont` | [BankReconcilePage](../../src/Web/erp-web/src/finance/BankReconcilePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-08.md) |
| FIN-09 | Ordine de plată | `/finante/banca/ordine-de-plata` | [PaymentOrdersPage](../../src/Web/erp-web/src/finance/PaymentOrdersPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-09.md) |
| FIN-10 | Reguli de potrivire | `/finante/banca/reguli` | [MatchingRulesPage](../../src/Web/erp-web/src/finance/MatchingRulesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-10.md) |
| FIN-11 | Solduri parteneri | `/finante/decontari/solduri` | [PartnerBalancesPage](../../src/Web/erp-web/src/finance/PartnerBalancesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-11.md) |
| FIN-12 | Fișa financiară a partenerului | `/finante/decontari/parteneri/:id` | [PartnerFinancePage](../../src/Web/erp-web/src/finance/PartnerFinancePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-12.md) |
| FIN-13 | Alocare | `/finante/decontari/alocare` | [AllocationPage](../../src/Web/erp-web/src/finance/AllocationPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-13.md) |
| FIN-14 | Scadențar | `/finante/decontari/scadentar` | [DueSchedulePage](../../src/Web/erp-web/src/finance/DueSchedulePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-14.md) |
| FIN-15 | Compensări | `/finante/decontari/compensari` | [CompensationsPage](../../src/Web/erp-web/src/finance/CompensationsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-15.md) |
| FIN-16 | Efecte comerciale | `/finante/decontari/efecte` | [CommercialPapersPage](../../src/Web/erp-web/src/finance/CommercialPapersPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-16.md) |
| FIN-17 | Confirmări de sold | `/finante/decontari/confirmari` | [BalanceConfirmationsPage](../../src/Web/erp-web/src/finance/BalanceConfirmationsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-17.md) |
| FIN-18 | Penalități | `/finante/decontari/penalitati` | [PenaltiesPage](../../src/Web/erp-web/src/finance/PenaltiesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-18.md) |
| FIN-19 | Reevaluare valutară | `/finante/valuta/reevaluare` | [FxRevaluationPage](../../src/Web/erp-web/src/finance/FxRevaluationPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-19.md) |
| FIN-20 | Diferențe de curs | `/finante/valuta/diferente` | [FxDifferencesPage](../../src/Web/erp-web/src/finance/FxDifferencesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-20.md) |
| FIN-21 | Poziția valutară | `/finante/valuta/pozitie` | [FxExposurePage](../../src/Web/erp-web/src/finance/FxExposurePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-21.md) |
| FIN-22 | Note contabile | `/finante/contabilitate/note` | [JournalEntriesPage](../../src/Web/erp-web/src/finance/JournalEntriesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-22.md) |
| FIN-23 | Notă contabilă manuală (nouă) | `/finante/contabilitate/note/noua` | [ManualEntryPage](../../src/Web/erp-web/src/finance/ManualEntryPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-23.md) |
| FIN-24 | Notă contabilă (detaliu/editare) | `/finante/contabilitate/note/:id` | [ManualEntryPage](../../src/Web/erp-web/src/finance/ManualEntryPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-24.md) |
| FIN-25 | De contat | `/finante/contabilitate/de-contat` | [PostingQueuePage](../../src/Web/erp-web/src/finance/PostingQueuePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-25.md) |
| FIN-26 | Modele de contare | `/finante/contabilitate/modele-contare` | [PostingModelsPage](../../src/Web/erp-web/src/finance/PostingModelsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-26.md) |
| FIN-27 | Conturi implicite | `/finante/contabilitate/conturi-implicite` | [DefaultAccountsPage](../../src/Web/erp-web/src/finance/DefaultAccountsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-27.md) |
| FIN-28 | Plan de conturi | `/finante/contabilitate/plan-de-conturi` | [ChartOfAccountsPage](../../src/Web/erp-web/src/finance/ChartOfAccountsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-28.md) |
| FIN-29 | Planuri alternative | `/finante/contabilitate/planuri-alternative` | [AltChartsPage](../../src/Web/erp-web/src/finance/AltChartsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-29.md) |
| FIN-30 | Reguli de mapare | `/finante/contabilitate/reguli-mapare` | [MappingRulesPage](../../src/Web/erp-web/src/finance/MappingRulesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-30.md) |
| FIN-31 | Verificarea mapării | `/finante/contabilitate/verificare-mapare` | [MappingCheckPage](../../src/Web/erp-web/src/finance/MappingCheckPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-31.md) |
| FIN-32 | Perioade contabile | `/finante/contabilitate/perioade` | [AccountingPeriodsPage](../../src/Web/erp-web/src/finance/AccountingPeriodsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-32.md) |
| FIN-33 | Închiderea lunii | `/finante/inchideri/luna` | [MonthClosePage](../../src/Web/erp-web/src/finance/MonthClosePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-33.md) |
| FIN-34 | Concordanțe | `/finante/inchideri/concordante` | [ClosingReportsPages](../../src/Web/erp-web/src/finance/ClosingReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-34.md) |
| FIN-35 | Note de închidere | `/finante/inchideri/note` | [ClosingReportsPages](../../src/Web/erp-web/src/finance/ClosingReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-35.md) |
| FIN-36 | Închiderea anului | `/finante/inchideri/anul` | [YearClosePage](../../src/Web/erp-web/src/finance/YearClosePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-36.md) |
| FIN-37 | Balanță de verificare | `/finante/rapoarte/balanta` | [TrialBalancePage](../../src/Web/erp-web/src/finance/TrialBalancePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-37.md) |
| FIN-38 | Fișa contului | `/finante/rapoarte/fisa-contului` | [AccountLedgerPage](../../src/Web/erp-web/src/finance/AccountLedgerPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-38.md) |
| FIN-39 | Situații financiare | `/finante/rapoarte/situatii-financiare` | [ReportsPages](../../src/Web/erp-web/src/finance/ReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-39.md) |
| FIN-40 | Balanța de grup | `/finante/rapoarte/balanta-de-grup` | [ReportsPages](../../src/Web/erp-web/src/finance/ReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-40.md) |
| FIN-41 | Rapoarte definite | `/finante/rapoarte/rapoarte-definite` | [ReportsPages](../../src/Web/erp-web/src/finance/ReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-41.md) |
| FIN-42 | Calendar declarații | `/finante/declaratii/calendar` | [DeclarationsPages](../../src/Web/erp-web/src/finance/DeclarationsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-42.md) |
| FIN-43 | Decont TVA (D300) | `/finante/declaratii/decont-tva` | [DeclarationsPages](../../src/Web/erp-web/src/finance/DeclarationsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-43.md) |
| FIN-44 | Jurnale de TVA | `/finante/declaratii/jurnale-tva` | [DeclarationsPages](../../src/Web/erp-web/src/finance/DeclarationsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-44.md) |
| FIN-45 | SAF-T (D406) | `/finante/declaratii/saf-t` | [DeclarationsPages](../../src/Web/erp-web/src/finance/DeclarationsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-45.md) |
| FIN-46 | Impozit pe profit | `/finante/declaratii/impozit-profit` | [DeclarationsPages](../../src/Web/erp-web/src/finance/DeclarationsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/FIN-46.md) |

<a id="ach"></a>
## ACH — Achiziții

| ID | Ecran | Rută | Fișier FE | FE | BE | SQL | Note |
|---|---|---|---|---|---|---|---|
| ACH-01 | Comenzi | `/achizitii/comenzi` | [OrdersPage](../../src/Web/erp-web/src/purchasing/OrdersPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-01.md) |
| ACH-02 | Comandă nouă | `/achizitii/comenzi/nou` | [OrderEditPage](../../src/Web/erp-web/src/purchasing/OrderEditPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-02.md) |
| ACH-03 | Comandă (detaliu) | `/achizitii/comenzi/:id` | [OrderPage](../../src/Web/erp-web/src/purchasing/OrderPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-03.md) |
| ACH-04 | Comandă (editare) | `/achizitii/comenzi/:id/editeaza` | [OrderEditPage](../../src/Web/erp-web/src/purchasing/OrderEditPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-04.md) |
| ACH-05 | Trimitere comandă | `/achizitii/comenzi/:id/trimite` | [OrderSendPage](../../src/Web/erp-web/src/purchasing/OrderSendPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-05.md) |
| ACH-06 | Confirmare comandă | `/achizitii/comenzi/:id/confirmare` | [OrderConfirmationPage](../../src/Web/erp-web/src/purchasing/OrderConfirmationPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-06.md) |
| ACH-07 | Revizii comandă | `/achizitii/comenzi/:id/revizii` | [OrderRevisionsPage](../../src/Web/erp-web/src/purchasing/OrderRevisionsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-07.md) |
| ACH-08 | Recepții (NIR) | `/achizitii/receptii` | [ReceiptsPage](../../src/Web/erp-web/src/purchasing/ReceiptsPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-08.md) |
| ACH-09 | Recepție manuală nouă | `/achizitii/receptii/nou` | [ManualDocPages](../../src/Web/erp-web/src/purchasing/ManualDocPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-09.md) |
| ACH-10 | Aviz manual nou | `/achizitii/receptii/avize/nou` | [ManualDocPages](../../src/Web/erp-web/src/purchasing/ManualDocPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-10.md) |
| ACH-11 | Aviz de însoțire (detaliu) | `/achizitii/receptii/avize/:id` | [DeliveryNotePage](../../src/Web/erp-web/src/purchasing/DeliveryNotePage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-11.md) |
| ACH-12 | Recepție (detaliu) | `/achizitii/receptii/:id` | [ReceiptPage](../../src/Web/erp-web/src/purchasing/ReceiptPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-12.md) |
| ACH-13 | Tipărire NIR | `/achizitii/receptii/:id/tipar` | [ReceiptPrintPage](../../src/Web/erp-web/src/purchasing/ReceiptPrintPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-13.md) |
| ACH-14 | Retururi la furnizor | `/achizitii/retururi` | [ReturnPage](../../src/Web/erp-web/src/purchasing/ReturnPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-14.md) |
| ACH-15 | Referate | `/achizitii/referate` | [NeedsPages](../../src/Web/erp-web/src/purchasing/NeedsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-15.md) |
| ACH-16 | Referat (detaliu) | `/achizitii/referate/:id` | [NeedsPages](../../src/Web/erp-web/src/purchasing/NeedsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-16.md) |
| ACH-17 | Necesar de aprovizionare | `/achizitii/necesar` | [NeedsPages](../../src/Web/erp-web/src/purchasing/NeedsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-17.md) |
| ACH-18 | Necesar (detaliu) | `/achizitii/necesar/:id` | [NeedsPages](../../src/Web/erp-web/src/purchasing/NeedsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-18.md) |
| ACH-19 | Cereri de ofertă | `/achizitii/cereri-oferta` | [NeedsPages](../../src/Web/erp-web/src/purchasing/NeedsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-19.md) |
| ACH-20 | Cerere de ofertă (detaliu) | `/achizitii/cereri-oferta/:id` | [NeedsPages](../../src/Web/erp-web/src/purchasing/NeedsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-20.md) |
| ACH-21 | Comparare oferte | `/achizitii/cereri-oferta/:id/comparare` | [NeedsPages](../../src/Web/erp-web/src/purchasing/NeedsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-21.md) |
| ACH-22 | Oferte furnizori | `/achizitii/oferte` | [NeedsPages](../../src/Web/erp-web/src/purchasing/NeedsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-22.md) |
| ACH-23 | Ofertă (detaliu) | `/achizitii/oferte/:id` | [NeedsPages](../../src/Web/erp-web/src/purchasing/NeedsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-23.md) |
| ACH-24 | Reguli de aprobare | `/achizitii/reguli-aprobare` | [NeedsPages](../../src/Web/erp-web/src/purchasing/NeedsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-24.md) |
| ACH-25 | Catalogul rapoartelor | `/achizitii/rapoarte` | [ReportsPages](../../src/Web/erp-web/src/purchasing/ReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-25.md) |
| ACH-26 | Tablou de bord | `/achizitii/rapoarte/tablou` | [ReportsPages](../../src/Web/erp-web/src/purchasing/ReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-26.md) |
| ACH-27 | Performanța furnizorilor | `/achizitii/rapoarte/performanta` | [ReportsPages](../../src/Web/erp-web/src/purchasing/ReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-27.md) |
| ACH-28 | Performanța furnizorului | `/achizitii/rapoarte/performanta/:id` | [ReportsPages](../../src/Web/erp-web/src/purchasing/ReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-28.md) |
| ACH-29 | Evaluări furnizori | `/achizitii/rapoarte/evaluari` | [ReportsPages](../../src/Web/erp-web/src/purchasing/ReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-29.md) |
| ACH-30 | Evaluare furnizor (detaliu) | `/achizitii/rapoarte/evaluari/:id` | [ReportsPages](../../src/Web/erp-web/src/purchasing/ReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-30.md) |
| ACH-31 | Drumul documentului | `/achizitii/rapoarte/drum` | [ReportsPages](../../src/Web/erp-web/src/purchasing/ReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-31.md) |
| ACH-32 | Analiza achizițiilor | `/achizitii/rapoarte/analiza` | [ReportsPages](../../src/Web/erp-web/src/purchasing/ReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-32.md) |
| ACH-33 | Jurnal de excepții | `/achizitii/rapoarte/exceptii` | [ReportsPages](../../src/Web/erp-web/src/purchasing/ReportsPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-33.md) |
| ACH-34 | DVI-uri | `/achizitii/dvi` | [ImportPages](../../src/Web/erp-web/src/purchasing/ImportPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-34.md) |
| ACH-35 | DVI (detaliu) | `/achizitii/dvi/:id` | [ImportPages](../../src/Web/erp-web/src/purchasing/ImportPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-35.md) |
| ACH-36 | Repartizarea costurilor | `/achizitii/repartizari` | [ImportPages](../../src/Web/erp-web/src/purchasing/ImportPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-36.md) |
| ACH-37 | Importuri deschise | `/achizitii/importuri` | [ImportPages](../../src/Web/erp-web/src/purchasing/ImportPages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-37.md) |
| ACH-38 | Retur (detaliu) | `/achizitii/retururi/:id` | [ReturnPage](../../src/Web/erp-web/src/purchasing/ReturnPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-38.md) |
| ACH-39 | Facturi de furnizor | `/achizitii/facturi` | [InvoicePages](../../src/Web/erp-web/src/purchasing/InvoicePages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-39.md) |
| ACH-40 | Inbox e-Factura | `/achizitii/facturi/inbox` | [InvoicePages](../../src/Web/erp-web/src/purchasing/InvoicePages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-40.md) |
| ACH-41 | Factură furnizor (detaliu) | `/achizitii/facturi/:id` | [InvoicePages](../../src/Web/erp-web/src/purchasing/InvoicePages.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-41.md) |
| ACH-42 | Catalog furnizori | `/achizitii/furnizori/catalog` | [CatalogPage](../../src/Web/erp-web/src/purchasing/CatalogPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-42.md) |
| ACH-43 | Prețuri furnizori | `/achizitii/furnizori/preturi` | [PricesPage](../../src/Web/erp-web/src/purchasing/PricesPage.tsx) | ✅ | ✅ | ✅ | [fișa](ecrane/ACH-43.md) |
