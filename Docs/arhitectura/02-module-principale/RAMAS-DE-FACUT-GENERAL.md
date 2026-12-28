# ERP · 02 Module principale · Ce a rămas de făcut, pe dependențe

Document unitar întocmit la cererea lui Aurelian (06.12.2026). Adună într-un singur loc ce a rămas din fiecare modul și îl așază în ordinea în care se poate livra:
întâi ce deblochează alte puncte, apoi ce depinde de ele. Nu înlocuiește listele detaliate; trimite la ele și nu le copiază.

**Surse** (starea fiecărei liste e cea din documentul ei): [Finanțe, RAMAS-DE-FACUT](02-finante-contabilitate/RAMAS-DE-FACUT.md) (24.11.2026, `Fin`),
[Achiziții, PLAN §5](04-achizitii/PLAN-ACHIZITII.md) (03.12.2026, `Ach`), [Vânzări, PLAN §7](03-vanzari/PLAN-VANZARI.md) (06.12.2026, `Vz`),
[Stocuri, PLAN](05-stocuri/PLAN-STOCURI.md) și [README](05-stocuri/README.md) (01.12.2026, `Stc`), [Nucleu](01-nucleu/NUCLEU.md) și notele din celelalte module (`Nuc`).

**Limite ale inventarului.** Lista Finanțelor are 12 zile; ce s-a livrat de atunci (de exemplu C2–C5) trebuie bifat în ea înainte de a planifica din ea.
La Nucleu lista proprie e [PLAN-NUCLEU §5](01-nucleu/PLAN-NUCLEU.md) (din 13.12.2026); până atunci punctele lui erau deduse din notele celorlalte module și din câteva căutări în cod (de exemplu, în `src` există doar
preferințele de notificare, nu `INotificationService`). Nu am rulat teste și nu am citit codul linie cu linie; o stare din cod trebuie confirmată la începutul fiecărui pas.

**Din 15.12.2026** lista unică de urmărire, la zi, este [Rămase generale](../RAMASE-GENERALE.md) (R1–R80); §12 de mai jos rămâne ca istoric al pașilor făcuți până atunci.

## 1. Starea pe module

| Modul | Stare | Ce lipsește, pe scurt |
| --- | --- | --- |
| 02.01 Nucleu | Implementat pentru nevoile modulelor de până acum; nivelul A livrat (06.12.2026) | Pașii N1–N15 din [plan](01-nucleu/PLAN-NUCLEU.md) (13.12.2026): integritatea datelor, retenția, monitorul de integrări, licența în Worker, contractele, domeniul pe dimensiuni, GDPR, profilul, asistentul, cheile API, testele criteriilor |
| 02.02 Finanțe | F1–F5.2b și C1–C5 livrate, cu restanțe | 38 de puncte proprii (ecranele F5.3, concordanțe, declarații, situații financiare), 14 care așteaptă alte module, 10 criterii fără test |
| 02.03 Vânzări | V1–V7.1 livrate | Lista din §7 a planului: retururi (SGR), discounturi pe alte documente, rapoarte amânate, vederile pentru Raportare și CRM |
| 02.04 Achiziții | A0–A7 livrate | Import și costuri (A6), editoarele din A2, restul rapoartelor A7, notificările |
| 02.05 Stocuri | S1–S7.5 livrate | S7.6 (D406 stocuri) și S7.7 (Intrastat), amânate |
| 02.06 WMS · 02.07 TMS · 02.08 Producție/MRP · 02.09 HR · 02.10 POS · 02.11 Construcții | Doar schiță în `MODULE_PRINCIPALE.md`; folderul are un README „de făcut” | Specificație detaliată, apoi implementare |
| 02.12 CRM · 02.13 Raportare și BI | Specificație completă (27.11.2026), cod inexistent | Implementare |
| 02.15 Mijloace fixe | Specificație completă (27.11.2026); implementare în curs după [plan](15-mijloace-fixe/PLAN-MIJLOACE-FIXE.md) (M1 livrat 08.12.2026) | M2–M7 |
| 02.14 Integrări | Specificație completă (08.12.2026, [INTEGRARI-ANAF-BNR.md](14-integrari-anaf-bnr/INTEGRARI-ANAF-BNR.md)), implementată în pașii I1–I7 din [plan](14-integrari-anaf-bnr/PLAN-INTEGRARI.md) | Confirmarea pe documentația oficială ANAF a punctelor din 9.2 și a formatului e-Transport (decizia 19); punctul de frontieră și biroul vamal din Vânzări |

## 2. Graful dependențelor dintre punctele rămase

```
Nivel A  Nucleu: notificări, înlocuitori aprobatori, familii de articole, motor rapoarte, rol „Deblocare an”
            │
            ├──► Nivel B  Restanțele fără dependență externă (Finanțe, Vânzări, Achiziții): se pot face oricând, în paralel
            │
            ├──► Nivel C  Integrări ANAF/BNR (02.14) ──► transmiterea e-Factura, SPV, e-Transport, validatoare XML, P300
            │
            ├──► Nivel D  Mijloace fixe (02.15) ──► D406 active, registrul inventar, amortizarea contată de Finanțe
            │
            └──► Nivel E  Stocuri S7.6 / S7.7 ◄── Nivelurile A (familii, ItemTradeInfo), C (nomenclatoare, e-Transport) și Finanțe C4.5 (generatorul D406)
                              │
Nivel F  Raportare și BI, CRM (specificate; consumă vederile Vânzărilor, Achizițiilor, Stocurilor)
                              │
Nivel G  WMS, POS, TMS, Producție/MRP, HR, Construcții (cer specificație întâi; depind de Stocuri, Vânzări, Achiziții, Integrări)
```

Regula din `MODULE_PRINCIPALE.md` rămâne: un modul depinde numai de nivelurile de sub el. Aici nivelurile A–G descriu ordinea punctelor rămase, nu o schimbă.

## 3. Nivel A · Nucleu (deblochează cele mai multe puncte)

| # | Ce | Deblochează | Sursă |
| --- | --- | --- | --- |
| A1 | `INotificationService` (în aplicație și pe email, din outbox) și consumarea lui în module | `Fin` 2.1 (ziua de casă deschisă, aprobatorii propunerilor, alerta de cash-flow); `Ach` (retrimiterea aprobărilor, emailurile către furnizori, termenul de răspuns la oferte); `Vz` (agentul la preluarea rezervării, alertele); `Stc` (`RezervareNeacoperita`, gestionarul care pleacă) | `Nuc` 4.7; `Fin` 2.1; `Ach` A2 |
| A2 | Înlocuitorii aprobatorilor | `Ach` A2 (aprobări), `Fin` regulile de aprobare a plăților | `Ach` A2 |
| A3 | Familii de articole și `ItemTradeInfo` (țara de origine, NC8 moștenit) | `Ach` A6 (NC8, comerț exterior), `Stc` S7.7 (Intrastat) | `Ach` A6 |
| A4 | Motorul comun de rapoarte: export PDF, vizualizări salvate, trimitere programată (`core.ReportView` există; programarea e de confirmat în cod) | `Ach` A7 (PDF, programat), `Vz` V7-A10, `Fin` 2.7, `Stc` S7 | `Ach` A7; `Vz` V7; `Fin` 2.7 |
| A5 | Rolul „Deblocare an” refuzat utilizatorilor cu alte roluri | `Fin` 1.27 | `Fin` C3 |
| A6 | ~~Coliziunile de nume din OpenAPI (`PostingLine`, `RequestRecount`, `RoleOptionDto`)~~ (făcut) | Curățenia contractului UI, la orice ecran nou | `Ach` Transversal |
| A7 | Autentificarea Windows, opțională ([Nucleu §9](01-nucleu/NUCLEU.md)): pagina Razor `/account/windows` (Negotiate/Kerberos pe IIS), legarea contului de domeniu de utilizator prin `UserExternalLogin`, administrarea legăturii în fișa utilizatorului; contul rămâne cu parolă și 2FA ca alternativă. Se citește întâi 08 §8. Mutată din [PLAN-NUCLEU](01-nucleu/PLAN-NUCLEU.md) (D8, 13.12.2026), fără termen | Clienții cu domeniu Active Directory | `Nuc` §9 |

**Stare (06.12.2026)**: A1 livrat (A1.1 și A1.2, [Nucleu 4.7](01-nucleu/NUCLEU.md)): serviciul, clopoțelul, rezumatul zilnic, notificările Nucleului și ștergerea după 90 de zile. Tipurile de notificare ale modulelor se adaugă în catalog odată cu legarea fiecărui modul (§12.2). A4 livrat (A4.1–A4.3). Urmează A2.

Ordine propusă: A1, apoi A4 (cele mai multe puncte în aval), apoi A2, A3, A5, A6.

## 4. Nivel B · Restanțe fără dependență externă

Pot rula în paralel cu Nivelul A. Fiecare grupă e un pas posibil.

### 4.1 Finanțe (numerele sunt cele din [RAMAS-DE-FACUT](02-finante-contabilitate/RAMAS-DE-FACUT.md))

| Grupă | Puncte | Notă de dependență internă |
| --- | --- | --- |
| Planificare (F5.3) | 1.1, 1.2, 1.3, 1.4 | Backend gata; 1.4 vine odată cu ecranul f5-03 |
| Decontări | 1.5, 1.6, 1.7, 1.8, 1.9 | 1.7 închide criteriul F2-A21 (3.7) |
| Casierie și valută | 1.10, 1.11, 1.12, 1.13 | Independente |
| Contare (C2) | 1.15, 1.16, 1.17, 1.18, 1.19, 1.22, 1.23 | 1.15–1.18 completează adaptoarele de contare; 1.19 și 1.23 sunt ecrane și șabloane |
| Plan de conturi și mapare (C1) | 1.14, 1.20, 1.21 | 1.21 cere și testul de performanță C1-A10 |
| Închideri (C3) | 1.25 (fără stocuri), 1.26, 1.27 (fără A5), 1.28 | 1.26 înaintea 1.27 (soldurile lunare la redeschidere) |
| Declarații (C4) | 1.29, 1.30, 1.31, 1.32, 1.33, 1.34, 1.35 | 1.31 (`TaxFormRowMapping`) înaintea 1.32–1.34; 1.31 include și pasul blocant al închiderii |
| Rapoarte (C5) | 1.24, 1.36, 1.37, 1.38 | 1.36 înaintea 1.37 (rânduri definite) și 1.38 |

### 4.2 Vânzări (lista din [PLAN-VANZARI §7](03-vanzari/PLAN-VANZARI.md))

| Grupă | Puncte | Notă |
| --- | --- | --- |
| Retururi | ~~Ecran RC-MAN; test e2e retur~~ (făcute, 07.12.2026) | Fără dependențe |
| Prețuri | Discounturile pe ofertă, proformă și factură fără sursă; nivel document și prezentarea 3 (V2-A13); documentul MP (V2-A14); măsurarea de 300 ms (V2-A16) | MP leagă prețul cu amănuntul din Stocuri (S3.3) |
| Rapoarte | Rapoartele ABC, clienți inactivi, istoricul prețurilor, promoții, order book, livrat nefacturat; importul țintelor; ajustarea extrasului de comision; comparația cu machetele v7 | Exportul CSV și ecranele nu cer alt modul |
| Amânate din decizii | Linia de bonus în marfă (cere decizia fiscală); provizionul de rabat (cere specificația contării, cu Finanțe) | Decizii, nu cod |

### 4.3 Achiziții

| Grupă | Puncte |
| --- | --- |
| Ecrane de editare | Formularele de creare (referat, `CO-MAN`, `OF-MAN`), editorul regulilor de aprobare, grupul „Necesar și oferte” din a1-06, ecranele DVI, ratele vamale și dosarul de import (A6), graficul istoricului de prețuri |
| Funcții A2 | `CreatePriceListFromQuotation`, transportul ofertei pe `CF-OF`, toleranța la atribuire, instantaneul atribuirii pe fișa comenzii, `CodePurchaseNeedLine` și `ClosePurchaseRequestLine`, PDF-ul cererii de ofertă |
| Funcții A6 și A7 | Importul XML al nomenclatoarelor INS (cere fișierele) |

### 4.4 Stocuri

Fără restanțe independente: S1–S7.5 sunt livrate. Ce rămâne depinde de alte niveluri (§7).

## 5. Nivel C · Integrări ANAF și BNR (02.14)

Specificația e scrisă (08.12.2026, [INTEGRARI-ANAF-BNR.md](14-integrari-anaf-bnr/INTEGRARI-ANAF-BNR.md)), pe sursele ANAF verificate la aceeași dată. Ea acoperă cerințele de mai jos, venite din celelalte module:

| Cerință | Puncte care o așteaptă |
| --- | --- |
| ~~Transmiterea e-Factura în SPV și starea ei~~ (făcut: Intg I2) | `Vz` V5.3 |
| ~~e-Factura primită din SPV~~ (făcut: Intg I3) | `Ach` A5 (inbox din SPV, acum încărcare manuală) |
| ~~Validarea XML-ului cu DUKIntegrator, PDF cu XML atașat~~ (făcut: Intg I4) | `Fin` 2.12 (51953), 2.15 (situațiile financiare); `Vz` validarea UBL 381; criteriile C4-A6, C5-A6 |
| ~~Facturile din e-Factura care explică diferențele P300~~ (făcut: Intg I5; P300 rămâne încărcat de contabil, ANAF nu are API) | `Fin` 2.12 (C4.3) |
| ~~e-Transport (UIT)~~ (făcut: Intg I6; `Ach` A4.3 `53322` rămâne la Achiziții) | `Ach` A4.3 (`53322`); `Vz` V4 §3.7 (datele sunt în Vânzări, declararea la ANAF e a Integrărilor) |
| Nomenclatoare și verificări oficiale (XSD-uri în vigoare, praguri RO e-TVA) | `Fin` 4.3 |

Ordinea în interiorul modulului: specificația (cu verificarea surselor ANAF în vigoare, conform AGENTS.md) → e-Factura emisă și primită → validatoarele → P300 → e-Transport.

## 6. Nivel D · Mijloace fixe (02.15, specificație completă M1–M7)

Depinde de Nucleu și Finanțe, care sunt gata. Deblochează `Fin` 2.13 (D406 active, `ISaftAssetsSource`) și 2.14 (registrul inventar), plus contarea amortizării (C2).
Ordinea e cea din specificație: M1 configurare → M2 registru și intrări → M3 amortizare → M4 operații → M5 ieșiri → M6 obiecte de inventar → M7 inventariere și rapoarte.
Recepția din Achiziții (NIR) și inventarele din Stocuri sunt puncte de legătură de verificat la M2 și M7.

## 7. Nivel E · Restanțe care leagă mai multe module

| Punct | Așteaptă | Observație |
| --- | --- | --- |
| `Stc` S7.7 Intrastat | A3 (familii, `ItemTradeInfo`), Nivel C (nomenclatoare), valorile facturate din Vânzări și Achiziții | Motivul din plan („Vânzări și Achiziții neimplementate”) nu mai e valabil: ambele sunt livrate. Planul trebuie actualizat |
| `Stc` S7.6 D406 stocuri | `Fin` 1.33 / C4.5 (generatorul D406 în flux, contractul `ISaftSectionProvider`, secțiunea `PhysicalStock`) | Verificare pe schema ANAF în vigoare |
| `Fin` 1.25 (concordanța stocurilor), 2.14 (inventar) | Stocuri (`ISubledgerBalanceProvider` există) | Concordanța Stocuri-Finanțe e deja în S7.2; de legat în închiderea lunii |
| `Vz` marja definitivă automat | Evenimentul de închidere a lunii din Stocuri | Acum comandă manuală; evenimentul trebuie definit în Stocuri |
| `Ach` A7 loturi respinse și retrageri | Consumarea evenimentelor S4 (`RetragereValidata`, `LotStareSchimbata`) | Ambele părți sunt livrate; lipsește consumatorul |
| `Ach` A7 noduri Stocuri și Finanțe pe drumul documentului | Legături de document din Stocuri și Finanțe | |
| `Fin` 2.4, 2.5, 2.6 | Plata prin angajat (facturi furnizor, livrate), factura de penalități, rolul „Agent de vânzări” (Vânzări, livrate) | Făcute 07.12.2026 (P2.4–P2.6) |
| `Vz` vederile `vw_*` | Raportare (Nivel F) și CRM | Se fac odată cu consumatorul lor, ca să nu rămână neverificate |
| `Ach` A2 `NecesarCalculat` | Producție/MRP (Nivel G) | Până atunci rămâne `RecordMrpRun` |
| `Fin` 2.3 raportul Z, criteriul F1-A14 | POS (Nivel G) | |
| `Fin` 2.9 sumele planificate de salarii; 2.16 numărul mediu de salariați din F30 | HR (Nivel G) | |
| `Fin` 2.10 API-urile băncilor | Integrare ulterioară | Nu are specificație |

## 8. Nivel F · Raportare și BI, CRM

- **Raportare și BI (02.13)**: BI1–BI3 sunt în faza 1, BI4–BI5 cresc cu modulele. Prima dată se consumă vederile existente: `purch.vw_PurchaseFact` (Achiziții) și faptul de vânzare (Vânzări); `Vz` cere vederile `vw_SalesFact`, `vw_OrderBook`, `vw_OrderLineService`, `vw_CommissionStatement`. Se aliniază cu A4 (motorul de rapoarte) ca să nu existe două motoare.
- **CRM (02.12)**: CR1–CR5. Consumă `vw_*` din Vânzări și publică `OportunitateCastigata` către Vânzări. Depinde de A1 (notificări) pentru activități și termene.

## 9. Nivel G · Module fără specificație (în ordinea dependențelor)

| Ordine | Modul | Depinde de | Puncte deja pregătite în alte module |
| --- | --- | --- | --- |
| 1 | 02.10 POS | Vânzări, Stocuri | Consumatorul `BonuriPOSSincronizate` (S2.4), `ICashDocumentWriter` și raportul Z (`Fin` 2.3) |
| 2 | 02.06 WMS | Stocuri | API-ul de numărare pentru terminale (S6.4), carantina prin zonă (S4) |
| 3 | 02.07 TMS | Vânzări, Stocuri, Integrări (e-Transport) | Datele și regula „cere UIT” (V4) |
| 4 | 02.08 Producție/MRP | Stocuri | `ConsumMateriale`, `PredareProduseFinite`, `NecesarCalculat` către Achiziții |
| 5 | 02.09 HR | Nucleu, Finanțe | Sumele planificate de salarii și taxe (`Fin` 2.9), salariații din F30 (`Fin` 2.16), D112 prin Integrări |
| 6 | 02.11 Construcții | Finanțe, Stocuri, Achiziții | Dimensiunea „șantier”, bugetul vs realizat |

Fiecare începe cu o specificație în folderul lui (skill-ul `erp-module-spec`), validată de Aurelian înainte de cod. Ordinea de mai sus urmărește ce reduce restanțele: POS închide `Fin` 2.3 / F1-A14; Producția închide `Ach` A2; HR închide `Fin` 2.9.

## 10. Transversal (fără modul)

| Ce | Sursă |
| --- | --- |
| Testele de collation (`TST-09`): F3-A15, F4-A13, F5-A14, A2-A15, A7-A10, plus cele din C1–C5; acum rulează pe serverul de dezvoltare | `Fin` 3.5; `Ach` |
| Testele de performanță: F3-A14, F4-A11, F5-A13, C4-A9, C1-A10, V7-A12, V2-A16 (timp) | `Fin` 3.2–3.4, 3.10; `Vz` |
| Test de proprietate F3-A1; concurență F5-A2; integrare F4-A3 | `Fin` 3.1, 3.9, 3.6 |
| Verificări externe: Legea 70/2015 (plafoane de numerar), fișiere reale MT940/CAMT.053, XSD-urile ANAF în vigoare (inclusiv situațiile financiare) și pragurile RO e-TVA | `Fin` 4.1–4.4 |
| Validarea XML-ului UBL 381 și a celorlalte cu validatorul ANAF actual | `Vz` V6; `Fin` 4.3 |
| Kituri semnate cu cheile de livrare (cele de acum sunt de test) | `Vz` Livrare |
| Documentația: bifarea listei Finanțelor după C1–C5; actualizarea S7.7 | §7 |

## 11. Ordinea recomandată

1. **Nucleu A1** (notificări) și **A4** (motorul de rapoarte): deblochează cele mai multe puncte, în patru module.
2. În paralel, **Nivel B** pe module, începând cu ce închide criterii de acceptare (`Fin` 1.7 → F2-A21; `Fin` 1.31–1.34, declarațiile).
3. **Specificația Integrărilor** (Nivel C), apoi implementarea: e-Factura emisă și primită ține trei module.
4. **Mijloace fixe** (Nivel D).
5. **Stocuri S7.7 și S7.6** (Nivel E), după A3, Nivel C și generatorul D406.
6. **Raportare și BI**, apoi **CRM** (Nivel F).
7. **POS, WMS, TMS, Producție, HR, Construcții** (Nivel G), cu specificație întâi.
8. Testele de collation și de performanță, ca pas comun la sfârșitul fiecărui nivel, nu la sfârșitul proiectului.

## 12. Lista de urmărire, în ordinea de lucru

Un punct se bifează (`[x]`) când e livrat, cu data și pasul în care s-a făcut, în dreapta lui. Ordinea urmează §11: întâi Nucleul, apoi restanțele fără dependențe,
apoi modulele care așteaptă altele. Codurile `Fin`, `Ach`, `Vz`, `Stc` trimit la listele din modulele lor, unde sunt detaliile. Punctele livrate în module se taie și acolo.
Lista Finanțelor datează din 24.11.2026: înainte de a lucra dintr-un punct `Fin`, verifică în cod dacă nu s-a livrat între timp.

### 12.1 Nivel A · Nucleu

- [x] A1.1 Notificări: tabela, `INotificationService`, API, clopoțelul din antet (06.12.2026)
- [x] A1.2 Notificări: rezumatul zilnic pe email (06.12.2026)
- [x] A1.2 Notificări: notificările proprii Nucleului (licență, outbox eșuat, cont blocat, acces extern, import terminat) (06.12.2026)
- [x] A1.2 Notificări: ștergerea celor citite după 90 de zile (06.12.2026)
- [x] A1.3 Notificări: tipurile de notificare ale modulelor se adaugă în catalog la fiecare legare din §12.2 (catalogul rămâne în `NotificationTypes`). Livrat (06.12.2026): Finanțe (contare eșuată, alertă cash-flow, zi de casă lăsată deschisă), Vânzări (preluare rezervare, comandă acoperită, rezervare care expiră/neacoperită), Stocuri (gestionar care pleacă, job zilnic 00:10), Achiziții (răspuns RFQ întârziat către cumpărător). Rămas: notificările aprobatorilor propunerii de plată (reamintire 24 h, rezervă ADMIN), amânate
- [x] A4 Motorul comun de rapoarte: export PDF (A4.2, 06.12.2026: `ReportTable` + `IReportExporter` în `Core.Contracts`, Excel/CSV/PDF cu antetul firmei; legat în rapoartele Achizițiilor A7; rămâne mutarea exporturilor Excel proprii ale celorlalte module pe motor, o dată cu `Vz` V7; `Fin` 2.7 făcut 07.12.2026)
- [x] A4 Motorul comun de rapoarte: vizualizări salvate (A4.1, 06.12.2026: `core.ReportView`, `/core/report-views`, partajare pe rol, o implicită pe raport; UI: componenta `SavedViews` din `src/reports`, legată deocamdată în Analiza achizițiilor (`purch.Spend`); rămâne legarea ei în celelalte ecrane de rapoarte, pe măsură ce ecranul își definește starea serializabilă)
- [x] A4 Motorul comun de rapoarte: trimitere programată (A4.3, 06.12.2026: `core.ReportSchedule`, bifa de activare `IsActive`, job în Worker la 15 minute, raportul rulat cu drepturile fiecărui destinatar, fișier atașat prin outbox; UI în `SavedViews` › Programare; surse programabile deocamdată: rapoartele A7 din Achiziții `purch.*`; celelalte module își înregistrează `IReportSource` o dată cu migrarea exporturilor lor)
- [x] A2 Înlocuitorii aprobatorilor (06.12.2026: `core.ApproverSubstitute`, funcția `core.fn_ActingUsers`, aprobările de referate/comenzi din Achiziții și deciziile propunerilor de plată din Finanțe pe identitatea înlocuită, `OnBehalfOfUserId`; UI: tabul „Înlocuitori” din fișa utilizatorului; notificarea aprobatorilor și a înlocuitorilor la trimitere și la trecerea pe nivelul următor (`Purch.ApprovalPending`); consumatorul `UtilizatorDezactivat` din Achiziții)
- [x] A3 Familii de articole și `ItemTradeInfo` (06.12.2026): modelul NUCLEU 3.3.1 complet. Migrările `2026.12.154` (familie, NC8 moștenit, țara de origine) și `2026.12.155` (liste de valori cu grupe și închidere tranzitivă, definiții de atribute, axe pe sloturi 1-3, atribute de identitate, valori permise, niveluri de stoc, valori implicite, paleta grupei de articole, variante pe sloturi cu `Uid` și SKU unic, blocare după prima utilizare; conversia variantelor vechi în familii `MIGRATn`). Proceduri `usp_ValueList*`, `usp_ItemAttributeDefinition_*`, `usp_ItemFamily_*`, `usp_ItemModel_*`, `usp_ItemVariant_{List,Generate,Ensure,Save,MarkUsed}`, `usp_ItemGroupPalette_*`; serviciul `IItemVariantService` (`EnsureAsync`, `MarkUsedAsync`) pentru celelalte module. UI: Configurare › Liste de valori și Atribute, ecranul „Familii de articole” (axe, atribute, șabloane, niveluri de stoc, valori implicite), tab-ul „Variante” al articolului (model + variante), componenta `VariantGrid` pentru documente
- [x] A5 Rolul „Deblocare an” refuzat utilizatorilor cu alte roluri (06.12.2026; `Fin` 1.27): `core.Role.IsExclusive` (migrarea `2026.12.156`), marcat de seed-ul Finanțelor pe `DEBLOCARE_AN`; `usp_UserRoleAssignment_Save` refuză orice combinație cu alt rol (eroarea 50087, `CORE_ROLE_EXCLUSIVE`)
- [x] A6 Coliziunile de nume din OpenAPI (06.12.2026): `PostingLine` (Stocuri) → `CostedPostingLine`, `RequestRecount` (Achiziții) → `RequestReceiptRecount`, `RoleOptionDto` (Finanțe) → `ApprovalRoleOptionDto`; testul de arhitectură `Requests_and_dtos_have_unique_names_across_modules...` împiedică repetarea (comenzi/interogări și tipuri `*Dto` cu nume unic între module); `schema.d.ts` regenerat
- [ ] A7 Autentificarea Windows (`/account/windows`, `UserExternalLogin`), opțională (Nucleu §9; din PLAN-NUCLEU D8, 13.12.2026)

### 12.2 Legarea notificărilor în module (A1 livrat; fiecare punct adaugă și tipul în catalog)

- [x] `Fin` 2.1 Notificări (06.12.2026): ziua de casă deschisă, alerta de cash-flow și contarea eșuată erau legate; acum aprobatorii și înlocuitorii propunerilor de plată sunt anunțați la trimitere și la fiecare nivel (`ProposalApprovalNotifier`, `fin.usp_PaymentProposal_Recipients`), cu reamintire după 24 de ore o singură dată pe nivel și trimitere (`ProposalReminderJob`, din oră în oră, `RemindPaymentProposalApprovers`), iar Administratorul primește alerta când nu mai are cine să aprobe nivelul (rol gol, doar autorul sau utilizatori dezactivați); tipurile `Fin.PaymentProposalPending` și `Fin.PaymentProposalNoApprover` în catalog
- [x] `Ach` Retrimiterea (reamintirea) aprobărilor (06.12.2026): jobul orar `ApprovalReminderJob` trimite `RemindPurchaseApprovals`; un referat sau o comandă nedecise după `ApprovalReminderHours` își reamintesc aprobatorilor și înlocuitorilor o singură dată pe nivel și trimitere, iar după de trei ori mai mult, fără înlocuitor, notificarea merge și la Șeful achizițiilor (sau Administratorului); `purch.usp_PurchaseApproval_Waiting`
- [x] `Ach` Emailurile de mulțumire și de anulare către furnizori (06.12.2026): `SaveRfqAward(ThankRejectedSuppliers)` trimite la prima atribuire mulțumirea către furnizorii cu oferta respinsă, iar `CancelRfq(NotifySuppliers)` trimite anularea furnizorilor invitați care nu au refuzat (numai pentru o cerere deja trimisă); ambele opționale (bife în ecran), prin outbox, în limba furnizorului (`RfqSupplierMails`). Emailul de anulare al comenzii exista deja (A3.2); notificarea achizitorului la termenul de răspuns era legată (`Purch.RfqResponseOverdue`)
- [x] `Vz` Agentul notificat la preluarea unei rezervări; alerte (verificat 06.12.2026: `NotifyOrderAgent` e legat în Worker pentru `RezervarePreluata`, `RezervareAlocata`, `RezervareNeacoperita` și `RezervariAproapeDeExpirare`, tipurile sunt în catalog)
- [x] `Stc` `RezervareNeacoperita` și gestionarul care pleacă, către notificări (verificat 06.12.2026: `NotifyOrderAgent` pentru rezervarea rămasă fără marfă; `NotifyLeavingKeepers` + `KeeperLeavingJob` pentru gestionarul care pleacă, către rolul `CONTABIL_STOCURI`)
- [x] Finanțe: `ContareEsuata` către Contabilul șef (`NotifyPostingFailed`, existent) și termenele fiscale (06.12.2026): `NotifyTaxDeadlines` + `TaxDeadlineJob` (zilnic 07:20) anunță Contabilul șef cu cel mult 5 zile lucrătoare înainte de termen (fără sâmbete, duminici și sărbători legale) și o dată după termen, pentru declarațiile nedepuse; tipul `Fin.TaxDeadline`. Serviciul de notificări are acum `NotifyRoleOrFallbackAsync` / `NotifyRoleIdOrFallbackAsync`: rezerva (Administratorul) se folosește numai când rolul nu are utilizatori activi, nu și când notificările lui au fost deja create (corectat în Finanțe și Achiziții)

### 12.3 Nivel B · Finanțe (fără dependențe externe)

Planificare (F5.3)
- [x] `Fin` 1.1 Ecranele Planificării: f5-01, f5-02, f5-03, f5-04 (06.12.2026: prognoza cu grafic SVG, tabel pe categorii, scenariu prudent, alertă din pragul din `CashFlowAlertRule` și instantaneu manual; sumele planificate cu formular și recurență; rămân exportul Excel, lista instantaneelor și „vs realizat” — vezi 1.4)
- [x] `Fin` 1.2 Tab-urile Configurare › Finanțe: cf-09, cf-10, cf-11 și setările `Fin.Forecast.*` (06.12.2026: tab-ul Planificare are acum regulile de aprobare, intervalele de întârziere, categoriile (doar citire; nomenclatorul nu are încă endpoint de salvare), alertele de cash-flow și setările `CollectionMode`, `MinSampleInvoices`, `HistoryMonths`, `AutoSnapshot`, prin `GET/PUT /api/finance/cash-flow/settings`)
- [x] `Fin` 1.3 Categoria de cash-flow pe tipul de operațiune de casă și bancă (06.12.2026: `CashFlowCategoryId` în `OperationTypeDto`/`SaveOperationType` și `fin.usp_TreasuryOperationType_Save` — categoria trebuie să existe, să fie activă și să se potrivească sensului; selectorul în Configurare › Trezorerie › Tipuri de operațiuni)
- [x] `Fin` 1.4 Prognoză vs realizat: abaterile până la client, furnizor și document (06.12.2026: vederea „Prognoză vs realizat” în ecranul Prognoză cash-flow, cu lista instantaneelor; clic pe o abatere deschide documentele reale ale celulei, grupate pe parteneri, cu link la documentul de casă sau la contul bancar al liniei de extras; `GetCashFlowActualDocuments`, `fin.usp_CashFlow_ActualDocuments`)

Decontări
- [x] `Fin` 1.5 Scadențar: calendar, export Excel, „Trimite în propunere de plată” (06.12.2026: vederea Calendar (luni–duminică, net și număr pe zi); `ExportDueSchedule` → `GET /due-schedule/export` cu partidele scadente și restantele; `BuildPaymentProposal.OpenItemIds` pentru propunerea din partidele alese, cu navigare la propunere)
- [x] `Fin` 1.6 Alocare: propuneri pe combinații de facturi (cel mult 5) (06.12.2026: butonul „Propune combinații” în ecranul Alocare; `proposeCombinations` pe subunități întregi, cea mai scurtă combinație exactă, aceeași monedă, fără litigii, o factură într-o singură propunere)
- [x] `Fin` 1.7 Potrivirea liniilor de extras pe facturi și validarea automată (`AutoValidateLevel = 2`; F2-A21) (06.12.2026: pasul 4 în `fin.usp_BankMatching_Run` — încasarea unui client identificat, factura cu restul egal cu suma și numărul în detalii sau singura factură eligibilă, `OI:<id>` pe partea `INC-CLIENT`; `BankMatchingEngine` validează sursa Factură numai la nivelul 2; alegerea facturii pe părțile liniei în Extras de cont, care păstrează acum și `settlementRef`; testul de integrare F2-A21 scris, **neexecutat** — fără Docker)
- [x] `Fin` 1.8 Potrivirea încasării unui efect comercial din extras; borderoul de depunere (07.12.2026: pasul 3a în `fin.usp_BankMatching_Run` — efect primit, partener emitent, sumă și monedă identice, scadență ajunsă, unic în ambele sensuri; partea `BANK-INCASARE-EFECT` cu `EF:<id>`, explicată dar nevalidată automat; `usp_BankStatementLine_Validate` face efectul Încasat, `_Unvalidate` îl readuce la starea dinainte; borderou PDF `GET /commercial-papers/{id}/deposit-slip` și buton în fișa efectului; test de integrare 02.02-F2-3a trecut în Docker)
- [x] `Fin` 1.9 Compensări: modificarea liniilor ciornei din ecran (07.12.2026: ciorna se modifică din fișă — suma fiecărei linii (pozitivă, cel mult restul partidei, semnul liniei se păstrează), eliminarea unei linii, salvare prin `SaveCompensation` cu versiunea; validarea e blocată cât timp există modificări nesalvate; test de integrare pe modificare, depășire de rest și versiune veche)

Casierie și valută
- [x] `Fin` 1.10 `Fin.Fx.RealizeOnTreasuryOutflow` (07.12.2026: `fin.usp_FxOutflow_Record` / `_Reverse`; iesirea din cont în valută se evaluează la valoarea medie ponderată a soldului dinaintea liniei, diferența (`Source = 3`, 765/665) intră în valoarea contabilă a contului prin `usp_TreasuryFx_Values`; comutator în Configurare › Multivalută; test de integrare 02.02-F4-3.4)
- [x] `Fin` 1.11 `Fin.Advance.SettlementWorkingDays` din ecran (07.12.2026: câmp „Termenul de decontare a avansului” în Configurare › Finanțe › Banca (1–30 zile lucrătoare, implicit 3), salvat prin `SaveFinanceSettings`; `CreateCashAdvance` îl citește la fiecare avans nou; avansurile deja create își păstrează termenul; test de integrare 02.02-F1-3.5)
- [x] `Fin` 1.12 Separarea sarcinilor la aprobarea decontului, configurabilă (07.12.2026: setarea `Fin.ExpenseReport.SeparateDuties` (implicit activă) în Configurare › Finanțe › Banca; la aprobare, handler-ul o transmite procedurii `usp_ExpenseReport_Transition` (51019 numai cât e activă); test de integrare 02.02-F1-3.4: oprită, autorul își aprobă decontul, pornită la loc, e refuzat)
- [x] `Fin` 1.13 PDF-ul și tipărirea registrului de casă (07.12.2026: `PrintCashRegister` + `CashRegisterPrinter` (QuestPDF, format OMFP 2634/2015: pe zi sold precedent, documente în ordinea validării cu soldul după fiecare, totaluri, pagini la zilele închise, semnătură casier), `GET /api/finance/cash-register/pdf`, buton „Tipărește registrul lunii” în ecran; aceleași drepturi și limită de 62 de zile ca ecranul; test de integrare 02.02-F1-4.2)

Contare (C2) și plan de conturi (C1)
- [x] `Fin` 1.14 Importul regulilor de mapare din Excel (07.12.2026: `ImportMappingRulesFromExcel` + șablon, verificare/confirmare în ecranul Reguli de mapare, test de integrare trecut)
- [x] `Fin` 1.15 Contarea reevaluării valutare (liniile `FxRevaluationLine`) (07.12.2026: adaptoare `FxRevaluation` / `FxRevaluationReversal`, partener pe totaluri, test de integrare trecut)
- [x] `Fin` 1.16 Contarea efectelor comerciale și a stornărilor de trezorerie (07.12.2026: adaptoarele `CommercialPaper` și `TreasuryReversal`, model `EfectComercialModificat`, test de integrare trecut)
- [x] `Fin` 1.17 Diferențele de curs fără partener (07.12.2026: contrapartida în eveniment, variantă „Fără partener” în model, test de integrare trecut)
- [x] `Fin` 1.18 Liniile de decont plătite pe o factură de furnizor (401 / 542) (07.12.2026: linia `SupplierPaid`, furnizorul din partida facturii, test de integrare trecut)
- [x] `Fin` 1.19 Notele recurente cu sume calculate dintr-un sold (07.12.2026: linii „fracție din soldul unui cont”, ecranul Note recurente, test de integrare trecut)
- [x] `Fin` 1.20 Asistentul „Împarte contul” (C1-A4) (07.12.2026: `SplitAccount` + panou în Plan de conturi, nota de reclasificare ca ciornă, contul vechi postabil până la data analiticelor, test de integrare C1-A4 trecut)
- [x] `Fin` 1.21 Recalcularea mapării ca job de fundal, vederea indexată, testul C1-A10 (07.12.2026: coada `fin.AltMappingRequest` și jobul `AltMappingRecalculationJob`, o lună pe tranzacție; vederea indexată `fin.v_AltAccountMonth` citită de balanța alternativă; secțiunea de recalculare în Verificarea mapării; teste de integrare C1-A8 și C1-A10 trecute)
- [x] `Fin` 1.22 Machetele c2-01, c2-02, c2-04: registrul jurnal, tab-uri, partenerul pe linia notei manuale
- [x] `Fin` 1.23 Machetele c2-03, c2-05: variante, versiuni ale modelului, conturi pe grupe și gestiuni, export

Închideri (C3)
- [x] `Fin` 1.24 Machetele c5-01, c5-02: exporturile balanței și fișei, cartea mare, balanța în valută
- [x] `Fin` 1.25 Concordanțele rămase: bănci, avansuri `542`, TVA neexigibilă `4428`, pașii `BANK_STATEMENTS` și `FX_REVALUATION`, închiderea operativă automată
- [x] `Fin` 1.26 Soldurile lunare materializate la închidere și ștergerea la redeschidere
- [x] `Fin` 1.27 „Repartizarea profitului” cu hotărârea AGA; impozitul pe profit contat înainte de închiderea lui decembrie
- [x] `Fin` 1.28 Machetele c3-02…c3-05: pașii proprii ai clientului, linkuri, raport PDF, importul balanței de deschidere

Declarații (C4), în ordinea dependențelor
- [x] `Fin` 1.31 `TaxFormRowMapping` versionat; D300: regularizări, prorata, rambursare; comparația cu nota de regularizare TVA
- [x] `Fin` 1.29 Registrul de TVA pentru deconturile de cheltuieli, cota de deducere limitată, statusul e-Factura pe rând
- [x] `Fin` 1.30 Evenimentele `ObligatieFiscalaCreata`, `DeclaratieDeVerificat`, `DeclaratieGenerata`; închiderea obligației la plată; declarații rectificative
- [x] `Fin` 1.32 D394 (serii, persoane fizice, bonuri, regimuri speciale, anulate) și D390 (corecții)
- [x] `Fin` 1.33 D406: `Payments`, articolele facturilor, job Hangfire cu progres, segmente, descărcare în flux
- [x] `Fin` 1.34 Impozitul pe profit: XML D100 și D101, setările regimului, limite versionate, pierderea fiscală, microîntreprindere
- [x] `Fin` 1.35 Machetele c4-01…c4-05: calendar pe grup, recipisa PDF, facturi P300, detalierea rândurilor, conturi nedeductibile

Rapoarte (C5), în ordinea dependențelor
- [x] `Fin` 1.36 Rapoartele definite: coloane configurabile, detalierea celulei, export
- [x] `Fin` 1.37 Situațiile financiare: toate rândurile MF, corelații, F30 și F40, XML prin Integrări, consumatorul C3
- [x] `Fin` 1.38 Balanța de grup: export în formatul companiei-mamă, documente care explică diferențele, an financiar diferit

Puncte `Fin` ale căror dependențe sunt acum îndeplinite (de reluat)
- [x] `Fin` 2.4 Plata prin angajat (partida de tip 10, din decont)
- [x] `Fin` 2.5 Penalitățile în „Facturat”
- [x] `Fin` 2.6 Rolul „Agent de vânzări”
- [x] `Fin` 2.2 PDF-ul semnat al registrului atașat zilei de casă; bonurile atașate la decont
- [x] `Fin` 2.7 Export Excel din Reevaluare valutară, Diferențe de curs, Poziția valutară (cu A4)
- [x] `Fin` 2.8 Comparația soldurilor inițiale importate cu balanța de pornire

#### Decizii luate autonom (12.3)

Lucru autonom din 06.12.2026: punctele se fac în ordine, fiecare cu verificările lui și un commit `P<n>: <titlu>` (fără push). Alegerile ambigue, cele mai conservatoare:

- P1.1 și P1.2: commit-urile s-au separat pe fișiere, nu pe linii; `ro.ts` și `schema.d.ts` din P1.1 conțin deja textele și tipurile lui P1.2.
- P1.2: categoriile de cash-flow rămân doar citire (fără endpoint de salvare, deci fără subcategorii noi); `schema.d.ts` s-a completat manual, fiindcă `npm run api` cere Host pornit pe baza de dezvoltare.
- P1.3: categoria de cash-flow se poate schimba și la tipurile livrate (seed-ul o setează doar când e goală); un tip cu sensul „ambele” acceptă numai categoria „ambele”; `SaveOperationType` păstrează compatibilitatea cu parametrul `CashFlowCategoryId` opțional, dar ecranul îl trimite întotdeauna.
- P1.4: prognoza nu se păstrează pe partener în instantaneu (`CashFlowSnapshotLine` are categorie, nu partener), deci detalierea pe client/furnizor arată realizatul din celulă, grupat pe parteneri, nu prognoza pe partener; linia de extras duce la ecranul contului bancar (nu există pagină per linie).
- P1.5: „Trimite în propunere de plată” cere dreptul `Fin.PaymentProposal.Create` și creează o ciornă cu data plății azi și scadența până la cea mai îndepărtată partidă aleasă; partidele deja cuprinse în altă propunere sunt refuzate cu mesaj, nu ignorate în tăcere. Exportul parcurge zilele cu partide (cel mult 93 de zile × 2 roluri).
- P1.6: propunerile pe combinații se calculează în browser (fără endpoint nou), pe cele mai vechi 40 de debite, ca numărul de combinații să rămână marginit; se propun numai potriviri exacte, restul rămâne pe FIFO sau manual.
- P1.7: pasul 4 propune numai încasări (sumă pozitivă) și numai potriviri exacte; plățile către furnizori fără OP nu se explică automat niciodată (F2 4.3); factura deja propusă pe altă linie nevalidată nu e candidată; numerele de factură sub 3 caractere nu se caută în detalii. Procedura SQL nouă nu s-a putut rula pe un SQL Server (Docker oprit), deci rămâne de verificat cu `./build/test-sql.ps1 -Project Finance`.
- Testele SQL de integrare au fost neexecutate la P1.1–P1.7; din 07.12.2026 rulează în Docker (`build/test-sql.ps1 -Project Finance`, 141 teste trecute după P1.8), inclusiv cele ale punctelor 1.1–1.7.
- P1.13: tipărirea acoperă intervalul afișat în ecran (luna aleasă); nu s-a măsurat criteriul de performanță F1-A17 (500 de documente în sub 3 secunde) — rămâne de verificat separat; tipărirea pe zi singură nu are buton propriu (se alege luna, iar ziua apare în registru).
- P1.14: importul respinge rândurile greșite (fișier de erori) și importă doar rândurile valide, în ordinea priorității din fișier; o prioritate deja folosită în plan sau repetată în fișier este respinsă, deci reîncărcarea aceluiași fișier nu dublează regulile (varianta conservatoare, fără suprascriere); schema OpenAPI din UI e completată manual până la următorul `npm run api`.
- P1.15: evenimentul poartă totalurile pe (cont, contrapartidă, monedă, partener, rol), citite din `FxRevaluationLine` la validare, iar adaptorul rămâne pur; modelul sistem al reevaluării copiază acum și dimensiunea Partener (migrarea 2026.12.114 actualizează numai modelele nemodificate, cu valoarea 60). Conturile sintetice 765 / 665 nu primesc note: adaptorul le contabilizează pe 7651 / 6651 (elemente monetare), inclusiv la `DiferentaCursInregistrata`, care avea același defect; companiile cu alt plan fără aceste analitice văd evenimentul în coada „De contat” cu motivul. Stornarea inversează nota rulării (stil roșu/negru din setare), nu o recontează.
- P1.16: efect primit: 5113 = 4111 la înregistrare (5113 și pentru CEC, ca să se închidă cu încasarea din extras, tipul `BANK-INCASARE-EFECT`), 401 = 5113 la gir, refuzul și stornarea inversează nota înregistrării; efect emis: 401 = 403 la emitere. Depunerea și încasarea nu au notă aici (încasarea o aduce linia de extras); plata efectului emis la scadență vine tot din extras, cu tipul `BANK-PLATA-EFECT` (403 = bancă, R266, 28.12.2026); efectele în valută la gir rămân fără notă (evenimentul poartă valoarea în lei numai la înregistrare). Stornarea de trezorerie inversează nota documentului original cu conturile ei (tipul documentului vine în eveniment; la casă, din tipul documentului); o stornare pură fără notă originală și fără rând în coadă nu mai intră în coadă „De contat” (afectează și stornarea reevaluării).
- P1.17: diferența fără partener se contează pe contrapartida din eveniment, calculată în procedurile de schimb și de ieșire: contul de virament intern al tipului `BANK-SCHIMB-VALUTAR` (581) la schimb, contul de trezorerie la ieșire; câștig = debit contrapartidă / credit 765 (7651), pierdere = debit 665 (6651) / credit contrapartidă; storno cu suma negată. Varianta „Fără partener” (prioritate 50) se adaugă și modelelor deja instalate, prin seed; evenimentele fără contrapartidă (publicate înainte) nu produc notă.
- P1.18: linia de decont cu factură de furnizor se contează 401 (pe furnizor) = 542 (pe angajat), cu suma brută; cheltuiala și TVA rămân cele din factura de la Achiziții, deci decontul nu le dublează. Furnizorul se ia din partida facturii din F3 (`fin.usp_ExpenseReport_SupplierPartners`); dacă factura nu are încă partidă, linia se contează fără partener pe 401 (cazul nu e acoperit de test; comportamentul regulii „cont cu partener obligatoriu” rămâne de verificat). Linia de model se adaugă și modelelor deja instalate, prin seed. Stingerea partidei facturii în F3 (plata prin angajat) nu face parte din acest pas.
- P1.19: linia șablonului recurent poate fi suma fixă sau fracția Numerator/Denominator din soldul absolut (debit − credit, note validate până la data notei) al unui cont; rotunjire prin politica de precizie a firmei. Linia cu suma zero se omite; dacă nu rămâne nicio linie, nu se creează ciornă, dar perioada avansează și `LastEntryId` rămâne. Echilibrul se verifică la salvare doar fără linii din sold (altfel rămâne la ciornă și la validare). Ecranul „Note recurente” (Contabilitate › Note contabile) listează șabloanele, le editează (sumă fixă sau fracție din sold), le pornește/oprește și generează ciornele scadente la cerere; contul soldului poate fi orice cont sintetic sau analitic, iar fracția trebuie să fie între 0 și 1.
- P1.20: soldul se ia din notele validate până la data împărțirii inclusiv, pe fiecare combinație de dimensiuni și monedă, și se împarte pe analitice după procente (restul la ultimul); nota de reclasificare (SourceKind 3) e datată la data împărțirii și rămâne ciornă, validarea o face omul. Analiticele se creează înainte, cu „Valabil de la” cel mult data aleasă; contul vechi rămâne postabil pe zile fără analitice în vigoare (`FirstError` și `FindPostable` verifică pe dată), iar doar nota de reclasificare poate atinge un cont cu analitice. Rămân pe indicatorul static `IsPostable` rolurile (`FindByRole`), maparea și importul soldurilor; o a doua ciornă înainte de validarea primeia ar dubla mutarea (nu e blocată).
- P1.21: recalcularea sincronă a fost înlocuită de coadă (comanda întoarce cererea, nu rezultatul); o singură cerere deschisă pe plan (a doua e refuzată cu 51816, nu pusă în așteptare). Vederea indexată are în cheie și felul notei și tipul documentului sursă (altfel balanța nu ar putea exclude notele de închidere), deci cheia e mai largă decât cea din C1 7; balanța citește din vedere numai lunile întregi de după prima lună a anului și numai fără defalcare pe dimensiuni. C1-A10 se verifică pe date generate în test (30 de note, 20 de centre de cost, fără parteneri), cu mediana a 5 rulări pentru nota de 500 de linii; pe un server lent pragul de 100 ms are marjă mică (≈ 78 ms local). `MapareRecalculata` nu se publică (nu are consumator încă); ecranul nu arată încă nemapatele și înghețarea (sunt în API).
- P1.22: registrul-jurnal se exportă în Excel (nu PDF; tipărirea rămâne cu rapoartele C5), cu notele validate și stornate, cel mult 366 de zile și refuz peste limita foii, ca să nu iasă trunchiat. Contul setat din coada De contat înlocuiește numai atribuirea rolului pe firmă fără condiții (tip partener, monedă) și nu atinge atribuirile globale sau condiționate; reîncercarea după salvare ia doar rândurile cu motivul „cont negăsit”. Rolul lipsă se reține la ultimul rol încercat în lanț. Panoul Efect în planurile alternative folosește simulatorul existent, linie cu linie, numai pentru planurile active ale firmei curente.
- P1.23: o variantă folosită de note primește versiune nouă numai când utilizatorul dă data de la care se aplică (ecranul o cere implicit, cu ziua de azi); API-ul păstrează modificarea pe loc fără dată, pentru variantele nefolosite. Ultima variantă activă a unui model activ nu se oprește și nu se șterge; o variantă cu note sau cu versiune mai nouă nu se șterge. Conturile pe grupe se setează pe firmă numai pentru Revenue, Expense, Stock și CostOfSales; grupa se află din `ItemGroupId`, apoi din articol, apoi din variantă, urcând pe arbore. Contul gestiunii prioritare (357, 354, 8033) câștigă înaintea grupei, celălalt vine după grupă. Nivelurile articol și tip de articol din lanț rămân pentru configurarea contabilă pe articol.
- P1.24: exporturile balanței, fișei, cărții mari și balanței în valută folosesc motorul comun de rapoarte al Nucleului (Excel, CSV, PDF), nu un generator propriu; de aceea totalurile din Excel sunt valori, nu formule (C5 3.2 cere formule de total, rămâne pentru o extindere a motorului comun). Fișa se exportă întreagă până la 50.000 de linii, peste se cere o perioadă mai scurtă. Documentul sursă se deschide numai pentru tipurile cu ecran propriu cunoscute (Vânzări: factură, aviz, retur; Achiziții: factură, recepție, retur, DVI); nota se deschide în lista notelor, în luna ei. Balanța în valută e pe planul românesc, din liniile cu valută diferită de RON.
- P1.25: extrasele se verifică doar la conturile bancare care au extrase (conturile fără extras importat nu blochează); avansurile `542` se compară numai în lei; TVA neexigibilă ia partidele de tip factură, notă de credit și avans (1, 3, 4, 6) cu TVA la încasare; pașii proprii sunt blocanți până la confirmare, fără trecere cu motiv; se pot opri doar pașii proprii și pașii livrați neblocanți; ziua închiderii operative automate „0” înseamnă oprită (implicit), iar jobul închide și lunile mai vechi rămase deschise.
- P1.26: soldurile materializate se construiesc numai pe planul românesc (planurile alternative au deja vederea indexată lunară din P1.21); tabelul are în plus soldurile inițiale ale anului, ca balanța din ele să fie identică cu cea din linii (C5-A2); o lună închisă în care s-a scris sau rescris o notă după construire se citește din linii, nu se reconstruiește în afara închiderii; lunile închise înainte de migrare nu se completează retroactiv. Nota de închidere rămasă fără solduri se stornează cu stilul de stornare al firmei (C2), nu se șterge.
- P1.27: pasul `PROFIT_TAX` e blocant dar admite trecerea cu motiv (firmele scutite sau cu impozit zero fără notă), numai în ultima lună a anului financiar, pe calculul trimestrului 4 din C4.6; repartizarea se face numai după închiderea anului, numai în dividende `457`, rezerve `106x` sau capital `1012`, cu hotărârea AGA atașată obligatoriu și cu nota ciornă validată de om (patru ochi după setarea notelor manuale); profitul disponibil scade și repartizările încă în ciornă. Acoperirea pierderii nu are șablon. Testul de performanță C1-A10 (maparea notei de 500 de linii, prag 100 ms) a picat de două ori pe CI cu mediane de 100–107 ms: pragul rămâne, dar se ia mediana superioară a 10 rulări în loc de 5, ca să nu decidă câteva rulări lente ale mașinii din CI.
- P1.28: raportul de închidere e generat din ultima rulare salvată a listei (fără o rulare nouă la descărcare), prin motorul comun, deci fără antet grafic propriu; legăturile din pași duc la ecranul listei potrivite, fără filtrul exact al problemei (ecranele țintă nu au toate filtre în URL); balanța de deschidere din Excel refuză tot fișierul la primul set de rânduri greșite (nu importă parțial), iar codul partenerului are prioritate față de codul fiscal; ecranul importului stă în Închiderea anului, nu într-un meniu nou.
- Ach A2 transportul și toleranța pe `CF-OF`: articolul „Transport” al firmei nu era configurabil nicăieri. A fost adăugat ca setare opțională (`FreightItemVariantId`, doar un serviciu activ și nestocabil). Fără ea nu se inventează un articol; transportul se notează pe comandă. Toleranța: A1 §3.2 (`CF-OF` = 0, `ForbidsTolerance`) contrazice A2 regula 8 și A3 („toleranța tranzacției `CF-OF`”). Decis de Aurelian (08.12.2026, A1 decizia 11): toleranța `CF-OF` e permisă, implicit 0, setată pe tranzacție; `PurchaseOrder.FromQuotation` nu mai are `ForbidsTolerance`, iar atribuirea citește toleranța efectivă, ca Nucleul.
- Ach A2 evenimentele consumate: `VariantaArticolModificata` (dezactivarea unei singure variante) nu e publicat de Nucleu; decis de Aurelian (08.12.2026) să rămână așa, cu starea liniei actualizată la următorul `ArticolModificat`. `ArticolModificat` reverifică toate variantele articolului, iar fișa necesarului arată varianta dezactivată calculat la citire, deci achizitorul o vede imediat. Notificarea solicitantului urcă pe legăturile active și în ciornă, ca la starea liniei de referat, și e unică pe referat și document.
- Ach A6 ecranele de editare: ratele vamale nu au machetă proprie, așa că au primit un ecran separat în Achiziții › Import, după modelul registrelor existente. Lista lor e filtrată după prefixul codului NC, ca să nu se descarce tot tariful. Liniile DVI se pot adăuga și șterge doar în ciornă. Legăturile spre factură se trimit înapoi neschimbate, iar dosarul de import nu modifică documentele legate.
- Ach A6 refacturarea taxelor: specificația (A5 regula 3, A6 4.3) cere ca felul liniei să vină din articol, dar articolul nu are marcajul „cost de achiziție” sau „taxe refacturate”, iar costul de achiziție nu se putea marca deloc din aplicație. Varianta conservatoare a fost o alegere pe linie, doar pe factura în ciornă și doar între felurile de serviciu (2, 3, 6), cu verificările în procedură. Decis de Aurelian (08.12.2026): marcajul pe articol propune felul, schimbabil pe ciornă; l-am pus în `purch.ItemPurchaseSettings` (schema Achizițiilor), nu în `core.Item`, ca Nucleul să nu depindă de felurile liniei de factură de furnizor, iar taxele refacturate se propun doar pe linia fără TVA. Contarea folosește cheia existentă `CustomsDuty` (446) pe debit; 401 vine din componenta `Total`, ca la orice factură.
- Ach A6 legăturile DVI: tabelul propriu `purch.ImportCustomsDeclarationSource` a rămas sursa calculului, iar legăturile Nucleului sunt o oglindă scrisă din el (cantitatea întreagă a liniei facturii). Nu s-a făcut o migrare de completare pentru DVI-urile deja validate (varianta conservatoare: datele livrate nu se rescriu); ciornele vechi primesc legăturile la validare.
- Ach A7 excepțiile A3, A4, A6: „revizia după confirmare” se scrie doar când furnizorul trebuia să confirme (fără confirmare cerută, trimiterea marchează singură comanda confirmată); prețul manual fără nicio propunere e tot o excepție (A3: „manual sau peste listă”), cu toată valoarea liniei, iar un preț manual sub cel propus nu e. Recepția se scrie la validarea NIR-ului, nu la fiecare salvare a ciornei, iar plusul se măsoară față de cantitatea sursei, în UM de bază. Taxa DVI folosește pragul de 1 leu al avertizării existente. Cine a cerut: cine a trimis comanda, cine a revizuit, cine a creat NIR-ul; la DVI, cine îl validează.
- Ach A7 setările și criteriile: ecranul nu are machetă proprie, așa că e un tab nou în Configurare, după modelul „Achiziții · Generale”. Un criteriu nu se șterge (evaluările îl păstrează), lipsa lui din listă îl dezactivează, iar codul rămâne fix după creare. Codul nou e refuzat și când îl are un criteriu inactiv (`53811`, cod nou în plaja A7). Pragul de achiziții al evaluării se trimite ca număr, ca celelalte praguri ale setărilor existente.
- Ach A7 propunerea pe variantă și vina închiderii: API-ul ia implicit vina furnizorului (`SupplierFault` lipsă = adevărat), ca să păstreze calculul existent; ecranul are bifa „Din vina furnizorului”, bifată. Propunerea pe variantă se face doar unde `SupplierItem.LeadTimeDays` e declarat (rândul firmei înaintea celui de grup, preferatul primul), iar acceptarea schimbă rândurile active de același nivel. O livrare închisă la cererea noastră după o recepție parțială rămâne în indicatori (a început livrarea; spec. 2.1 exclude doar livrarea fără recepție).
- Ach A7 `FurnizorBlocat`: A1 și A7 sunt în același modul, așa că afișarea citește starea curentă din `purch.SupplierTerms` (blocarea și motivul), fără consumator de outbox: o deblocare dispare imediat din tablou. Alerta „Furnizor blocat” (9) nu e în lista din 3.8, dar e cerută de tabelul evenimentelor; e pusă prima, ca să nu fie tăiată de limita de 200 de alerte, iar data ei e ultima modificare a condițiilor (nu există o dată proprie a blocării).
- Ach A7 rapoartele de comparație, plată și control: comparația cu anul trecut acoperă doar cheltuiala (pe furnizori sau articole), nu și istoricul prețului sau dependența. Termenul real de plată ia data achitării din `FacturaAchitata` (consumator nou în Achiziții), deci facturile achitate înainte de migrarea `2026.12.137` rămân fără dată (nu citesc tabelele `fin`). Excepțiile „repetate” înseamnă cel puțin două apariții în perioadă (parametru), pe furnizor, variantă și tip. Pe drum am corectat `vw_PurchaseFact`: notele de credit lipseau din cheltuială, iar avansul era scăzut de două ori.
- Ach A7 graficul prețurilor și rapoartele A1–A6: graficul folosește pachetul `@syncfusion/ej2-react-charts` (aceeași versiune 35.2.15, ST4 validează graficele Syncfusion), printr-o componentă comună. „Filtrele comune” ale rapoartelor A1–A6 sunt perioada; rapoartele de stare curentă nu se taie la 12 luni fără o perioadă cerută explicit (altfel o comandă deschisă veche ar dispărea din „Comenzi deschise”). Ecranele A1–A6 rămân cele existente, cu filtrele lor.
- Ach A7 PDF și trimiterea: exportul PDF și trimiterea programată existau deja prin motorul comun (A4.2, A4.3); am corectat doar documentația. Evaluarea se trimite ca PDF construit de același motor (tabel indicator–valoare cu antetul firmei), nu ca machetă proprie; destinatarul e adresa de comenzi a furnizorului (aceeași ca la comenzi și la procesul-verbal de recepție). Fișa trimisă omite achizitorul și comentariile interne.
- Ach A2 costul mediu din stoc: Achizițiile îl citesc prin contractul nou `IStockCostReader` din `Erp.Inventory.Contracts` (fără acces la schema `inv`), doar pentru liniile fără preț scris, listă sau ultimul preț. Costul este media ponderată pe firmă (costul total împărțit la cantitatea pozitivă din toate gestiunile), nu doar pe gestiunea referatului, ca estimarea să existe și când gestiunea țintă nu are stoc.
- Ach A2 lista din ofertă: se creează doar ciorna, nu se activează automat (activarea poate înlocui lista veche a furnizorului, deci rămâne o decizie explicită). Liniile acceptate dar necodificate (alternativele) nu intră. `SourceQuotationId` rămâne `int`, cum l-a creat A1.2; conversia e verificată, fără migrație.
- Ach A2 codificarea și închiderea liniilor: referatul se închide doar când toată cantitatea e preluată într-un necesar **validat** sau închisă manual; legăturile din ciornă nu contează, pentru că ciorna se poate anula. La codificare, UM-ul de cumpărare implicit este cel de bază și cantitatea nu se convertește (UM-ul liniei necodificate nu are factor față de articolul ales). Închiderea liniei de referat cere `Purch.Need.Manage`, dreptul achizitorului care decide necesarul.
- Ach A2 setările „Necesar și oferte”: procedura de salvare nu primea setările A2 (rămâneau la valorile implicite). Parametrii noi sunt opționali; lipsa păstrează valoarea curentă, ca apelanții vechi să nu le reseteze. Limitele superioare (365 de zile, 20 de oferte, 60 de zile lucrătoare, 720 de ore) nu sunt în specificație: au fost alese ca plafoane largi împotriva greșelilor de tastare. `NeedDefaultWarehouseScope` nu e în model și nu a fost adăugat (cere o decizie de formă: listă de gestiuni sau „toate”).
- Ach A2 editorul regulilor: aprobatorii propuși sunt rolurile și utilizatorii activi, nesistem, cu un rol în firmă sau pe toată instanța (citire directă din `core`, ca procedurile existente ale modulului). Regula nouă e generală (fără centru de cost); verificările din ecran le copiază pe cele din `usp_PurchaseApprovalRule_Save`, serverul rămâne autoritatea.
- Ach A2 formularele: referatul se creează nou sau se modifică doar în ciornă, de solicitant; prioritatea are două valori (normală, urgentă), cum cere validatorul; centrul de cost, proiectul și furnizorul sugerat pe linie nu sunt în formular (rămân în API). Cererea de ofertă manuală se creează în ciornă și se trimite din fișă (nu există încă modificarea ei după salvare, endpointul e doar de creare). Oferta manuală se înregistrează direct (`Register = true`) și cere un articol din catalog pe fiecare linie.
- Vz V7 trimiterea programată: se programează vânzările și marja (cu gruparea salvată), nivelul de servire, comenzile deschise, livratul nefacturat, clienții ABC și activitatea clienților (`sales.Margin`, `sales.ServiceLevel`, `sales.OrderBook`, `sales.DeliveredNotInvoiced`, `sales.CustomerAbc`, `sales.CustomerActivity`), prin `IReportSource` și vizualizările salvate ale Nucleului. Perioada rulării e fixă: vânzările și servirea de la începutul lunii de ieri până azi (pe 1 ale lunii, toată luna trecută), clienții pe ultimele 12 luni; perioada din ecran nu se salvează în vizualizare. Istoricul prețurilor (cere clientul) și promoțiile nu se programează încă. Raportul rulează în contextul destinatarului, deci portofoliul și dreptul de marjă sunt ale lui (V7-A10).
- Vz V7 compararea cu machetele `v7-01…v7-08`: comparația s-a făcut pe titluri, coloane și etichete. S-au adăugat tabelul agenților față de ținta lunii, clasa ABC (pe ultimele 12 luni, cu pragurile din setări) și Δ față de aceeași lună a anului trecut la primii clienți, costul inițial, marja inițială și corecția de cost (din `ProvisionalCostRon`) în raportul de marjă, tabelul nivelului de servire pe client (primii 100 după numărul de linii) și marja facturii pe extrasul de comision (numai cu `Sales.Report.ViewMargin`). Rămân diferențe acceptate: „Încasat pe” și „Parte” pe extras cer data și cota fiecărei încasări din Finanțe (nu sunt în date); detalierea corecțiilor pe document (v7-02) rămâne totalul pe felul ajustării; țintele rămân într-un singur tabel, cu coloana dimensiunii, în locul secțiunilor pe agent și pe familie; „Cerută de” apare sub aprobator, nu în coloană separată.
- Vz V7 celelalte excepții din 3.7: diferența la pregătire se scrie la încheierea pregătirii, câte un rând pe fiecare linie scurtă (o redeschidere urmată de o nouă încheiere scrie din nou, fiecare încheiere e o aprobare); avizul stornat „după plecare” înseamnă avizul original expediat sau livrat în clipa validării stornării (inclusiv refuzul validat ulterior), cu cel care a creat stornarea ca solicitant; returul peste politică se scrie o singură dată, la prima salvare în excepție, și acoperă și motivul neacceptat de politică (`RETURN_POLICY_OVERRIDE`, cu `OverDays` și `ReasonRefused` în detalii). Motivul gol se completează în procedură din nomenclatorul motivelor (cod – denumire). Reatribuirea era deja scrisă de `usp_Fact_Reassign`.
- Vz V7 drumul documentului: căutarea după număr e după începutul numărului, pe tipul ales, cel mult 20 de rezultate; „#123” rămâne căutarea după identificator. Drumul pe lot pornește de la codul exact al lotului pe avizele validate (fără stornări): clientul, comanda, facturile validate și retururile fiecărei linii. Lotul nu are index propriu pe `SalesDeliveryNoteLot.LotCode`; se adaugă dacă volumul o cere.
- Vz V7 importul țintelor și exportul Excel: fișierul de ținte are dimensiunea (din listă), codul, măsura și valoarea; clientul se dă prin cod sau CUI, echipa prin codul agentului conducător. Un rând pune sau înlocuiește ținta, valoarea goală o șterge (ca la salvarea din ecran). Fișierul se importă numai dacă toate rândurile sunt corecte; rândurile greșite se arată pe ecran, nu într-un fișier de erori. Exportul în alt format decât CSV este Excel (.xlsx), doar pentru raportul „Vânzări și marjă”, cu aceleași coloane și cu aceleași drepturi ca pe ecran.
- Vz V7 rapoartele din catalog: ABC pe vânzarea netă din faptul de vânzare (facturi minus note de credit), iar clientul care trece un prag rămâne în clasa pragului. Clienții cu vânzare netă zero sau negativă sunt C. Activitatea înseamnă ultima comandă confirmată sau ultima factură, până la sfârșitul perioadei (cel mult azi); inactiv = peste `InactiveCustomerDays` zile, în scădere = scădere de cel puțin `DecliningCustomerPct` față de aceleași zile ale anului trecut. Istoricul prețurilor compară prețul net în lei pe UM de bază cu prețul de bază curent din lista în lei a clientului. Promoțiile: discountul acordat se ia de pe comenzile confirmate și facturile fără sursă din perioadă; vânzarea și marja, din facturile perioadei cu linii din documente cu regula (propunerile de bonus nu intră, linia de bonus nu există încă). Livratul nefacturat folosește portofoliul utilizatorului din V4, nu agentul de pe document. Treptele de vechime sunt 15/30/60 de zile, valoare propusă.
- Vz V2 documentul MP (V2-A14): Stocurile consumă `PreturiVanzareModificate` pe listele cu amănuntul și creează câte un MP în ciornă pe fiecare gestiune magazin activă legată de listă, datat cu intrarea în vigoare. Documentul apare când prețurile intră în vigoare (la aprobare, dacă data e azi sau în trecut; altfel prin jobul zilnic), nu la aprobarea unei modificări viitoare, fiindcă evenimentul se publică doar atunci. Se iau numai prețurile de bază (prag de cel mult o unitate). Prețul pe model trece pe variantele active fără preț propriu în același lot. Sfârșitul unei linii temporare nu creează un MP invers: gestionarul îl face manual. Stocul și diferența se calculează la validare.
- Vz V2 nivel document și prezentarea 3 (V2-A13): partea liniei din discountul pe document intră în prețul ei unitar (comandă, ofertă), rândul regulii rămâne pe antet (`LineNo` gol), iar procentul din reguli al liniei o include. Prezentarea în e-Factura vine din setarea firmei (`DefaultDiscountPresentation`), nu din regula individuală: 2 = `Price/AllowanceCharge` cu prețul brut și reducerea pe unitate; 3 = linia la prețul de listă și câte un `AllowanceCharge` de document (cod 95, „Discount comercial”) pe categorie și cotă de TVA, cu totalurile recalculate. La revizuirea comenzii, liniile înghețate își păstrează prețul, dar partea lor din discountul pe document nu se recalculează. Motivul reducerii este generic.
- Vz V2 proformă și factură fără sursă (V2-A10): pe `PF-MAN` și `FV-MAN`, prețul scris și discountul manual rămân ale utilizatorului. Motorul doar le compară cu lista clientului, costul gestiunii implicite a clientului și plafoanele, iar excepțiile se scriu în aceleași tabele (`DocumentType` 3 și 6, migrarea 2026.12.175). Proforma din comandă sau ofertă nu se reverifică, pentru că sursa a trecut deja prin aprobare. Documentul rămâne în ciornă: „Cere aprobarea prețurilor” jurnalizează cererea, aprobatorul decide în același jurnal (`sales.SalesApproval`, cu regulile de preț ale comenzilor), iar emiterea sau validarea e oprită cu `52115` până la aprobare. Fără gestiune implicită costul nu se cunoaște, deci rămân doar plafoanele și prețul minim. **Rămâne de făcut:** proformele și facturile care așteaptă aprobarea nu apar încă într-o listă „De aprobat” comună; aprobatorul le deschide din document.
- Vz V2 ofertă (V2-A10, A11): regulile de discount și excepțiile de preț ale ofertei folosesc aceleași tabele ca la comandă (`sales.DocumentLineDiscount`, `sales.DocumentPriceException`, `DocumentType` 1) și aceleași praguri pe antet (`Px*`, `Approved*`, migrarea 2026.12.174). Liniile reevaluate (ciorna, revizia cu recalcularea prețurilor) trec prin motor; la o revizie fără recalculare, liniile păstrate își păstrează discounturile și excepțiile memorate (prețul garantat). Trimiterea la aprobare se face la „Trimite la aprobare”: blocările (sub cost sau sub marjă cu acțiunea „blochează”, preț lipsă) o opresc, iar prețul sub cost cere motiv (52114). Nivelul cerut e maximul dintre nivelul valorii și cel al prețului. Revizia cere din nou aprobare numai dacă excepțiile trec de pragurile aprobate deja. Motivul excepției se poate scrie și pe oferta aprobată sau trimisă (înaintea reviziei). Proforma și factura fără sursă rămân la pasul următor.
- Vz V6 SGR (V6-A11): returul `RC-SGR` refolosește returul de la client (`SaveReturn` cu `IsDeposit`, comportamentul `Return.Deposit`): ambalajele intră direct în gestiunea de ambalaje SGR aleasă (S1, destinația 3), fără transfer la decizie. Garanția e prețul de listă al articolului de ambalaj pe lista clientului (configurabil, nu 0,50 lei în cod), fără discounturi. Cota ambalajului trebuie să fie 0 % și, la nota de credit, din categoria `O`; motivul de scutire e cel implicit al categoriei. Ambalajele livrate se socotesc din liniile avizelor validate ale clientului (stornările scad, FV-LIV trece prin avizul intern), cu un ambalaj pe unitatea de bază a articolului care îl poartă, minus marfa plină returnată din aviz, în fereastra `SgrReturnLookbackDays` după data documentului. Verificarea (`52740`) e în `sales.usp_Return_Save`, serializată pe client cu `sp_getapplock`. Recepția creditează tot ce s-a primit, iar nota `FS-RC` (CreditKind 7) are returul ca referință în locul facturii. **Rămân nerezolvate:** liniile automate de garanție pe avize, facturi și bonuri (V3–V5), unde BR-O-11 din EN 16931 interzice amestecul categoriei `O` cu alte categorii pe aceeași factură, deci tratarea în e-Factura trebuie verificată la ANAF și e „de confirmat”; contarea garanției (cont de terți `462`/`419`, de stabilit cu contabilul, V6 §6).
- Vz V6 (RC-MAN, e2e retur): ecranul returului fără aviz pornește din „Retur nou” după alegerea clientului, doar cu dreptul `Sales.Return.WithoutSource`; cere gestiunea, explicația scrisă și cel puțin o linie, iar costul unitar e opțional (gol = costul curent, V6 regula 2). Testul e2e a găsit două defecte, corectate în aceeași schimbare: (1) recepția și casarea trimiteau motivul comercial (`sales.ReasonCode`) ca motiv de stoc (`inv.MovementReason`), deci recepția pica sau lua alt motiv; mișcarea nu mai primește motiv, cel comercial rămâne pe retur; (2) deciziile de calitate postau cu `SourceRole` 2/3/4 pe aceeași sursă ca recepția, refuzate de `CK_StockMovement_SourceRole` (S2 regula 6: doar 1 principal, 2 contrapartidă). Am ales varianta conservatoare fără migrare: deciziile se postează sub tipul sursă propriu `Sales.CustomerReturnDecision`, cu rolurile 1/2. Commiturile din nivelul B poartă mesajul `Vz V6: <titlu>` / `Ach A<n>: <titlu>` (GIT-02).
- P2.2: „semnat” = PDF-ul registrului zilei (cu rubricile de semnătură ale casierului și contabilului, F1 3.4) păstrat ca atașament cu amprenta SHA-256 (F1 4.2 pasul 3, 02.01); nu e semnătură electronică calificată. PDF-ul se generează asincron, de consumatorul `RegistruCasaInchis` din Worker, nu în tranzacția închiderii: acoperă la fel închiderea la cerere și jobul de la miezul nopții, iar o eroare de randare nu blochează închiderea (reîncercările outbox-ului). Redeschiderea desprinde PDF-ul (fișierul rămâne în istoric), reînchiderea atașează unul nou. Bonurile se atașează decontului (nu liniei, ale cărei Id-uri se schimbă la salvare), doar până la validare; atașamentele nu se șterg.
- P2.8: comparația din raportul importului de partide inițiale e informativă, nu blochează importul: partidele se pot importa în mai multe fișiere, iar balanța de pornire poate veni după ele; blocarea rămâne la validarea balanței de pornire (C3 3.7, 51915, aceleași conturi). Se compară, pe rol, totalul în lei al partidelor inițiale (cele deja importate plus rândurile valide ale fișierului) cu soldul final (D − C) al conturilor cu rolurile CustomerReceivable / CustomerAdvance, respectiv SupplierPayable / SupplierAdvance din ultimul import C3 neanulat (ciornă sau validat); fără balanță de pornire, raportul o spune.
- P2.7: exporturile valutare folosesc motorul comun (Excel, CSV și PDF, nu doar Excel), cu aceleași filtre și același calcul ca ecranul. Reevaluarea are o linie pe element și un rând de total pe monedă, cu câștigul și pierderea în etichetă (o celulă care începe cu „+” ar fi fost protejată ca formulă). Poziția valutară are elementele fiecărei monede, apoi poziția ei netă cu cursul, valoarea în lei și impactul la +1%. Permisiunea e cea a ecranelor (`Fin.Fx.View`).
- P2.6: utilizatorul restricționat în soldurile F3 este cel al cărui scop în Vânzări nu e „toți clienții” (echipă sau portofoliu), chiar dacă are și roluri contabile: restricția e varianta conservatoare. El vede doar rolul de client al partenerilor din scope (furnizorii nu țin de Vânzări); cererile cu `Fin.PartnerBalance.View` care nu sunt pe partener (scadențarul, listele pe firmă) îi sunt refuzate cu `FIN_PARTNER_SCOPE_DENIED`, iar lista soldurilor și totalurile ei se calculează numai pe clienții lui. Meniul UI rămâne neschimbat (serverul e autoritatea).
- P2.5: factura de penalități e o ciornă creată de Vânzări din `PenalitatiCalculate`, câte una pe partener și monedă (ca evenimentul), datată cu data calculului, pe tranzacția implicită „Factură fără sursă”; utilizatorul o verifică și o validează. Penalitățile nu se cuprind în baza de impozitare a TVA (Cod fiscal art. 286 alin. (4) lit. b)): categoria E cu motivul național nou `RO-286-4-B`, care în UBL merge ca text (BT-120), fără cod VATEX (codurile ne-VATEX nu mai intră în BT-121); **de confirmat** cu consultantul fiscal categoria în e-Factura (E sau O) și dacă factura de penalități se transmite (comentatorii o consideră neobligatorie). Calculul trece în Facturat când fiecare grup (partener, monedă) al liniilor lui are factura validată; o ciornă ștearsă își pierde legătura, iar stornarea facturii nu readuce calculul în Aprobat.
- P2.4: plata prin angajat se înregistrează la validarea decontului, în tranzacția lui, pentru fiecare linie cu factură de furnizor: partida de tip 10 în lei, pe furnizorul partidei facturii, alocată doar pe factura liniei (fără FIFO; un rest rămâne plată nealocată), cu avertismentul SPV confirmat (angajatul a plătit deja). Factura încă nepreluată de F3 (fără partidă la validare) nu primește plata, la fel ca nota 401 = 542 fără furnizor; decontul nu are stornare, deci nici plata. Din 17.12.2026 (R119), o factură fără partidă oprește validarea decontului.
- P1.38: soldurile balanței de grup se cumulează, la fiecare firmă, de la începutul anului ei financiar care conține luna aleasă (`fin.FiscalYear`), iar la firmele fără an definit de la ianuarie; diferențele intra-grup folosesc aceeași fereastră. Documentele care explică o diferență sunt notele firmelor pe cele două conturi ale perechii, cu partenerul celeilalte firme; se potrivesc pe numărul documentului sursă (fără majuscule) și aceeași sumă, iar cele fără pereche (factura în tranzit, înregistrată de o singură firmă) apar primele. Exportul „în formatul companiei-mamă” e balanța rulării (Excel / CSV / PDF prin exportul comun), un rând pe cont al planului alternativ și o coloană pe firmă; un format pe rândurile companiei-mame se obține din raportul definit cu coloane pe firme (C5.1b), fără un al doilea motor.
- P1.37: formularele urmează OMF 2036/2025 și structura ANAF a S1002 / S1003 / S1005 (de la exercițiul 2025; anii anteriori rămân pe F10 / F20 v1), cu formulele pe conturi din etichetele structurii; **de confirmat** pe XSD și pe ordinul anual: namespace-ul `mfp:anaf:dgti:s100x:declaratie:v15`, eticheta rândului 33j, împărțirea 348 / 508 / 609 / 2675* între rânduri. Împărțirea „până la / peste un an” nu are sursă în plan: avansurile (471, 472, 475, 478) și datoriile curente merg „până la un an”, clasa 16 și 269 „peste un an”. F40 urmează numerotarea ordinului MF (rd. 01–56) și nu intră în XML, fiindcă structura ANAF are rd. 1–53. F30 se completează pe elementul ANAF (manual cu motiv, decizia 2), iar rezultatul automat. Corelațiile nerespectate și categoria neconfirmată blochează generarea (51983, 51982). C3 doar propune blocarea anului (notificare), fără blocare automată. Valorile sunt în lei, cu rotunjirea făcută ca în fișierele ANAF ale C4 (fără `IPrecisionService`, care nu are rotunjire la lei).
- P1.36: coloanele rapoartelor definite sunt de cinci tipuri (perioada aleasă, anul precedent, o lună a anului sfârșitului perioadei, o dimensiune centru de cost/proiect, o firmă), cel mult 24; coloana pe firmă cere dreptul de rapoarte pe firma aleasă, verificat la salvare și la rulare; fără coloane, raportul păstrează comportamentul anterior; detalierea celulei arată conturile din formula rândului și din rândurile referite, cu măsura și suma lor, fără semnul operatorilor, cu legătura spre fișa contului pe ultima lună a coloanei; exportul folosește exportatorul comun (Excel/PDF).
- P1.35: calendarul pe firmele grupului înseamnă firmele active la care utilizatorul are dreptul `Fin.Tax.View`, doar pentru consultare și export; „facturile care explică diferențele P300” sunt documentele rândului din registrul de TVA, cele mai mari întâi (P300 nu are încă detaliul pe factură, Integrări 02.14); detalierea fișei de impozit merge până la conturi, cu legătura spre fișa contului (de acolo la note); tratamentul fiscal se schimbă din lista conturilor cu dreptul `Fin.Account.Manage`; recipisa încărcată din ecran e limitată la PDF de 10 MB.
- P1.34: regimul și cota vin dintr-un istoric propriu al Finanțelor (`fin.ProfitTaxRegime`), nu din Nucleu, și nu se schimbă peste un trimestru contat; limitele, cotele, plafonul microîntreprinderii și codurile obligațiilor D100/D101 sunt reguli versionate în seed (`fin.ProfitTaxRule`), cu valorile luate din surse secundare (de confirmat pe Codul fiscal și pe XSD-urile ANAF, RAMAS 4); pierderea fiscală vine din fișele anuale anterioare ale aplicației (nu din D101 importate), iar reportarea sponsorizărilor și condițiile de salariați/acționariat ale microîntreprinderii rămân manuale; D101 nu separă activitatea financiară (P4–P6 zero), iar codul bugetar, numărul de evidență și declarantul se completează la validare (02.14).
- P1.33: generarea D406 rulează în jobul Worker-ului la fiecare minut, dintr-o coadă în baza firmei (nu cu un job Hangfire pus în coadă din Host, care nu are client Hangfire), cu progresul confirmat separat de tranzacția finală; plățile se iau din notele documentelor de casă și bancă (contrapartidele conturilor de trezorerie), în lei din registru, nu din tabelele trezoreriei; articolele vin prin contractul de contare (`AccountingPayload.Items`), deci doar pentru facturile contate de acum înainte, cu prețul unitar din document (în valuta facturii la cele în valută); segmentul are cel mult 1.000.000 de linii de notă (setare `Fin.Saft.SegmentLines`), nomenclatoarele doar în primul segment și documentele sursă doar în ultimul; metoda de plată `01`/`03`, `ProductCommodityCode` „0” și împărțirea pe segmente se confirmă pe XSD și pe ghidul ANAF (RAMAS 4.3).
- P1.32: seriile D394 se deduc din numerele facturilor de vânzare emise (prefixul = seria, cifrele finale = numărul), fără tabel de serii alocate, iar succesiunea se verifică doar de la începutul anului; factura „anulată” e cea stornată în aceeași perioadă (documentul validat nu se șterge); persoanele fizice se raportează cumulat pe secțiune și cotă; bonurile fiscale se recunosc după tipul documentului (`Sales.FiscalReceipt`, `Pos.Receipt`), încă fără producător; regimul special e un marcaj pe document (`SpecialRegime`); codurile secțiunilor `I`, `R` și numele atributelor XML (`tip_partener`, `an_rect`, `luna_rect`, `serieFacturi`) se confirmă pe XSD-ul ANAF (RAMAS 4.3); corecțiile D390 sunt stornările documentelor din perioade anterioare, raportate pe perioada documentului original.
- P1.30: rândurile pur declarative ale D300 sunt regularizările cerute de lege la colectată și deductibilă (`ADJUST`, pe rândurile 16 și 29) și soldul reportat (`CARRIED`, propus din D300 anterior), completate cu motiv; propunerea automată a regularizării din rectificative nu se face (rectificativa e permisă pentru orice formular; marcajul de rectificativă din XML-ul D300 se confirmă pe XSD, RAMAS 4); o perioadă are o singură declarație în lucru și una depusă în vigoare; obligația rectificativei e doar diferența în plus față de declarația înlocuită (diferența în minus nu creează restituire); propunerea de OP (ciornă, nevalidată) se face numai cu contul plătitor și IBAN-ul contului unic setate în Decont TVA, altfel Contabilul șef primește doar notificarea; obligația se stinge din liniile de plată cu referința `TAX:{obligație}` (puse automat pe OP-ul propus), cu plăți reținute într-un tabel propriu (plată parțială, stornare) în locul unui singur `PaymentId`; suma planificată în F5 se dezactivează la stingere și se reactivează la stornare; `VAT_CLOSING` compară în continuare D300 calculat din registru, fără rândurile manuale.
- P1.29: în registru intră numai liniile de decont cu TVA fără factură de furnizor (facturile vin deja din Achiziții), cu partenerul găsit după codul fiscal și țara RO când lipsește; cota liniei se deduce din raportul TVA / bază; deducerea limitată a decontului vine din tipul de cheltuială (setare nouă, implicit 100%), cea a facturii de furnizor dintr-un câmp nou al contractului, încă necompletat de Achiziții; partea nedeductibilă se contează direct în cheltuială, ca nota să rămână egală cu D300; deconturile contate înainte nu primesc rânduri ghicite; statusul e-Factura e cel trimis de document (trimisă, acceptată sau primită = în e-Factura; respinsă sau neprimită = lipsă).
- P1.31: maparea D300 are o singură versiune livrată (11, în vigoare din 2017), cu numerele rândurilor noi (16, 29, 32, 42) și atributele `pro_rata`, `solicit_ramb` de confirmat pe XSD (RAMAS 4); regularizările sunt documentele marcate `Regularization` (nu se deduc din data documentului); pro-rata e o setare a firmei aplicată la contare numai achizițiilor marcate `Prorata`, fără să despartă automat nota (partea nedeductibilă o contează contabilul, iar `VAT_CLOSING` arată diferența); soldul reportat vine numai din ultimul D300 depus; `VAT_CLOSING` compară soldurile pe care le regularizează nota (anul până la lună), e blocant cu trecere permisă, ca celelalte pași „Blocant” fără mențiunea „fără override”; opțiunea de rambursare pe un decont generat îl readuce în Verificată, ca fișierul să se refacă. Testele notelor de închidere și ale soldurilor lunare (note manuale pe 4427/4426, fără registru de TVA) trec cu motiv peste `VAT_CLOSING`, ca la `PROFIT_TAX`; comparația cu D300 are testul ei.
- P1.12: setarea se aplică numai la aprobare (Submit și Validate nu o folosesc); oprirea ei nu schimbă alte controale (permisiunea de aprobare rămâne obligatorie), iar auditul păstrează utilizatorul care a aprobat.
- P1.11: setarea e în același formular cu setările Băncii (nu într-o secțiune separată de Avansuri), cu interval 1–30 zile lucrătoare; sărbătorile legale nu sunt încă în calendar (rămâne ca în F1 3.5), deci termenul numără doar zilele de luni până vineri.
- P1.10: se acoperă numai liniile de extras validate (nu și dispozițiile de plată din casă în valută, care rămân regularizate la reevaluarea lunară); nu se exclud decât schimbul valutar și virametul intern (au regulile lor); media se calculează la valoarea contului la data liniei fără linia însăși, deci mișcările de aceeași zi încă nelegate o influențează; o ieșire mai mare decât soldul dinainte sau fără curs BNR nu primește diferență. Opțiunea e oprită implicit; desfacerea validării inversează diferența indiferent de opțiune.
- P1.9: nu se pot adăuga linii noi în ciornă din fișă (alegerea partidelor rămâne la propunerea automată / crearea PV-ului); se editează sumele și se elimină linii. Backend-ul nu s-a schimbat (SaveCompensation accepta deja id și versiune).
- P1.8: efectul se potrivește numai la încasări de la partenerul emitent (nu la girat/emis), cu scadența ajunsă (data liniei ≥ scadență) și, dacă e depus, în același cont; potrivirea rămâne Explicată (nu se validează automat, F2 4.3 pasul 3a), iar sursa e marcată „Regulă” fiindcă nu există o sursă „Efect”. Borderoul cuprinde toate efectele primite aflate în starea Depus în același cont cu cel ales (nu are selecție multiplă). Evenimentul `EfectComercialModificat` nu se publică la încasarea din extras; contarea 5113 → 5121 vine cu 1.16.

### 12.4 Nivel B · Vânzări

- [x] `Vz` V6 Ecran pentru RC-MAN
- [x] `Vz` V6 Test e2e pentru fluxul de retur
- [x] `Vz` V6 SGR (V6-A11): garanția de ambalaj pe retur și pe nota de credit
- [x] `Vz` V2 Regulile de discount și excepțiile de preț pe ofertă, proformă și factura fără sursă
- [x] `Vz` V2 Discounturile de nivel document și prezentarea 3 (V2-A13)
- [x] `Vz` V2 Documentul MP (V2-A14)
- [ ] `Vz` V2 Măsurarea de 300 ms (V2-A16) pe mediu stabil
- [ ] `Vz` V2 Linia de bonus în marfă pe comandă (cere decizia fiscală)
- [ ] `Vz` V2 Contarea provizionului de rabat (cere specificația, cu Finanțe)
- [x] `Vz` V7 Rapoartele ABC, clienți inactivi, istoricul prețurilor, promoții, order book, livrat nefacturat
- [x] `Vz` V7 Ținte pe alte dimensiuni decât agentul; praguri și grupe excluse ale schemei de comision în ecrane
- [x] `Vz` V7 Importul țintelor din Excel; export în alt format decât CSV
- [x] `Vz` V7 Drumul documentului: căutare după număr și drum pe lot
- [x] `Vz` V7 Compararea ecranelor cu machetele `v7-01…v7-08`
- [x] `Vz` V7 Stornarea parțială a avizului în testul V7-A9
- [ ] `Vz` V7 Ajustarea manuală a extrasului de comision (cere specificația fluxului)
- [x] `Vz` V7 Celelalte tipuri de excepții din 3.7 în jurnal
- [ ] `Vz` V7 Testul de volum V7-A12
- [x] `Vz` V7 Trimiterea programată a rapoartelor (cu A4)

### 12.5 Nivel B · Achiziții

- [x] `Ach` A2 Formularele de creare (referat, `CO-MAN`, `OF-MAN`) în aplicația web
- [x] `Ach` A2 Editorul regulilor de aprobare (reguli noi, aprobator)
- [x] `Ach` A2 Grupul „Necesar și oferte” în setările a1-06
- [x] `Ach` A2 `CodePurchaseNeedLine` și `ClosePurchaseRequestLine`
- [x] `Ach` A2 PDF-ul cererii de ofertă pe furnizor
- [x] `Ach` A2 `CreatePriceListFromQuotation`
- [x] `Ach` A2 Transportul ofertei pe comanda `CF-OF`; toleranța la atribuire; instantaneul atribuirii pe fișa comenzii (toleranța `CF-OF` permisă, implicit 0, A1 decizia 11)
- [x] `Ach` A2 Evenimentele consumate de A2 (`ComandaFurnizorEmisa`, `ReceptieNIRValidata`, `UtilizatorDezactivat`, `ArticolModificat`)
- [x] `Ach` A6 Ecrane de editare: linii DVI, comerț exterior pe factură, rate vamale, dosarul de import
- [x] `Ach` A6 Refacturarea taxelor comisionarului vamal (`446 = 401`)
- [x] `Ach` A6 Legăturile DVI în legăturile Nucleului
- [ ] `Ach` A6 Importul XML al celorlalte nomenclatoare INS (cere fișierele XML)
- [x] `Ach` A7 Excepțiile A3, A4 și A6 în jurnal
- [x] `Ach` A7 Editarea criteriilor de evaluare; setările de performanță în interfață
- [x] `Ach` A7 Propunerea de termen pe variantă; livrările închise fără recepție, după vină
- [x] `Ach` A7 `FurnizorBlocat` în tabloul de bord și pe evaluare
- [x] `Ach` A7 Rapoartele „Comparație cu anul trecut”, „Termenul mediu de plată”, „Excepții pe aprobator”, „Excepții repetate”
- [x] `Ach` A7 Graficul istoricului de prețuri; filtrele și exportul rapoartelor A1–A6
- [ ] `Ach` A4.3 Verificarea UIT (`53322`), când apare marcajul e-Transport pe articol
- [x] `Ach` A7 Exportul PDF și trimiterea programată (cu A4); trimiterea evaluării furnizorului ca PDF
- [x] `Ach` A2 Costul mediu din stoc ca preț estimat pe referat
- [x] `Ach` A6 Codul NC8 moștenit de la familia de articole; datele de comerț exterior pe articol (cu A3): codul NC8 și țara de origine din `ItemTradeInfo` se propun pe factura de import (`usp_SupplierInvoiceTrade_Ensure`)

### 12.6 Nivel C · Integrări ANAF și BNR (02.14)

- [x] Specificația modulului 02.14, cu verificarea surselor ANAF în vigoare ([INTEGRARI-ANAF-BNR.md](14-integrari-anaf-bnr/INTEGRARI-ANAF-BNR.md), planul I1–I7)
- [x] e-Factura: transmiterea în SPV și starea ei (`IEInvoiceGateway`; `Vz` V5.3; Intg I2)
- [x] e-Factura primită din SPV (`Ach` A5; Intg I3)
- [x] Validarea XML cu DUKIntegrator, PDF cu XML atașat (`Fin` 2.12; Intg I4; C4-A6 cere și validatoarele reale ANAF pe server, C5-A6 și 2.15 rămân la situațiile financiare)
- [x] Validarea XML-ului UBL 381 al notei de credit (`Vz` V6; Intg I4)
- [x] Facturile din SPV care explică diferențele P300 (`Fin` 2.12; Intg I5; P300 rămâne încărcat de contabil, fiindcă ANAF nu publică API; citirea automată a CSV-urilor „P300 ETVA – detalii” așteaptă un fișier real)
- [x] e-Transport: declararea la ANAF și UIT (`Vz` V4; Intg I6; `Ach` A4.3 rămâne la Achiziții; punctul de frontieră și biroul vamal pentru transporturile UE și export încă nu vin din Vânzări)
- [ ] `Fin` 2.10 Conectarea la API-urile băncilor (PSD2), ulterior
- [ ] Verificare: schema e-Transport v2 și răspunsurile JSON ale `upload`/`stareMesaj` pe documentația oficială ANAF (decizia 19; acum din copia publică a fișierelor ANAF, `mfinante.gov.ro` nu a răspuns)
- [ ] Verificare: punctele deschise din 02.14, 9.2 (`optiuneValidare`, Java cerut de validatoare, regula `upload`/`uploadb2c`, structura răspunsurilor, formatul CSV P300)
- [ ] `Vz` V4 Punctul de frontieră și biroul vamal pe declarația e-Transport, pentru transporturile UE și export (portul le primește, Vânzările nu le trimit încă)
- [ ] e-Transport: marcajul pentru operațiunile de la art. 2 pct. 9 lit. g) și j) din OUG 41/2022 (valabilitatea UIT de 15 zile se aplică azi doar achiziției intracomunitare, tipul `10`)
- [ ] `Fin` C4 3.3 „XML-ul nevalidat nu se poate marca depus”: de confirmat față de decizia 17 (depunerea nu cere validarea DUKIntegrator)
- [ ] `Fin` C4-A6 Validarea cu validatoarele reale ANAF (Java și DUKIntegrator instalate pe server)
- [ ] `Fin` 2.12 Citirea automată a rapoartelor „P300 ETVA – detaliat” (ZIP/CSV), după confirmarea formatului

#### Decizii luate autonom (12.6)

- Intg specificația: doar OAuth pe `api.anaf.ro` (serverul nu are tokenul certificatului); porturile Vânzărilor pun cererile în coadă și răspund prin evenimente, fiindcă azi `SubmitEInvoiceHandler` ar apela ANAF în tranzacția validării (`EInvoiceUploadResult.UploadIndex` devine opțional); P300 nu are API ANAF (verificat în broșura e-TVA 2025), deci valorile rămân încărcate de contabil, iar Integrările dau facturile SPV ale perioadei; DUKIntegrator și Java le instalează clientul; cursul BNR rămâne în Nucleu. Lista completă e în specificație, secțiunea 13.
- Intg I1: schema `intg`, conexiunile OAuth cu secretele criptate (Data Protection), clientul HTTP cu limita comună și jurnalul apelurilor, jobul `intg-token-refresh`, ecranul `i1-01` ca tab în Configurare › Sistem. Seed-ul `intg` rulează înaintea Finanțelor și Vânzărilor, așa că drepturile Intg ale Contabilului-șef și Operatorului de facturare se dau din seed-urile acelor module (specificația, 8). Callback-ul OAuth e interogare care trimite comanda de salvare (decizia 11).
- Intg I2: e-Factura emisă prin coada `intg.AnafRequest` (migrarea 178, procedurile `usp_AnafRequest_*`, `usp_AnafMessage_Upsert`), portul `AnafEInvoiceGateway` pe firmă, joburile `intg-efactura-send` (la minut) și `intg-efactura-status` (la 2 minute), evenimentele `EFacturaTrimisa/Validata/Respinsa/EroareTransmitere` consumate de Vânzări pe încercare. Validarea facturii și a notei de credit pune automat cererea în coadă când portul e pornit (deciziile 14–15). Atașamentele Nucleului acceptă `.zip` (răspunsurile SPV).
- Intg I3: e-Factura primită prin jobul `intg-efactura-inbox` (la oră): lista SPV paginată pe filtrele P și R, de la `InboxSyncedUntil` minus o zi (cel mult 60 de zile), avansată doar după toate paginile (migrarea 179). Fiecare mesaj nou se descarcă o singură dată, iar ZIP-ul devine atașament. `FacturaDescarcataSPV` e consumat de Achiziții prin aceeași prelucrare ca încărcarea manuală (`InboxImporter`; dublura se ignoră), `MesajCumparatorSPV` de Vânzări (notificare). Ecranul `i2-01` e în meniul Integrări ANAF › Mesaje SPV, pe firma curentă (decizia 16).
- Intg I4: `IEInvoiceXmlTools` (serviciile publice ANAF `validare` și `transformare` FACT1/FCN) și `IDeclarationValidator` (DUKIntegrator în modul linie de comandă `-v` și `-p`, cu sintaxa verificată în `Instructiuni.txt` din kitul ANAF). Finanțele au acțiunea „Validează cu DUKIntegrator”, care răspunde `51953` fără validator; raportul și PDF-ul devin fișierele 2 și 3 ale declarației. Vânzările au „Validează la ANAF” (FCN pentru nota de credit UBL 381). Ecranul `i4-01` e Integrări ANAF › Validare XML. Validarea nu e pas al generării, iar depunerea nu o cere (decizia 17, de confirmat față de C4 3.3).
- Intg I5: `IEInvoiceSpvQueries` dă Finanțelor facturile e-Factura ale perioadei (mesajele `P` primite și `T` emise validate), cu valorile citite din ZIP-urile SPV păstrate. Lângă comparația P300 din Decont TVA, cardul „Facturile din SPV care explică diferențele” se încarcă la cerere și arată două liste: facturile primite în SPV și neînregistrate în registrul de TVA, potrivite pe CIF-ul furnizorului fără RO și pe numărul fără separatori, și facturile emise ale perioadei fără mesaj `T` (decizia 18).
- Intg I6: portul `IETransportGateway` prin Integrări. Notificarea, corecția, ștergerea, confirmarea și schimbarea vehiculului intră în coadă cu XML-ul v2, validat pe schema ANAF `schema_ETR_v2_20230126.xsd`. Joburile `intg-etransport-send` și `intg-etransport-status` încarcă declarațiile și le cer starea; UIT-ul vine la încărcare și devine valid după `stareMesaj` ok. `ETransportRaspuns` aduce codul și valabilitatea (5 zile cu ziua transportului, 15 la AIC) sau erorile. Data transportului peste 3 zile (`55501`) și datele lipsă (`55502`) închid declarația pe loc, fără ANAF. Portul are acum `IsEnabledAsync` pe firmă (decizia 19).
- Intg I7: simulatorul WireMock `build/e2e-sim/anaf` răspunde ca ANAF la OAuth (authorize cu redirect, token), e-Factura (upload, stareMesaj, descărcarea ZIP-ului cu semnătura, lista goală, validarea publică) și e-Transport (upload cu UIT, stareMesaj); `build/test-e2e.ps1` îndreaptă `Integrations:Anaf` spre el. E2E-ul `integrations-efactura.spec.ts` merge prin conexiune, autorizare, serviciul firmei și validarea facturii până la „Validată” prin joburile Worker-ului, apoi readuce firma la lucrul manual, ca celelalte teste de facturare să rămână pe răspunsul înregistrat de mână. E2E-ul a găsit un defect: `sales.usp_SalesInvoicingSettings_Get` nu întorcea nimic pentru firma fără setări salvate, iar validarea facturii cu portul pornit dădea 500. Acum procedura întoarce valorile implicite ale tabelului, ca `usp_SalesSettings_Get`, iar comportamentul e acoperit de un test SQL.

### 12.7 Nivel D · Mijloace fixe (02.15)

- [x] M1 Configurare ([plan](15-mijloace-fixe/PLAN-MIJLOACE-FIXE.md); M1.1–M1.5 făcute 08.12.2026: proiectele, schema `fa`, datele livrate, catalogul HG 2139/2004 din textul oficial, activarea pe firmă, calculatorul planului, pragul, API-ul de configurare, cheile de cont C2 pe grupă, ecranele m1-02…m1-06 și meniul)
- [ ] M2 Registru și intrări
- [ ] M3 Amortizare (contarea de către Finanțe)
- [ ] M4 Operații pe durata vieții
- [ ] M5 Ieșiri
- [ ] M6 Obiecte de inventar în folosință
- [ ] M7 Inventariere și rapoarte
- [ ] `Fin` 2.13 D406 active (`ISaftAssetsSource`)
- [ ] `Fin` 2.14 Registrul inventar: valori din Stocuri, Mijloace fixe și confirmările de sold, arhivarea PDF
- [ ] `Fin` 2.16 Casările din F40 din Mijloace fixe

### 12.8 Nivel E · Puncte care leagă mai multe module

- [ ] Actualizarea planului Stocurilor: motivul amânării S7.7 nu mai e valabil
- [ ] `Stc` S7.6 D406 stocuri (după `Fin` 1.33 și contractul `ISaftSectionProvider`)
- [ ] `Stc` S7.7 Intrastat (după A3 și nomenclatoarele din Integrări)
- [x] `Fin` 1.25 Concordanța stocurilor în închiderea lunii (`ISubledgerBalanceProvider`)
- [ ] `Vz` Marja definitivă automat, cu evenimentul de închidere a lunii din Stocuri
- [ ] `Ach` A7 Consumarea evenimentelor S4 (`RetragereValidata`, `LotStareSchimbata`)
- [ ] `Ach` A7 Nodurile din Stocuri și Finanțe pe drumul documentului

### 12.9 Nivel F · Raportare și BI, CRM

- [ ] `Vz` Vederile `vw_SalesFact`, `vw_OrderBook`, `vw_OrderLineService`, `vw_CommissionStatement`
- [ ] BI1 Configurare și catalog
- [ ] BI2 Depozit de date
- [ ] BI3 Rapoarte și analize
- [ ] BI4 Tablouri, KPI, alerte
- [ ] BI5 Bugetare
- [ ] CR1 Configurare
- [ ] CR2 Lead-uri și contacte
- [ ] CR3 Oportunități și pipeline (`OportunitateCastigata` către Vânzări)
- [ ] CR4 Activități și campanii
- [ ] CR5 Fișa 360 și rapoarte

### 12.10 Nivel G · Module fără specificație

- [ ] 02.10 POS: specificație, implementare; `Fin` 2.3 raportul Z (F1-A14)
- [ ] 02.06 WMS: specificație, implementare
- [ ] 02.07 TMS: specificație, implementare
- [ ] 02.08 Producție/MRP: specificație, implementare; `Ach` `NecesarCalculat`
- [ ] 02.09 HR și salarizare: specificație, implementare; `Fin` 2.9
- [ ] 02.11 Construcții: specificație, implementare

### 12.11 Transversal

- [ ] Teste de collation (`TST-09`): F3-A15, F4-A13, F5-A14, A2-A15, A7-A10, C1-A12, C2-A12, C3-A13, C4-A12, C5-A10
- [ ] Teste de performanță: F3-A14, F4-A11, F5-A13, C4-A9, C1-A10, V7-A12, V2-A16
- [ ] Test de proprietate F3-A1; concurență F5-A2; integrare F4-A3
- [ ] Verificare: Legea 70/2015 (plafoane de numerar) pe legislatie.just.ro
- [ ] Verificare: fișiere reale MT940 și CAMT.053 de la bănci
- [ ] Verificare: XSD-urile ANAF în vigoare pentru D300, D394, D390 și pragurile RO e-TVA
- [ ] Coliziunile de nume din OpenAPI (același punct ca A6)
- [ ] Kituri semnate cu cheile de livrare
- [ ] Bifarea listei Finanțelor după C1–C5
