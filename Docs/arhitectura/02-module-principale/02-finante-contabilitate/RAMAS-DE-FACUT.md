# ERP · 02.02 Finanțe · Ce a rămas de făcut

Inventar consemnat la cererea lui Aurelian (24.11.2026), după F1–F5.2b, ca să revenim asupra lui. Sursele: notele de implementare din
[F1](F1-CASIERIE.md), [F2](F2-BANCA.md), [F3](F3-DECONTARI.md), [F4](F4-MULTIVALUTA.md), [F5](F5-PLANIFICARE-TREZORERIE.md), secțiunile
„Rămân de făcut” din F3 și F4 și criteriile de acceptare fără test, verificate în cod la aceeași dată. Când un punct se face, se taie aici
(`~~...~~`) și se scrie pasul în nota de implementare a fazei.

## 1. Treaba din Finanțe, fără dependențe de alte module

| # | Ce | Unde e descris | Observații |
| --- | --- | --- | --- |
| 1.1 | ~~F5.3: ecranele Planificării — Propuneri de plată (f5-01), De aprobat (f5-02), Prognoză cash-flow (f5-03, grafic, tabel, scenariu prudent, instantanee, prognoză vs realizat), Sume planificate (f5-04)~~ (făcut 06.12.2026; rămân exportul Excel, lista instantaneelor și „vs realizat”, la 1.4) | F5 11 | Backend-ul e gata (F5.1, F5.2a, F5.2b) |
| 1.2 | ~~F5.3: tab-urile din Configurare › Finanțe — Reguli de aprobare a plăților (cf-09), Intervale de întârziere și Categorii de cash-flow (cf-10), Alerte de cash-flow (cf-11), setările `Fin.Forecast.*` (CollectionMode, MinSampleInvoices, HistoryMonths, AutoSnapshot)~~ (făcut 06.12.2026; categoriile rămân doar citire, fără adăugare de subcategorii) | F5 11; nota F5.2a | Setările se citesc deja din `fin.CompanySetting` |
| 1.3 | ~~Alegerea categoriei de cash-flow pe tipul de operațiune de casă și bancă (ecranul tipurilor de operațiuni)~~ (făcut 06.12.2026) | Nota F5.2b | Coloana există; tipurile livrate au categoria din seed |
| 1.4 | ~~Prognoză vs realizat: deschiderea abaterilor până la client, furnizor și document~~ (făcut 06.12.2026) | F5 4.5 pasul 3 | Cu ecranul f5-03 |
| 1.5 | ~~Scadențar (f3-04): vizualizarea Calendar, exportul Excel și „Trimite în propunere de plată”~~ (făcut 06.12.2026) | F3 „Rămân de făcut” 1 | Propunerile există acum (F5.1) |
| 1.6 | ~~Alocare (f3-03): propunerile pe combinații de facturi care dau suma plății (cel mult 5 facturi)~~ (făcut 06.12.2026) | F3 4.3 pasul 3; F3 „Rămân de făcut” 3 | — |
| 1.7 | ~~Potrivirea pe facturi a liniilor de extras: factura pe părțile liniei (alegerea din lista facturilor deschise), pasul 4 al potrivirii automate și validarea automată a încasărilor potrivite exact pe factură (`Fin.Bank.AutoValidateLevel = 2`)~~ (făcut 06.12.2026; testul de integrare trecut în Docker 07.12.2026) | F2 4.3 pasul 4; F3 „Rămân de făcut” 4 | Criteriul F2-A21 nu are încă test |
| 1.8 | ~~Potrivirea încasării unui efect comercial din extras (F2 pasul 3a) și borderoul de depunere tipărit (opțional)~~ (făcut 07.12.2026, test de integrare trecut) | F2 4.3 pasul 3a; README F3.4b | — |
| 1.9 | ~~Compensări: modificarea liniilor ciornei din ecran (acum PV-ul se reface din propunere)~~ (făcut 07.12.2026, test de integrare trecut) | README F3.4c | — |
| 1.10 | ~~`Fin.Fx.RealizeOnTreasuryOutflow`: diferența realizată la ieșirea din contul în valută, la cursul mediu ponderat (`Source = 3`)~~ (făcut 07.12.2026, test de integrare trecut; numai liniile de extras) | F4 3.4; F4 „Rămân de făcut” 2 | Oprită implicit; acum totul se regularizează la reevaluarea lunară |
| 1.11 | ~~Setarea `Fin.Advance.SettlementWorkingDays` (termenul de decontare a avansului) din ecran; acum valoarea e fixă, 3 zile lucrătoare~~ (făcut 07.12.2026, test de integrare trecut) | Nota F1.5 | — |
| 1.12 | ~~Setarea configurabilă a separării sarcinilor la aprobarea decontului; acum e mereu activă (51019)~~ (făcut 07.12.2026, test de integrare trecut) | F1 3.4 regula 5 | — |
| 1.13 | ~~PDF-ul și tipărirea registrului de casă~~ (făcut 07.12.2026, test de integrare trecut) | README F1.4 | QuestPDF e deja folosit la confirmări și compensări |
| 1.14 | ~~Importul regulilor de mapare din Excel (`ImportMappingRulesFromExcel`)~~ (făcut 07.12.2026, test de integrare trecut) | C1 6; nota C1.3 | Regulile se scriu din ecran; conturile planului alternativ se importă deja |
| 1.15 | ~~Contarea reevaluării valutare (făcut 07.12.2026, test de integrare trecut)~~ Contarea reevaluării valutare (`ReevaluareValutaraValidata` / `Stornata`): evenimentul are doar totaluri fără partener, iar 4111 / 401 cer partenerul; adaptorul trebuie să citească liniile din `fin.FxRevaluationLine` | C2 nota C2.2 | Reevaluarea rămâne în F4, fără notă |
| 1.16 | ~~Contarea efectelor comerciale (făcut 07.12.2026, test de integrare trecut)~~ Contarea efectelor comerciale (`EfectComercialModificat`) și a stornărilor de trezorerie (`DocumentTrezorerieStornat`, cu conturile notei inițiale) | C2 nota C2.2 | — |
| 1.17 | ~~Diferențele de curs fără partener (făcut 07.12.2026, test de integrare trecut)~~ Diferențele de curs fără partener (schimb valutar, transferuri; sursele 2 și 3) | C2 nota C2.2 | — |
| 1.18 | ~~Liniile de decont plătite pe o factură de furnizor (făcut 07.12.2026, test de integrare trecut)~~ Liniile de decont plătite pe o factură de furnizor (401 / 542) | C2 nota C2.2 | Restul decontului se contează |
| 1.19 | ~~Notele recurente cu sume calculate dintr-un sold (făcut 07.12.2026, test de integrare trecut)~~ Notele recurente cu sume calculate dintr-un sold (de exemplu 1/12 din soldul `471`) | C2 3.8; nota C2.4b | Șabloanele au doar sume fixe |
| 1.20 | ~~Asistentul „Împarte contul” (făcut 07.12.2026, test de integrare trecut)~~ Asistentul „Împarte contul” (analitice noi sub un cont cu rulaj, nota de reclasificare; C1-A4) | C1 3.4; nota C1b | Analiticele se creează doar sub conturi fără rulaj |
| 1.21 | ~~Recalcularea mapării ca job de fundal, vederea indexată a balanței alternative și testul de performanță C1-A10~~ (făcut 07.12.2026, teste de integrare C1-A8 și C1-A10 trecute; nota C1c) | C1 4.4, 7; nota C1b | Recalcularea rulează sincron |
| 1.22 | ~~Din machetele c2-01, c2-02, c2-04: registrul jurnal, tab-urile Document sursă / Planuri alternative / Note legate, partenerul pe linia notei manuale, efectul în planurile alternative în editor, setarea contului direct din coada De contat~~ (făcut 07.12.2026, nota C2.5e) | C2 nota C2.5a | Contul se setează din Plan de conturi și Conturi implicite; reîncercarea automată îl preia |
| 1.23 | ~~Din machetele c2-03, c2-05: modificarea condițiilor, oprirea și ștergerea unei variante, versiunile modelului cu data de la care se aplică, istoricul versiunilor, conturile pe grupe de articole și pe gestiuni, exportul Excel (modelele și variantele noi se creează din ecran din C2.5c)~~ (făcut 07.12.2026, nota C2.5f) | C2 note C2.5b, C2.5c | Liniile variantei se modifică pe loc; recontarea reface notele; o variantă greșită se ocolește cu o variantă de prioritate mai mică |
| 1.24 | ~~Din machetele c5-01, c5-02: exportul Excel și PDF al balanței și fișei, ecranul cărții mari, deschiderea notei și a documentului sursă din fișă, balanța în valută~~ (făcut 07.12.2026, nota C5a.3) | C5 nota C5a.2 | Datele sunt în API |
| 1.25 | ~~Concordanțele rămase: băncile (soldul ultimului extras), avansurile spre decontare `542`, TVA neexigibilă `4428`, stocurile (cu modulul Stocuri, prin `ISubledgerBalanceProvider`); pașii `BANK_STATEMENTS`, `FX_REVALUATION`, pașii proprii ai clientului și închiderea operativă automată~~ (făcut 07.12.2026, nota C3.1c) | C3 nota C3.1b | Concordanțele clienți, furnizori și casă rulează |
| 1.26 | ~~Soldurile lunare materializate (`AccountPeriodBalance`) la închidere și ștergerea lor la redeschidere; nota de închidere rămasă fără solduri la reînchidere (de stornat)~~ (făcut 07.12.2026, nota C3.2b) | C3 nota C3.2; C5 3.1 | Balanța citește din linii |
| 1.27 | ~~Nucleul refuză atribuirea rolului „Deblocare an” unui utilizator cu alte roluri~~ (făcut, A5: `Role.IsExclusive`, 50087); ~~șablonul „Repartizarea profitului” cu hotărârea AGA atașată; impozitul pe profit contat înainte de închiderea lui decembrie (cu C4)~~ (făcut 07.12.2026, nota C3.3b) | C3 3.6, 8; nota C3.3 | Repartizarea se face cu o notă manuală |
| 1.28 | ~~Din machetele c3-02…c3-05: pașii proprii ai clientului și confirmarea lor, linkurile din pași spre ecranul care rezolvă, raportul de închidere PDF, ecranul importului balanței de deschidere din Excel, pașii anului cu datele lor~~ (făcut 07.12.2026, notele C3.1c și C3.5b) | C3 nota C3.5 | API-urile există |
| 1.29 | ~~Registrul de TVA pentru deconturile de cheltuieli (furnizorul pe linie), cota de deducere limitată, statusul e-Factura pe rând~~ (făcut 07.12.2026, nota C4.1b) | C4 nota C4.1 | Facturile de vânzare și de furnizor se înregistrează |
| 1.30 | ~~Evenimentele `ObligatieFiscalaCreata` (F2 propunere de OP) și `DeclaratieDeVerificat` (notificarea Contabilului șef), `DeclaratieGenerata`; închiderea obligației la plată (`PlataInregistrata`); rândurile manuale cu motiv (51945, 51946); declarațiile rectificative (Kind 2, starea Înlocuită)~~ (făcut 07.12.2026, nota C4.2b) | C4 nota C4.2 | Obligația și suma planificată se scriu la depunere |
| 1.31 | ~~Tabelul versionat `TaxFormRowMapping` în locul mapării din cod (`D300Layout`); D300: rândurile de regularizări, prorata, soldul de rambursat reportat din decontul anterior, opțiunea de rambursare; comparația D300 cu nota de regularizare a TVA ca pas blocant al închiderii (C3 3.5)~~ (făcut 07.12.2026, nota C4.3b) | C4 nota C4.3 | Totalurile D300 = nota de regularizare (testul C4-A2) |
| 1.32 | ~~D394: completitudinea seriilor și plajelor de facturi emise, secțiunile pentru persoane fizice, bonuri fiscale, regimuri speciale și facturi anulate; D390: corecțiile pentru perioade anterioare~~ (făcut 07.12.2026, nota C4.4b) | C4 nota C4.4 | Secțiunile L, V, A, C și codurile L, S, A, P se calculează |
| 1.33 | ~~D406: secțiunea `Payments` (încasările și plățile F1, F2), articolele pe liniile facturilor, generarea în job Hangfire cu progres, împărțirea fișierelor mari pe segmente, descărcarea fișierului în flux~~ (făcut 07.12.2026, nota C4.5b) | C4 nota C4.5 | Registrul, nomenclatoarele și facturile se scriu în flux |
| 1.34 | ~~Impozitul pe profit: XML-ul D100 și D101, ecranul setărilor regimului și cotei (sau preluarea lor din Nucleu, cu dată de vigoare), regulile de limită livrate și versionate (ajutoare sociale 5% din salarii, sponsorizarea 0,75% / 20%), pierderea fiscală preluată din D101 anterioare, detalierea rândurilor până la note, condițiile de microîntreprindere~~ (făcut 07.12.2026, nota C4.6b) | C4 nota C4.6 | Fișa, nota și D100 se calculează; limitele în afara protocolului sunt rânduri manuale |
| 1.35 | ~~Din machetele c4-01…c4-05: calendarul pe firmele grupului și exportul Excel, încărcarea recipisei PDF din ecran, facturile care explică diferențele P300, detalierea rândurilor D300 și a fișei de impozit până la note, lista conturilor nedeductibile cu tratamentul lor, avertismentul documentelor care așteaptă redeschiderea lunii~~ (făcut 07.12.2026, nota C4.7b) | C4 nota C4.7 | API-urile există |
| 1.36 | ~~Rapoartele definite: coloanele configurabile (`ReportColumn`: luni, dimensiuni, firme), detalierea unei celule până la conturile care au contribuit și fișa contului, exportul~~ (făcut 07.12.2026, nota C5.1b) | C5 nota C5.1 | Rularea are perioada curentă și pe cea de comparație |
| 1.37 | ~~Situațiile financiare: toate rândurile modelelor MF, corelațiile oficiale, F30 și F40, formularele pe categoria entității și confirmarea categoriei, rândurile manuale cu motiv, XML-ul prin Integrări (C5-A6), consumatorul C3 al `SituatiiFinanciareDepuse` (propunerea de blocare a anului)~~ (făcut 07.12.2026, nota C5.2b; validatorul ANAF rămâne cu Integrări) | C5 nota C5.2 | F10, F20, echilibrul și depunerea funcționează |
| 1.38 | ~~Balanța de grup: exportul în formatul companiei-mamă (Excel sau raport definit pe coloane de firme), documentele care explică diferențele intra-grup, anul financiar diferit de cel calendaristic la firmele grupului~~ (făcut 07.12.2026, nota C5.4b) | C5 nota C5.4 | Rularea, eliminările și diferențele se calculează |

## 2. Depinde de alte module sau de Nucleu

| # | Ce | Așteaptă | Unde e descris |
| --- | --- | --- | --- |
| 2.1 | ~~Notificările: casierul și contabilul la ziua de casă lăsată deschisă, aprobatorii propunerilor (și reamintirea după 24 de ore), rolul din regula de alertă la `AlertaCashFlow`, Administratorul când rolul aprobator e gol~~ (făcut 06.12.2026: `ProposalApprovalNotifier` + `ProposalReminderJob`) | Notificările din Nucleu (00) | F1 4.2; F5 4.2, 4.6; nota F5.2b |
| 2.2 | ~~PDF-ul semnat al registrului atașat zilei de casă; atașarea bonurilor la decont~~ (făcut 07.12.2026, notele F1.4, F1.5) | Folosirea `IAttachmentStore` din Nucleu (există) | README F1.4, F1.5 |
| 2.3 | Raportul Z din POS: o singură dispoziție de încasare la evenimentul livrat de două ori (`ICashDocumentWriter`), criteriul F1-A14 | Modulul POS | Nota F1.3 |
| 2.4 | ~~Plata prin angajat (partida de tip 10, din decont)~~ (făcut 07.12.2026, nota F3.2) | Facturile de furnizor din Achiziții | Nota F3 |
| 2.5 | ~~Trecerea calculului de penalități în „Facturat”~~ (făcut 07.12.2026, nota F3.4e; V5 5.2) | Factura de penalități din Vânzări | README F3.4f |
| 2.6 | ~~Rolul livrat „Agent de vânzări”~~ (făcut 07.12.2026, nota F3.1; F3 8) | Modulul Vânzări | Nota F3.1 |
| 2.7 | ~~Exportul Excel din Reevaluare valutară, Diferențe de curs, Poziția valutară (f4-01…f4-03)~~ (făcut 07.12.2026, nota F4.4b) | Exporturile din Raportare | F4 „Rămân de făcut” 1 |
| 2.8 | ~~Comparația automată a soldurilor inițiale importate cu balanța de pornire~~ (făcut 07.12.2026, nota F3.4f) | Partea contabilă (C1–C5) | README F3 |
| 2.9 | Sumele planificate de salarii și taxe înlocuite de partide reale | HR și partea contabilă | F5 3.5 |
| 2.10 | Conectarea directă la API-urile băncilor (PSD2 / corporate) | Integrare 02.xx, ulterior | F2 |
| 2.11 | Partea contabilă a modulului: C1 Planuri de conturi, C2 Modele de contare și note, C3 Închideri, C4 Declarații, C5 Rapoarte | Fazele C1–C5 | [C1](C1-PLANURI-DE-CONTURI.md)…[C5](C5-RAPOARTE.md) |
| 2.12 | Declarațiile prin Integrări: XML-ul validat cu DUKIntegrator (51953 la lipsă), PDF-ul cu XML-ul atașat, descărcarea P300 din SPV (`P300Descarcat`) și facturile din e-Factura care explică diferențele; criteriul C4-A6 | Modulul Integrări (02.14) | C4 nota C4.3 |
| 2.13 | D406 active (anual) și D406 stocuri (la cerere), prin `ISaftAssetsSource` și `ISaftStockSource` | Mijloace fixe, Stocuri | C4 nota C4.5 |
| 2.14 | Registrul inventar: valorile de inventar din listele de inventariere (Stocuri, Mijloace fixe) și din confirmările de sold (F3), elementele pe gestiune și pe mijloc fix, arhivarea PDF-ului în atașamentele Nucleului | Stocuri, Mijloace fixe, Nucleu (atașamente) | C5 nota C5.3 |
| 2.15 | Situațiile financiare prin Integrări: antetul complet al XML-ului S1002 / S1003 / S1005 (CAEN, județul, forma de proprietate, administratorul, întocmitorul, auditul, bifa aprobării; acum se completează în PDF-ul ANAF), validarea cu validatorul ANAF, criteriul C5-A6 | Modulul Integrări (02.14) | C5 nota C5.2b |
| 2.16 | Situațiile financiare: ~~casările din F40 din Mijloace fixe~~ (făcut în 02.15 M7.5, funcția `DC`); numărul mediu de salariați din F30 (acum manual cu motiv) și criteriul categoriei pe salariați din HR | Mijloace fixe, HR | C5 nota C5.2b |

## 3. Criterii de acceptare fără test

| # | Criteriu | Ce cere | Tip |
| --- | --- | --- | --- |
| 3.1 | F3-A1 | Soldul partenerului din partide = sold inițial + facturi − plăți, pe 10.000 de documente generate aleator | Test de proprietate |
| 3.2 | F3-A14 | Soldul unui partener pe 1.000.000 de partide în p95 sub 200 ms | Performanță |
| 3.3 | F4-A11 | Reevaluarea a 200.000 de partide: generare sub 2 minute, validare sub 30 de secunde | Performanță |
| 3.4 | F5-A13 | Prognoza zilnică pe 92 de zile, 100.000 de partide deschise, sub 3 secunde | Performanță |
| 3.5 | F3-A15, F4-A13, F5-A14 | Procedurile F3, F4, F5 pe baza case sensitive creată pe un server cu alt collation decât baza (`SQL_Latin1_General_CP1_CS_AS`; serverele case insensitive nu se folosesc, 08 D33) (`TST-09`) | Collation |
| 3.6 | F4-A3 | Factura în valută plătită în trei tranșe, cu o reevaluare între ele, se închide cu `OpenAmountRon = 0`, iar diferențele realizate + reevaluarea dau diferența totală | Integrare (scenariul e acoperit parțial de testele F4, fără trăsătura criteriului) |
| 3.7 | F2-A21 | Validarea automată a încasării potrivite exact pe factură | Integrare, cu punctul 1.7 |
| 3.8 | F1-A14 | Raportul Z din POS, idempotent | Integrare, cu punctul 2.3 |
| 3.9 | F5-A2 | Factura într-o singură propunere activă, verificat și cu salvări simultane (acum secvențial, prin indexul unic) | Concurență |
| 3.10 | C4-A9 | D406 pentru o lună cu 2 milioane de linii în sub 15 minute și cel mult 1 GB memorie (scrierea e deja în flux și paginată) | Performanță |

## 4. Verificări externe

| # | Ce | Unde e descris |
| --- | --- | --- |
| 4.1 | Data și forma în vigoare a Legii 70/2015 (plafoanele de numerar) — de verificat pe legislatie.just.ro | F1, cerințe legale |
| 4.2 | Fișiere reale de extras (MT940, CAMT.053) de la bănci; testele folosesc fișiere construite după specificațiile publice | F2, TBD |
| 4.3 | Numerele de rând și spațiul de nume ale XML-ului D300 (`D300Layout`, `D300XmlGenerator`), structura XML D394 și D390 (`InformativeXmlGenerator`) față de XSD-ul ANAF în vigoare; D406 lunar față de schema SAF-T v2.4.9 (verificată în 02.15 M7.6 pentru D406 active: antetul lunar nu are încă `Contact` și `BankAccount`, iar secțiunile obligatorii `UOMTable`, `AnalysisTypeTable`, `MovementTypeTable`, `Owners`, `Assets`, `MovementOfGoods` lipsesc; spațiul de nume țintă al schemei publicate este `d406t`, al fișierelor aplicației `d406`, confirmat corect de DUK la 13.12.2026); D406 lunar cu DUKIntegrator: `CustomerID`/`SupplierID` scriu codul intern al partenerului, iar DUK cere la D406 active formatul „00”/„01”/„02” + cod (de verificat și la lunar, C4 nota C4.6c); pragurile RO e-TVA din 2026 (5.000 lei și 20%) | C4 nota C4.3 |
| 4.4 | Situațiile financiare față de XSD-ul ANAF și ordinul anual: spațiul de nume `mfp:anaf:dgti:s100x:declaratie:v15`, eticheta rândului 33j din F20 (acum zero), împărțirea conturilor 348 / 508 / 609 / 2675* pe rânduri; numerotarea F40 (ordinul MF rd. 01–56, structura ANAF rd. 1–53) — F40 intră în XML după confirmare; împărțirea „până la / peste un an” e convenție pe grupe de conturi (decizia P1.37) | C5 nota C5.2b |
| 4.5 | D100 cu DUKIntegrator: antetul nu are declarantul, codul bugetar și numărul de evidență, iar scadența e scrisă z.l.aaaa; de aliniat la structura ANAF în vigoare ca D101 (setările declarantului există de la C4.6c) | C4 nota C4.6c |

## 5. Corecturi de documentație făcute la inventar

- F4, nota F4.2b: `Fin.Fx.BlockAllocationsInRevaluedMonth` e implementată (în F4.4, din ecranul de setări cf-08), nu „încă neimplementată”.
- F3, nota F3.1: alocarea între monede diferite nu mai e refuzată din F4 (cursul încrucișat); codul 51418 rămâne pentru monede diferite fără curs încrucișat și pentru compensările cu partide în altă monedă decât procesul-verbal.
