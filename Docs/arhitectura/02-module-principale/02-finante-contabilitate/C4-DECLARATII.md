# ERP · 02.02 Contabilitate · C4 Declarații

15 noiembrie 2026 · Aurelian · **✓ Validat (15.11.2026)**, cu ecranele și toate cele 7 decizii. Pornește de la deciziile deja luate în C1–C3: TVA-ul are cota și categoria pe fiecare componentă contată (C2), conturile au contul standard SAF-T (C1), iar nota de regularizare TVA de la închiderea lunii trebuie să fie egală cu D300 calculat aici (C3).

A patra din cele 5 sub-părți ale părții contabile a modulului 02.02 Finanțe și contabilitate (schema SQL `fin`, prefix de cod `Erp.Finance`). Acoperă registrul de TVA și jurnalele de vânzări și cumpărări, decontul de TVA (D300) și comparația cu decontul precompletat RO e-TVA (P300), declarațiile informative D394 și D390, fișierul SAF-T (D406), impozitul pe profit (fișa de calcul, D100 trimestrial, D101 anual), impozitul microîntreprinderii, calendarul declarațiilor, rectificativele și legătura cu plățile. Documente părinte: [02 Module principale](../MODULE_PRINCIPALE.md), [02.01 Nucleu](../01-nucleu/NUCLEU.md), partea financiară [F1](F1-CASIERIE.md)–[F5](F5-PLANIFICARE-TREZORERIE.md), [C1](C1-PLANURI-DE-CONTURI.md), [C2](C2-MODELE-DE-CONTARE-SI-NOTE.md), [C3](C3-INCHIDERI.md). Principii: [01 Scop și principii](../../01-scop-si-principii/SCOP_SI_PRINCIPII.md) (P1–P10). Reguli de cod: [Bune practici (SQL și cod)](../../bune-practici/BUNE_PRACTICI.md), referite prin identificator.

**Ce trebuie știut înainte de citire (context autonom, pentru oameni și pentru Copilot / Claude Code):**

- Produs ERP licențiat, instalat on-premise, o bază SQL Server per grup de firme, collation `Latin1_General_100_CS_AS_SC_UTF8` (case sensitive, `SQL-21`). Monolit modular .NET 10 + MediatR; Dapper și proceduri stocate, **fără EF Core sau alt ORM**. Fără componente plătite.
- Declarațiile sunt **pe firmă**. Periodicitatea (lunar, trimestrial) și regimul (plătitor de TVA, TVA la încasare, impozit pe profit sau microîntreprindere) vin din datele firmei în Nucleu, cu dată de la care se aplică.
- **C4 calculează și generează; modulul Integrări (02.14) vorbește cu ANAF.** C4 produce datele declarației și cere Integrărilor fișierul XML după schema ANAF, validarea și, unde există, descărcarea din SPV (P300). Schemele XML și versiunile formularelor se livrează cu actualizările produsului.
- Formularele ANAF se schimbă des (rânduri noi, cote noi). Tot ce ține de un formular (rânduri, reguli de calcul, schema) e **versionat pe dată**: o declarație se calculează cu versiunea formularului în vigoare pentru perioada ei (P6).
- Cotele de TVA din exemple sunt cele în vigoare în 2026: 21% standard și 11% redusă.
- Rotunjirea se face doar prin `IPrecisionService` (P7, `NET-14`): sumele din declarații se rotunjesc la leu întreg doar la generarea formularului, după regula ANAF; registrul de TVA rămâne la 2 zecimale.
- **Ce NU face C4**: nu face notele contabile (C2), nu închide lunile (C3), nu face balanța și situațiile financiare (C5), nu calculează salariile și declarația D112 (HR).

## 1. Scop și perimetru

| Zonă | Ce face C4 | Ce NU face (și cine face) |
| --- | --- | --- |
| Registrul de TVA | Un rând pe document, cotă și tip de operațiune, scris la contare; sursa unică pentru jurnalele de TVA și toate declarațiile de TVA | Calculul TVA-ului pe document (modulul sursă) |
| Jurnale de TVA | Jurnalul de vânzări și jurnalul de cumpărări, pe lună, în forma cerută de Codul fiscal | — |
| D300 și RO e-TVA | Decontul de TVA; preluarea decontului precompletat P300 și explicarea diferențelor | Descărcarea P300 din SPV (Integrări) |
| D394, D390 | Declarația informativă pentru operațiunile din țară și declarația recapitulativă pentru cele intracomunitare | — |
| D406 SAF-T | Fișierul lunar sau trimestrial (registru, parteneri, facturi, plăți), cel anual pentru active și cel la cerere pentru stocuri | Datele de active (Mijloace fixe) și de stoc (Stocuri), cerute prin contract |
| Impozit pe profit | Fișa de calcul trimestrială și anuală, nota de impozit, D100 trimestrial, D101 anual | Repartizarea profitului (C3 și C2) |
| Impozitul microîntreprinderii | Baza (veniturile), cota, D100 | — |
| Calendar și depunere | Termenele fiecărei firme, starea fiecărei declarații, fișierele, recipisele, rectificativele, obligațiile de plată trimise spre Planificare (F5) | Semnarea și depunerea pe portalul ANAF (utilizatorul, decizia 1) |

## 2. Model de domeniu

```
 Eveniment contat de C2 (componente Net și Vat, cu cotă și categorie)
          │  în aceeași tranzacție cu nota
          ▼
 VatEntry (document · cotă · tip de operațiune · bază · TVA · dată de exigibilitate)
          │                         ▲
          │                         └─ încasări și plăți cu TVA la încasare (F3) → rânduri de exigibilitate
          ▼
 Jurnale de TVA ──► TaxReturn D300 ──► comparație cu P300 (RO e-TVA)
                 ├► TaxReturn D394, D390
                 │
 JournalLine (C2) + parteneri + documente ──► TaxReturn D406 (SAF-T)
 Balanța (conturi 6, 7, TaxTreatment) ──► ProfitTaxComputation ──► TaxReturn D100, D101
                                                                    │
 TaxReturn ──► TaxReturnFile (XML, PDF, recipisă) ──► TaxObligation (sumă, scadență) ──► F5
```

Reguli de business ale modelului:

1. **O singură sursă pentru TVA.** Jurnalele de TVA, D300, D394, D390 și secțiunile de TVA din SAF-T se calculează din același registru (`VatEntry`), nu fiecare din altă parte. Registrul se scrie de C2, în aceeași tranzacție cu nota contabilă, deci nu poate diferi de conturile `4426`, `4427`, `4428` (decizia 2).
2. **Tipul de operațiune decide rândul din declarație.** Fiecare rând din registru are un tip de operațiune fiscală (`VatOperationType`, 3.2), din care rezultă rândul D300, secțiunea D394, codul D390 și codul de taxă SAF-T. Nicio declarație nu ghicește rândul din cont.
3. **Exigibilitatea decide perioada.** Un rând intră în declarația lunii în care TVA-ul devine exigibil: data facturii, de regulă; data încasării sau a plății, pentru TVA la încasare (F3, 3.7).
4. **Fișierul final se generează doar pe o lună închisă** (C3), ca cifrele declarate să nu se mai schimbe. Calculul în ciornă se poate face oricând (decizia 3).
5. **Rândurile calculate nu se editează.** Rândurile care vin din registru nu au câmp de editare; o corecție se face prin document sau notă. Doar rândurile pur declarative (pro-rata, regularizări cerute de lege, sume din perioade anterioare) se completează manual, cu motiv (decizia 4).
6. **O declarație depusă nu se modifică.** Corecția e o declarație rectificativă, legată de cea inițială, cu diferențele afișate.
7. **Fiecare declarație cu sumă de plată creează o obligație de plată** cu scadența legală, trimisă în Planificare (F5) ca sumă planificată (decizia 7).

## 3. Entități, documente și ciclul lor de viață

Convențiile de coloane, tipuri și chei sunt cele din F1, secțiunea 3.

### 3.1 Registrul de TVA (`VatEntry`)

| Câmp | Reguli |
| --- | --- |
| `CompanyId`, `EntryId` (nota din C2), `SourceDocumentType`, `SourceDocumentId`, `DocumentNumber`, `DocumentDate` | Legătura cu documentul și cu nota. `EntryId` lipsește numai la rândul fără TVA al unui document care nu are nimic de contat: declarația vamală scutită și fără taxe (R211) |
| `Direction` | 1 Livrare (vânzare), 2 Achiziție |
| `PartnerId`, `PartnerFiscalCode`, `PartnerCountryCode`, `PartnerName` | Copiate la data documentului (datele declarate nu se schimbă dacă partenerul se modifică mai târziu) |
| `OperationTypeCode` | Tipul de operațiune fiscală (3.2) |
| `VatRateCode`, `VatRatePercent` | Cota (din nomenclatorul Nucleului, cu data de vigoare) |
| `BaseRon`, `VatRon`, `BaseCurrency`, `CurrencyCode` | Baza și TVA-ul; în valută pentru operațiunile intracomunitare |
| `ExigibilityDate`, `PeriodYear`, `PeriodMonth` | Perioada declarației (regula 3) |
| `IsVatOnCollection`, `ParentVatEntryId` | Pentru TVA la încasare: rândul facturii are TVA-ul neexigibil; fiecare încasare sau plată creează un rând copil cu partea exigibilă, pe aceeași cotă (F3 3.7, R207). Rândul fără TVA și factura cu total 0 sunt exigibile la data facturii |
| `DeductionPercent` | 100 implicit; mai puțin pentru cheltuielile cu deducere limitată (de exemplu 50% la autoturisme) |
| `DeductibleVatRon` | TVA-ul dedus al rândului facturii de furnizor sau al declarației vamale (R211), exact cât trece nota pe `4426` (pe `4428` la TVA la încasare), cu semnul rândului (R209). NULL: TVA-ul dedus iese din `DeductionPercent` (deconturile de cheltuieli); la vânzări nu se completează |
| `IsReversal` | Rândurile stornate (storno în roșu, cu semn) |
| `EInvoiceStatus` | Pentru comparația cu RO e-TVA: factura e în e-Factura (trimisă sau primită) sau nu |

Rândurile se scriu de C2 din componentele `Net` și `Vat` ale evenimentului (C2, 3.1): pentru fiecare combinație cotă × categorie × tip de operațiune, un rând. Tipul de operațiune se determină din categorie, sensul documentului, țara și tipul partenerului, tipul articolului (bunuri sau servicii) și marcajele documentului (taxare inversă, import, regim special).

**Factura de furnizor (R209, 29.12.2026).** Rândurile ei nu ies din componentele notei: marfa recepționată cu NIR se contează prin `408` și `4428`, iar imobilizările și TVA-ul nedeductibil nu au baza în componente. Achizițiile trimit în `FacturaFurnizorValidata.VatLines` TVA-ul adunat din linii, pe tip de operațiune și cotă: baza, tot TVA-ul și TVA-ul dedus. Jurnalul de cumpărări, D300 și D394 citesc numai de acolo.

- Înaintea notei se verifică: baza plus TVA-ul datorat furnizorului (fără taxarea inversă) = totalul facturii, iar TVA-ul dedus = TVA-ul pe care nota îl trece pe `4426` sau `4428`. La diferență, factura nu se contează; intră în „De contat” cu sumele care diferă.
- Evenimentul fără `VatLines` (validat înainte de această versiune și necontat încă) intră și el în „De contat”, cu îndrumarea din mesaj. Facturile deja contate nu se recalculează.
- Tipul `A-S0`, propus de Achiziții pentru cota de 0% în țară, devine `A-AE` (cota din categoria `AE`) sau `A-NOD`; pe documentul cu regularizare de TVA, rândurile sunt `A-REG`.
- TVA la încasare amână numai rândurile cu TVA dedus care nu sunt cu taxare inversă (Codul fiscal art. 282 alin. (6)); celelalte sunt exigibile la data facturii. La client, la fel: rândurile fără TVA (scutit, taxare inversă, export) nu se amână.
- **Partea exigibilă vine pe cote din decontare (R207, F3 3.7).** Evenimentul `TvaLaIncasareExigibil` aduce în `Components` baza, TVA-ul și TVA-ul dedus pe fiecare tip de operațiune și cotă, iar registrul scrie câte un rând copil pe rândul cu aceeași cheie. O cheie care lipsește din rândurile documentului oprește contarea (51866). Documentul fără niciun rând amânat (de exemplu factura ignorată în „De contat”) nu are ce primi: nota `4428` → `4427` / `4426` se scrie, fără rând în registru, ca și factura lui. Nota de credit are cheia facturii ei: procentul cotei se ia de pe linie (`VatRatePercent`), nu de la data notei, iar la două coduri cu același procent fiecare are TVA-ul liniilor lui. Partidele create înainte de R207 nu au rânduri pe cote, iar evenimentul lor nu are `Components`: pentru ele rămân regulile marcate mai jos cu „la partidele fără cote”.
- La partidele fără cote, la plată, fiecare rând ajunge la aceeași parte din bază, din TVA și din TVA-ul dedus; restul de rotunjire rămâne pe rândul cu TVA-ul dedus cel mai mare.
- La partidele fără cote, notele de credit ale facturii cu TVA la încasare țin de ea: când nu mai rămâne TVA neexigibil, tot restul rândurilor facturii și ale notelor ei devine exigibil, indiferent ce l-a epuizat: plata care închide factura sau nota al cărei TVA ajunge la neexigibilul rămas ori îl depășește. Nota care îl ia exact nu face nimic exigibil; evenimentul ei are sumele 0 (F3 3.7) și cere numai recalcularea, inclusiv când nota a fost contată cu „Contează acum” înainte să aibă partidă. La sfârșit registrul are exact documentele, și când nota e pe altă cotă sau cu altă deducere. Partea exigibilă se socotește din starea documentelor, nu din ordinea evenimentelor, deci desfacerea unei plăți dă înapoi exact ce a adus ea. Exemplu: factura 100 + 21 (21%) și 100 + 11 (11%), nota pe toată linia de 11%, apoi plata restului de 121: în luna plății, 100 + 21 și 100 + 11 de pe factură și −100 − 11 de pe notă.
- La client și la furnizor, TVA-ul devenit exigibil se contează numai după factură și notele ei de credit. Cât una dintre ele așteaptă în „De contat” sau în outbox, evenimentul lui intră și el în „De contat”, cu numărul documentului așteptat, și se reia singur (C2 4.4). Altfel, rândul din registru al facturii n-ar exista încă, iar partea exigibilă s-ar pierde.
- La client și la furnizor, evenimentul fără TVA exigibil (plata după ce nota l-a epuizat sau cu suma prea mică, nota care l-a luat exact) nu are notă contabilă și nu rămâne în „De contat”. Baza plății intră în registru, pe rândurile cotelor; la partidele fără cote, la client, legată de nota facturii, iar la furnizor, rândurile se socotesc din starea documentelor. În luna închisă așteaptă redeschiderea, ca orice contare.
- Rândul fără bază și fără TVA, numai cu TVA dedus (avansul regularizat cu altă deducere decât a facturii finale), corectează deducerea din D300; în D394 nu se declară și nu se numără.
- Exemplu: NIR 10 × 10,00 și factura lui, 100 + 21: nota e `408` = `401` 121 și `4426` = `4428` 21, iar jurnalul are un rând `A-S21` cu baza 100, TVA 21, dedus 21.

**Declarația vamală (R211, 29.12.2026).** TVA-ul de import intră în jurnalul de cumpărări, în D300 și în închiderea lunii din DVI, nu din factura furnizorului extern:

- Achizițiile trimit în `DVIValidat` și `DVIStornat` (`Accounting.InvoiceVatLines`) câte un rând pe linia declarației: tipul de operațiune, cota, baza TVA din DVI (valoarea în vamă plus taxele) și TVA-ul, dedus integral. Tipul vine din modul de plată: `A-IMP-AM` la certificatul de amânare, `A-IMP-S21` sau `A-IMP-S11` la TVA-ul plătit în vamă, `A-IMP-E` pe linia fără TVA. Stornarea trimite aceleași rânduri cu semn opus; Finanțele inversează numai ce au scris (C2 4.2).
- Factura furnizorului extern (`A-IMP`, TVA 0) rămâne în jurnal, dar nu are rând în D300: baza importului e cea din DVI, iar cu factura alături s-ar declara de două ori.
- Înaintea notei se verifică: TVA-ul rândurilor = TVA-ul pe care nota îl trece pe `4426`. La diferență sau la un eveniment fără rânduri (declarația validată înainte de această versiune și necontată încă), declarația intră în „De contat”, cu îndrumarea din mesaj. Declarațiile deja contate nu se recalculează.
- Importul scutit și fără taxe vamale nu are nimic de contat, deci nici notă, dar baza lui intră în jurnal și în D300. În luna închisă așteaptă în „De contat”, ca orice contare.
- Exemplu: valoarea în vamă 1.000 lei, taxa 100, TVA 21% din 1.100 = 231. Plătit în vamă: `4426` = `446` 231, jurnalul are `A-IMP-S21` 1.100 + 231, iar D300 rândul cotei de 21% la deductibilă. Cu certificat de amânare: `4426` = `4427` 231, jurnalul are `A-IMP-AM` 1.100 + 231, iar D300 aceleași sume la colectată și la deductibilă.

### 3.2 Tipuri de operațiuni fiscale (`VatOperationType`)

Nomenclator livrat, versionat pe dată, needitabil de client (vine cu actualizările). Exemple:

| Cod | Operațiune | D300 | D394 | D390 | SAF-T |
| --- | --- | --- | --- | --- | --- |
| `L-S21` | Livrare în țară, cota 21% | Rândul livrărilor cu cota standard | Secțiunea L (livrări) | — | Codul de taxă pentru 21% |
| `L-S11` | Livrare în țară, cota 11% | Rândul cotei reduse | L | — | 11% |
| `L-IC` | Livrare intracomunitară scutită (art. 294 alin. 2) | Rândul livrărilor intracomunitare | — | `L` | Scutit cu drept de deducere |
| `L-AE` | Livrare în țară cu taxare inversă (art. 331) | Rândul taxării inverse | V | — | Taxare inversă |
| `L-EXP` | Export | Rândul exporturilor | — | — | Scutit |
| `A-S21`, `A-S11` | Achiziție în țară | Rândurile TVA deductibile | A (achiziții) | — | 21%, 11% |
| `A-IC-B`, `A-IC-S` | Achiziție intracomunitară de bunuri, de servicii (taxare inversă) | TVA colectată și deductibilă, pe rândurile lor | — | `A`, `P` | Taxare inversă |
| `A-AE` | Achiziție în țară cu taxare inversă | TVA colectată și deductibilă | C | — | Taxare inversă |
| `A-IMP` | Import: factura furnizorului extern, fără TVA | Niciun rând (baza și TVA-ul vin din DVI; R211) | — | — | Import |
| `A-IMP-AM` | Import cu certificat de amânare de la plata TVA în vamă (Codul fiscal art. 326 alin. (4)-(5)), din DVI | TVA colectată și deductibilă, pe rândurile importului cu taxare inversă (7 și 22, OPANAF 174/2026) | — | — | Taxare inversă |
| `A-IMP-S21`, `A-IMP-S11` | Import cu TVA plătit în vamă, din DVI (cotele vechi, `A-IMP-S19`, `-S9`, `-S5`, până la 31.07.2025) | Rândul TVA deductibile al cotei | — | — | 21%, 11% |
| `A-IMP-E` | Import scutit de TVA, din DVI | Numai baza, pe rândul achizițiilor scutite sau neimpozabile | — | — | Scutit |
| `A-NOD` | Achiziție fără drept de deducere | Numai baza, pe rândul achizițiilor scutite sau neimpozabile (rândul nu are câmp de taxă: schema ANAF `d300_v12_11022026.xml`, citită la 29.12.2026); TVA-ul nededus rămâne în jurnal | A | — | Nedeductibil |

Rândurile exacte ale formularelor sunt în `TaxFormRowMapping` (versiunea formularului × tipul de operațiune × coloană), livrată cu produsul. Tabelul de mai sus e doar ilustrativ; codul nu presupune numere de rând. Rândul 22 repetă rândul 7 (OPANAF 174/2026, anexa 2), deci serviciile intracomunitare (`A-IC-S`) și importul cu certificat de amânare sunt pe amândouă; până la R211 `A-IC-S` era greșit pe 21, rândul regularizărilor.

### 3.3 Declarație (`TaxReturn`)

| Câmp | Reguli |
| --- | --- |
| `CompanyId`, `FormCode`, `FormVersion` | `D300`, `D394`, `D390`, `D406`, `D406A` (active), `D406S` (stocuri), `D100`, `D101`; versiunea în vigoare pentru perioadă |
| `PeriodYear`, `PeriodFrom`, `PeriodTo` | Lună, trimestru, semestru sau an |
| `Kind`, `CorrectsReturnId` | 1 Inițială, 2 Rectificativă (legată de cea pe care o corectează) |
| `Status` | 1 Ciornă, 2 Verificată, 3 Generată (XML valid), 4 Depusă, 5 Înlocuită (de o rectificativă) |
| `DueDate` | Termenul legal, din calendarul fiscal (3.7) |
| `CalculatedAt`, `CalculatedBy`, `CalculationHash` | La generare se verifică faptul că datele nu s-au schimbat de la calcul |
| `SubmittedAt`, `SubmittedBy`, `RegistrationNumber`, `UploadIndex` | Din recipisa ANAF |
| `AmountDue`, `AmountRefundable` | Suma de plată sau de rambursat (D300, D100) |

**Linii** (`TaxReturnLine`): `RowCode`, `Column` (bază, TVA, sumă), `CalculatedValue`, `ManualValue`, `ManualReason`, `SourceQuery` (cum s-a calculat, pentru detaliere). Pentru D394, D390 și D406 liniile sunt mii de rânduri pe partener sau pe document; ele stau în tabele proprii (`TaxReturnPartnerLine`, iar D406 direct în fișier), nu în `TaxReturnLine`.

**Fișiere** (`TaxReturnFile`): XML-ul generat, raportul validatorului, PDF-ul cu XML-ul atașat, recipisa. Stocate prin atașamentele Nucleului, cu păstrare 10 ani (02.01).

Ciclul de viață:

```
 Ciornă ──(verifică)──► Verificată ──(generează XML, lună închisă)──► Generată ──(recipisă)──► Depusă
   ▲                                                                                          │
   └──────────── recalculare (datele s-au schimbat) ◄─────────────────────────────────────────┤
                                                                       rectificativă nouă ◄───┘ (Înlocuită)
```

### 3.4 D300 și RO e-TVA

- D300 se calculează din registrul de TVA al perioadei (regula 1), pe rândurile versiunii de formular. TVA-ul dedus al facturii de furnizor e cel de pe rând (`DeductibleVatRon`), egal cu cel din `4426`; la celelalte achiziții iese din procentul de deducere. Soldul de TVA de rambursat din perioada anterioară vine din D300 depus anterior.
- La închiderea lunii, C3 compară nota de regularizare (`4427`, `4426` → `4423` / `4424`) cu D300; diferența blochează închiderea (C3, 3.5).
- **RO e-TVA**: Integrări descarcă decontul precompletat P300 din SPV; C4 îl compară rând cu rând cu D300. Diferențele peste pragul legal (în 2026: cel puțin 20% și cel puțin 5.000 lei) sunt marcate; utilizatorul scrie explicația pe fiecare, pentru eventuala notificare de conformare. C4 arată și facturile care explică diferența: facturi primite în e-Factura și neînregistrate în ERP, facturi din ERP care nu sunt în e-Factura (decizia 5).

### 3.5 D406 SAF-T

| Fișier | Periodicitate | Conținut | Sursa |
| --- | --- | --- | --- |
| D406 lunar sau trimestrial | După categoria contribuabilului | Antet, nomenclatoare (conturi cu `SaftAccountCode`, parteneri, cote, articole, unități de măsură), registrul (`GeneralLedgerEntries`), facturi de vânzare și de cumpărare, plăți | C1, C2 (`JournalLine`), Nucleu, Vânzări, Achiziții, F1–F3 |
| D406 active | Anual | Mijloacele fixe și mișcările lor | Mijloace fixe |
| D406 stocuri | La cererea ANAF, pe perioada cerută | Stocurile și mișcările lor | Stocuri |

- Fișierul se scrie în flux (`XmlWriter`, citire paginată din proceduri, `NET-12`), fără să încarce totul în memorie; o lună cu 2 milioane de linii de notă nu trebuie să depășească 1 GB RAM.
- Verificările înainte de generare: conturile cu rulaj au cont SAF-T (C1), partenerii au cod fiscal valid sau codul implicit pentru persoane fizice, partenerii UE au cod de TVA, notele au numărul și jurnalul, documentele din registru au corespondent în facturi.
- Validarea se face cu validatorul oficial ANAF (DUKIntegrator, gratuit), rulat de Integrări pe serverul aplicației; erorile se afișează pe rând, cu legătura spre partenerul sau documentul greșit.
- Fișierul depășit ca mărime se împarte după regulile ANAF în vigoare (setare livrată, nu valoare în cod).

### 3.6 Impozitul pe profit (`ProfitTaxComputation`)

Fișa de calcul (registrul de evidență fiscală), pe firmă, pe trimestru (cumulat de la începutul anului) și pe an:

| Rând | Sursa |
| --- | --- |
| Venituri totale, cheltuieli totale | Rulajele conturilor din clasele 7 și 6, fără `691` și `698` |
| Rezultatul contabil | Diferența |
| + Cheltuieli nedeductibile | Conturile cu `TaxTreatment` = 2 (atribut nou în C1: `6588` amenzi, `6582` donații...); pentru `TaxTreatment` = 3, partea peste limită, calculată după regula limitei (protocol 2% din profitul calculat, ajutoare sociale 5% din salarii...) |
| − Venituri neimpozabile | Conturile cu `TaxTreatment` = 4 (dividende primite de la persoane juridice române, anularea provizioanelor nedeductibile) |
| ± Deduceri și elemente similare | Rânduri manuale, cu motiv (amortizarea fiscală diferită de cea contabilă, rezerva legală deductibilă) |
| − Pierderea fiscală de recuperat | Din D101 ale anilor anteriori, cu limitele legale |
| = Profit impozabil, × cota | Cota din Nucleu, cu dată de vigoare (16% în 2026) |
| − Credite fiscale | Sponsorizarea (limitele din Codul fiscal), impozitul plătit în străinătate |
| − Impozitul declarat în trimestrele anterioare | Din D100 depuse |
| = Impozitul trimestrului | Merge în D100 și în nota `691` = `4411` (prin C2) |

Rândurile calculate se pot detalia până la notele contabile. Regulile de limită sunt livrate și versionate pe dată, ca rândurile formularelor.

**Microîntreprinderi**: baza e venitul din conturile clasei 7, cu excepțiile legale (conturi cu `TaxTreatment` = 4), × cota (1% sau 3%, după condițiile din Nucleu), pe trimestru, în D100.

### 3.7 Calendarul fiscal (`TaxCalendarItem`) și obligațiile de plată (`TaxObligation`)

- Calendarul se generează pe an și firmă din regulile livrate: D300, D394, D390, D100 până pe 25 ale lunii următoare perioadei; D406 lunar până în ultima zi a lunii următoare; D406 active (`D406A`) la 150 de zile de la încheierea exercițiului, termenul situațiilor financiare (clarificarea ANAF din 14.11.2022; 02.15 M7.6); D101 până pe 25 martie (sau 25 a lunii a treia după încheierea exercițiului diferit de anul calendaristic). Termenele care cad în zile nelucrătoare se mută pe următoarea zi lucrătoare (calendarul Nucleului).
- Fiecare rând arată starea declarației (lipsă, ciornă, generată, depusă), cu notificare la 5 zile lucrătoare înainte de termen pentru cele nedepuse.
- `TaxObligation`: firmă, declarație, tip de buget (TVA, impozit pe profit, impozit pe dividende), sumă, scadență, cont de trezorerie ANAF; la depunerea declarației se publică `ObligatieFiscalaCreata`, consumat de F5 ca sumă planificată cu probabilitate 100%, iar plata ei (F2) o închide.

## 4. Fluxuri principale

### 4.1 Calculul și depunerea D300

1. Contabilul deschide D300 pentru firmă și lună. Sistemul calculează ciorna din registru (rândurile calculate, needitabile) și preia soldul de rambursat din D300 anterior.
2. Dacă Integrări a descărcat P300, ecranul arată coloana P300 și diferențele; contabilul explică diferențele peste prag.
3. „Verifică”: regulile formularului (totaluri, rânduri obligatorii, semne), corespondența cu soldurile `4426`, `4427`, `4428` din balanță.
4. După închiderea lunii (C3), „Generează XML”: C4 trimite datele la Integrări, care produce XML-ul după schema versiunii, îl validează cu DUKIntegrator și întoarce XML-ul, raportul și PDF-ul cu XML-ul atașat.
5. Utilizatorul semnează PDF-ul cu certificatul calificat și îl depune pe portalul ANAF (decizia 1), apoi încarcă recipisa sau scrie numărul de înregistrare. Declarația trece în Depusă, se publică `DeclaratieDepusa` și, dacă e TVA de plată, `ObligatieFiscalaCreata`.

### 4.2 D394 și D390

La fel ca D300, din același registru, grupat pe partener (cod fiscal) și tip de operațiune. Verificări specifice: partenerii din țară au CUI valid (cu verificarea ANAF, prin Integrări, la data facturii), partenerii UE au cod de TVA valid (VIES, prin Integrări), seriile și plajele de numere ale facturilor emise sunt complete. Registrul de TVA pe partener arată partenerul efectiv după o unire, dar păstrează codul fiscal, țara și tipul de pe document (`SP-24`).

### 4.3 D406 SAF-T

1. Contabilul pornește verificările pentru lună; ecranul arată problemele pe categorie (conturi, parteneri, documente), cu legătura spre ecranul care le rezolvă.
2. După închiderea lunii, „Generează”: job în fundal (Hangfire), cu progres; fișierul se validează cu DUKIntegrator.
3. Depunerea și recipisa ca la D300.

### 4.4 Impozitul pe profit trimestrial

1. După închiderea operativă a ultimei luni din trimestru (C3), contabilul deschide fișa de calcul; rândurile automate sunt calculate, cele manuale se completează cu motiv.
2. „Contează impozitul”: nota `691` = `4411` în ultima zi a trimestrului, prin C2 (luna e încă doar închisă operativ, deci acceptă note).
3. D100 se generează, se depune ca D300, iar obligația merge în F5.

### 4.5 Rectificativa

Când o lună cu declarații depuse se redeschide (C3, 4.2), declarațiile ei primesc marcajul „De verificat”. După reînchidere, C4 recalculează și arată diferențele față de declarația depusă; dacă există diferențe, utilizatorul creează rectificativa (pentru D300, conform regulilor legale în vigoare; dacă legea cere corecția în decontul următor, sistemul propune rândul de regularizare din perioada curentă). Dacă nu există diferențe, marcajul se șterge.

### 4.6 Cazuri limită

| Situație | Comportament |
| --- | --- |
| Factură cu TVA la încasare, încasată în trei tranșe în luni diferite | Rândul facturii are TVA-ul neexigibil (nu intră în D300); fiecare încasare creează un rând exigibil în luna ei |
| Schimbarea cotei de TVA în timpul anului | Documentele folosesc cota de la data faptului generator; registrul păstrează cota și procentul; D300 le pune pe rândurile versiunii de formular a perioadei |
| Formular nou publicat de ANAF | Livrat printr-o actualizare a produsului (rânduri, mapare, schemă), cu dată de vigoare; declarațiile depuse rămân pe versiunea lor |
| Partener care și-a schimbat CUI-ul după factură | Declarația folosește datele copiate la data documentului (3.1) |
| Factură de furnizor în e-Factura, neînregistrată în ERP | Apare în comparația cu P300 ca explicație a diferenței, cu legătura spre preluarea ei în Achiziții |
| Lună redeschisă după depunerea D300 | Declarația „De verificat”; rectificativă doar dacă cifrele s-au schimbat (4.5) |
| Firmă care trece de la TVA lunar la trimestrial | Periodicitatea din Nucleu are dată de vigoare; calendarul se regenerează de la acea dată |
| DUKIntegrator indisponibil pe server | Generarea se oprește cu eroare clară (`51953`); XML-ul nevalidat nu se poate marca depus |

## 5. Evenimente

### 5.1 Publicate

| Eveniment | Când | Payload | Consumatori |
| --- | --- | --- | --- |
| `DeclaratieGenerata` v1 | XML generat și validat | `ReturnId`, `CompanyId`, `FormCode`, perioada | Notificări |
| `DeclaratieDepusa` v1 | Recipisa înregistrată | La fel + `RegistrationNumber`, `AmountDue` | Raportare, calendarul fiscal |
| `ObligatieFiscalaCreata` v1 | Declarație depusă cu sumă de plată | `ObligationId`, `CompanyId`, buget, sumă, scadență | F5 (sumă planificată), F2 (propunere de OP) |
| `DeclaratieDeVerificat` v1 | Luna unei declarații depuse s-a redeschis | `ReturnId`, motivul | Notificare către Contabil șef |

### 5.2 Consumate

`NotaContabilaValidata` (C2; registrul de TVA se scrie direct în tranzacția notei, iar evenimentul marchează doar ciornele de declarații ca neactualizate), `TvaLaIncasareExigibil` (F3), `PerioadaContabilaInchisa`, `PerioadaContabilaRedeschisa` (C3), `P300Descarcat`, `XmlDeclaratieValidat` (Integrări), `PlataInregistrata` (F2, închiderea obligației).

## 6. Contracte

```csharp
namespace Erp.Finance.Contracts.Tax;

// Folosit de C3 la închiderea lunii (pasul VAT_CLOSING)
public interface IVatReturnPreview
{
    Task<VatReturnSummary> GetSummaryAsync(int companyId, DateOnly periodStart, DateOnly periodEnd, CancellationToken ct);
}

public sealed record VatReturnSummary(decimal VatCollected, decimal VatDeductible, decimal VatPayable, decimal VatRefundable);

// Implementat de Integrări (02.14): generarea și validarea fișierelor ANAF
public interface IAnafDeclarationGateway
{
    Task<DeclarationFileResult> GenerateAsync(string formCode, string formVersion, Stream data, CancellationToken ct);
    Task<PrefilledVatReturn?> DownloadPrefilledVatReturnAsync(int companyId, int year, int month, CancellationToken ct);
}

public sealed record DeclarationFileResult(bool IsValid, string XmlPath, string? PdfPath, IReadOnlyList<ValidationMessage> Messages);
public sealed record ValidationMessage(byte Severity, string Code, string Text, string? Location);

// Implementat de Mijloace fixe și de Stocuri, pentru D406 active și D406 stocuri
// (Mijloacele fixe au contractul tipat ISaftAssetsQuery, 02.15 M7.6; D406 stocuri rămâne pe interfața generică)
public interface ISaftSectionProvider
{
    string Section { get; }        // "Assets", "PhysicalStock"
    IAsyncEnumerable<object> ReadAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);
}
```

Comenzi interne C4: `CalculateTaxReturn`, `VerifyTaxReturn`, `SetManualRowValue`, `ExplainPrefilledDifference`, `GenerateTaxReturnFile`, `RegisterSubmission`, `CreateCorrectiveReturn`, `CalculateProfitTax`, `PostProfitTax`, `GenerateTaxCalendar`, `ExportVatJournal`.

## 7. Schema SQL `fin` (partea C4)

| Tabel | Cheie primară | Chei unice / străine principale | Indecși suplimentari |
| --- | --- | --- | --- |
| `fin.VatEntry` | `Id bigint` | FK `EntryId`, `PartnerId`, `ParentVatEntryId` | `(CompanyId, PeriodYear, PeriodMonth, Direction) INCLUDE (OperationTypeCode, VatRateCode, BaseRon, VatRon)`; `(SourceDocumentType, SourceDocumentId)` |
| `fin.VatOperationType` | `Code nvarchar(20)` + `ValidFrom` | — | — |
| `fin.TaxForm`, `fin.TaxFormVersion`, `fin.TaxFormRowMapping` | `Code`; `Id int`; `Id int` | UQ `(FormCode, Version)`; UQ `(FormVersionId, OperationTypeCode, RowCode, Column)` | — (implementat în C4.3b) |
| `fin.TaxReturn` | `Id int` | UX filtrate `(CompanyId, FormCode, PeriodFrom) WHERE Status < 4` și `WHERE Status = 4`; FK `CorrectsReturnId` | `(CompanyId, DueDate, Status)` |
| `fin.TaxReturnLine`, `fin.TaxReturnPartnerLine` | `Id bigint` | FK `ReturnId` | `ReturnId` |
| `fin.TaxReturnFile` | `Id int` | FK `ReturnId`, `AttachmentId` | — |
| `fin.PrefilledVatReturn`, `fin.PrefilledVatDifference` | `Id int` | UQ `(CompanyId, PeriodYear, PeriodMonth, DownloadedAt)` | — |
| `fin.ProfitTaxComputation`, `fin.ProfitTaxComputationLine` | `Id int` | UQ `(CompanyId, Year, Quarter)` | — |
| `fin.TaxCalendarItem` | `Id int` | UQ `(CompanyId, FormCode, PeriodFrom)` | `(DueDate, Status)` |
| `fin.TaxObligation` | `Id int` | FK `ReturnId`, `PaymentOrderId` (OP-ul propus) | `(CompanyId, DueDate)` |
| `fin.TaxObligationPayment` | `Id int` | FK `ObligationId`; UQ `(ObligationId, DocumentType, DocumentId)` | `(DocumentId, DocumentType)` |

Exemplu de tabel complet:

```sql
CREATE TABLE fin.VatEntry (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_VatEntry PRIMARY KEY,
    CompanyId          int               NOT NULL CONSTRAINT FK_VatEntry_Company REFERENCES core.Company(Id),
    EntryId            bigint            NULL CONSTRAINT FK_VatEntry_JournalEntry REFERENCES fin.JournalEntry(Id), -- NULL numai pe rândul fără TVA (R211)
    SourceDocumentType nvarchar(40)      NOT NULL,
    SourceDocumentId   bigint            NOT NULL,
    DocumentNumber     nvarchar(40)      NOT NULL,
    DocumentDate       date              NOT NULL,
    Direction          tinyint           NOT NULL,          -- 1 Livrare, 2 Achiziție
    PartnerId          int               NULL CONSTRAINT FK_VatEntry_Partner REFERENCES core.Partner(Id),
    PartnerFiscalCode  nvarchar(30)      NULL,
    PartnerCountryCode char(2)           NULL,
    PartnerName        nvarchar(200)     NULL,
    OperationTypeCode  nvarchar(20)      NOT NULL,
    VatRateCode        nvarchar(10)      NOT NULL,
    VatRatePercent     decimal(5,2)      NOT NULL,
    BaseRon            decimal(19,2)     NOT NULL,
    VatRon             decimal(19,2)     NOT NULL,
    CurrencyCode       char(3)           NULL,
    BaseCurrency       decimal(19,2)     NULL,
    ExigibilityDate    date              NULL,              -- NULL: TVA la încasare încă neexigibil
    PeriodYear         smallint          NULL,
    PeriodMonth        tinyint           NULL,
    IsVatOnCollection  bit               NOT NULL CONSTRAINT DF_VatEntry_IsVatOnCollection DEFAULT (0),
    ParentVatEntryId   bigint            NULL CONSTRAINT FK_VatEntry_Parent REFERENCES fin.VatEntry(Id),
    DeductionPercent   decimal(5,2)      NOT NULL CONSTRAINT DF_VatEntry_DeductionPercent DEFAULT (100),
    DeductibleVatRon   decimal(19,2)     NULL,              -- factura de furnizor (R209): TVA-ul dedus al rândului
    IsReversal         bit               NOT NULL CONSTRAINT DF_VatEntry_IsReversal DEFAULT (0),
    EInvoiceStatus     tinyint           NULL,              -- 1 În e-Factura, 2 Lipsă din e-Factura, NULL nu se aplică
    CreatedAt          datetime2(3)      NOT NULL CONSTRAINT DF_VatEntry_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_VatEntry_Direction CHECK (Direction IN (1, 2)),
    CONSTRAINT CK_VatEntry_DeductibleVat CHECK (DeductibleVatRon IS NULL OR Direction = 2),
    CONSTRAINT CK_VatEntry_Period CHECK ((ExigibilityDate IS NULL AND PeriodYear IS NULL AND PeriodMonth IS NULL)
                                      OR (ExigibilityDate IS NOT NULL AND PeriodYear IS NOT NULL AND PeriodMonth BETWEEN 1 AND 12)),
    CONSTRAINT CK_VatEntry_Currency CHECK ((CurrencyCode IS NULL AND BaseCurrency IS NULL) OR (CurrencyCode IS NOT NULL AND BaseCurrency IS NOT NULL))
);
```

Proceduri stocate principale:

| Procedură | Rol | Publică |
| --- | --- | --- |
| `fin.usp_VatEntry_InsertForEntry` | Scrie rândurile registrului din componentele unei note (apelată de C2, aceeași tranzacție, TVP) | Nu |
| `fin.usp_VatJournal_Sales`, `_Purchases` | Jurnalele de TVA, paginate (`SP-12`) | Nu |
| `fin.usp_TaxReturn_CalculateD300`, `_CalculateD394`, `_CalculateD390` | Calculul pe set, pe versiunea formularului | Nu |
| `fin.usp_Saft_ReadGeneralLedger`, `_ReadPartners`, `_ReadInvoices`, `_ReadPayments` | Citirile paginate pentru fișierul D406 | Nu |
| `fin.usp_Saft_Check` | Verificările dinaintea generării | Nu |
| `fin.usp_ProfitTax_Calculate` | Fișa de calcul | Nu |
| `fin.usp_TaxCalendar_Generate` | Calendarul anului | Nu |

Coduri de eroare (plaja C4 `51940–51969`, prefix API `FIN_`):

| Cod SQL | Cod API | HTTP | Când apare |
| --- | --- | --- | --- |
| 51941 | `FIN_TAX_RETURN_NOT_FOUND` | 404 | Declarație inexistentă |
| 51942 | `FIN_TAX_RETURN_CONCURRENCY_CONFLICT` | 409 | `RowVersion` diferit (`SP-18`) |
| 51943 | `FIN_TAX_RETURN_PERIOD_OPEN` | 409 | Generarea fișierului pe o lună neînchisă |
| 51944 | `FIN_TAX_RETURN_DATA_CHANGED` | 409 | Datele s-au schimbat de la calcul (hash diferit); se recalculează |
| 51945 | `FIN_TAX_RETURN_ROW_NOT_EDITABLE` | 422 | Editarea unui rând calculat |
| 51946 | `FIN_TAX_RETURN_REASON_REQUIRED` | 422 | Rând manual sau explicație P300 fără motiv |
| 51947 | `FIN_TAX_RETURN_ALREADY_SUBMITTED` | 409 | Modificarea unei declarații depuse |
| 51948 | `FIN_TAX_RETURN_NOT_GENERATED` | 409 | Înregistrarea recipisei fără XML valid |
| 51949 | `FIN_TAX_FORM_VERSION_MISSING` | 409 | Nu există versiune de formular pentru perioadă |
| 51950 | `FIN_VAT_OPERATION_TYPE_UNKNOWN` | 422 | Componentă de TVA pentru care nu se poate determina tipul de operațiune |
| 51951 | `FIN_SAFT_ACCOUNT_CODE_MISSING` | 422 | Cont cu rulaj fără cont SAF-T |
| 51952 | `FIN_SAFT_PARTNER_INVALID` | 422 | Partener fără cod fiscal valid sau partener UE fără cod de TVA |
| 51953 | `FIN_ANAF_VALIDATOR_UNAVAILABLE` | 503 | DUKIntegrator nu poate fi rulat |
| 51954 | `FIN_PROFIT_TAX_PERIOD_NOT_SOFT_CLOSED` | 409 | Calculul final al impozitului cu luna de sfârșit de trimestru deschisă |
| 51955 | `FIN_TAX_RETURN_GENERATING` | 409 | O generare în fundal a fișierului e deja în coadă sau în lucru (C4.5b) |
| 51956 | `FIN_PROFIT_TAX_REGIME_POSTED` | 409 | Regimul impozitului pe profit nu se schimbă peste un trimestru al cărui impozit e contat (C4.6b) |

Conformitate: schema și procedurile respectă `SQL-01`–`SQL-25`, `SP-01`–`SP-21`, `MIG-01`–`MIG-07`, cu abaterea:

- Abatere de la `SQL-19` și `SQL-11` pentru `fin.VatEntry`: fără `ModifiedAt`, `ModifiedBy`, `RowVersion`. Motiv: rândurile se scriu o dată, odată cu nota; corecția se face prin storno, ca la `JournalLine`. Permanentă.

## 8. Permisiuni și roluri

| Permisiune | Ce permite |
| --- | --- |
| `Fin.Tax.View` | Registrul și jurnalele de TVA, declarațiile, calendarul |
| `Fin.Tax.Prepare` | Calculul, verificarea, rândurile manuale, explicațiile P300 |
| `Fin.Tax.Generate` | Generarea fișierelor |
| `Fin.Tax.Submit` | Înregistrarea recipisei și crearea rectificativelor |
| `Fin.ProfitTax.Manage` | Fișa de calcul și contarea impozitului |

Roluri livrate: Contabil șef (toate), Contabil (`View`, `Prepare`), Auditor (`View`), Director financiar (`View`).

## 9. Cerințe legale și integrări

| Cerință | Ce înseamnă pentru C4 |
| --- | --- |
| Codul fiscal, titlul VII (TVA) și normele | Exigibilitatea, cotele, taxarea inversă, TVA la încasare, deducerea limitată; jurnalele de vânzări și cumpărări |
| OPANAF pentru D300, D394, D390, D100, D101 (modelele în vigoare) | Rândurile și schemele, versionate pe dată |
| OUG 70/2024 și OPANAF pentru RO e-TVA | Preluarea P300 și explicarea diferențelor peste prag |
| OPANAF 1783/2021 și modificările (SAF-T) | D406 lunar sau trimestrial, active anual, stocuri la cerere; nomenclatoarele ANAF |
| Codul fiscal, titlul II (impozit pe profit) și titlul III (microîntreprinderi) | Fișa de calcul, limitele de deductibilitate, creditele fiscale, cotele |
| Codul de procedură fiscală | Termenele, rectificativele, păstrarea documentelor (10 ani) |

Integrări: Integrări (02.14) pentru XML, validator, SPV (P300), verificarea CUI și VIES. Interne: C1 (`SaftAccountCode`, `TaxTreatment`), C2 (registrul de TVA în tranzacția notei), C3 (lună închisă, nota de TVA), C5 (balanța), F3 (TVA la încasare), F5 și F2 (obligații și plăți), Nucleu (regimul firmei, cote, calendar).

## 10. Rapoarte

| Raport | Conținut | Utilizatori |
| --- | --- | --- |
| Jurnalul de vânzări, jurnalul de cumpărări | Pe lună, cu coloanele pe cote și tipuri de operațiuni, totaluri egale cu D300 | Contabil, Auditor |
| Registrul de TVA la încasare | Facturile cu TVA neexigibil, încasările și plățile, soldul `4428` | Contabil |
| Diferențe RO e-TVA | Pe lună: rândurile P300 față de D300, explicațiile, facturile care explică | Contabil șef |
| Registrul de evidență fiscală | Fișa de calcul a impozitului pe profit, cu detalierea | Contabil șef, Auditor |
| Declarații depuse | Pe firmă și an: formular, perioadă, număr de înregistrare, sumă, rectificative | Contabil șef, Director financiar |

## 11. Ecrane principale

Tiparul comun: listă cu filtre → fișă cu tab-uri → istoric (`UI-08`). Machetele (HTML + PNG) sunt în [ecrane/c4-declaratii/](ecrane/c4-declaratii/), în meniul Finanțe și contabilitate › Declarații:

| Ecran | Conținut principal | Machetă |
| --- | --- | --- |
| Calendar declarații | Declarațiile lunii pe firme, cu termenul, starea, suma, fișierele | `c4-01-calendar-declaratii` |
| Decont TVA (D300) | Rândurile calculate, comparația cu P300 și explicațiile, verificările, generarea | `c4-02-decont-tva` |
| Jurnale de TVA | Jurnalul de vânzări sau de cumpărări, pe cote și tipuri de operațiuni | `c4-03-jurnale-tva` |
| SAF-T (D406) | Verificările pe categorii, generarea în fundal, raportul validatorului, fișierele | `c4-04-saf-t` |
| Impozit pe profit | Fișa de calcul pe trimestru, cu detalierea și nota de impozit | `c4-05-impozit-pe-profit` |

## 12. Criterii de acceptare și teste cheie

Fiecare criteriu are cel puțin un test automat marcat `[Trait("Criteriu", "02.02-C4-An")]` (`TST-01`).

| # | Criteriu | Test |
| --- | --- | --- |
| C4-A1 | Pentru orice lună, TVA colectată din registru = rulajul creditor `4427`, iar TVA deductibilă = rulajul debitor `4426` (fără nota de regularizare) | Test de proprietate |
| C4-A2 | D300 octombrie 2026 pentru Exemplu Distribuție dă TVA colectată 412.900, deductibilă 268.330, de plată 144.570, egal cu nota IN 00020 din C3 | Test de integrare (cu C3) |
| C4-A3 | O factură cu TVA la încasare apare în D300 doar în lunile încasărilor, pentru partea încasată | Test de integrare (cu F3) |
| C4-A4 | O achiziție intracomunitară de servicii apare în D300 atât la colectat, cât și la deductibil, și în D390 cu codul `P` | Test de integrare |
| C4-A5 | Generarea XML pe o lună deschisă e refuzată (`51943`); după o modificare a datelor de la calcul, e refuzată cu `51944` | Test de integrare |
| C4-A6 | XML-urile D300, D394, D390, D100, D406 generate pe setul de date de test trec validatorul ANAF fără erori | Test de integrare (cu DUKIntegrator) |
| C4-A7 | Diferențele P300 peste prag (20% și 5.000 lei) sunt marcate, iar cele sub prag nu | Test unitar |
| C4-A8 | Fișa de calcul pentru trimestrul 3 2026 adaugă cheltuielile cu `TaxTreatment` = 2 și partea de protocol peste limită | Test unitar |
| C4-A9 | D406 pentru o lună cu 2 milioane de linii se generează în sub 15 minute, cu cel mult 1 GB memorie | Test de performanță |
| C4-A10 | Depunerea D300 cu TVA de plată creează obligația cu scadența 25 a lunii următoare, mutată pe ziua lucrătoare, și ea apare în prognoza F5 | Test de integrare (cu F5) |
| C4-A11 | Redeschiderea unei luni cu D300 depus marchează declarația „De verificat”; fără schimbări, marcajul dispare la reînchidere | Test de integrare (cu C3) |
| C4-A12 | Toate procedurile C4 rulează corect pe baza case sensitive creată pe un server cu alt collation decât baza (`SQL_Latin1_General_CP1_CS_AS`; serverele case insensitive nu se folosesc, 08 D33) | Test de integrare (`TST-09`) |

Criteriile C4-A1, C4-A2 și C4-A6 sunt critice: o declarație care nu se potrivește cu contabilitatea sau pe care ANAF o respinge înseamnă amenzi pentru client.

## Precizări din 02.15 Mijloace fixe și obiecte de inventar (aplicate pe 27.11.2026)

Modulul 02.15 ([README](../15-mijloace-fixe/README.md), părțile M1–M7) a fost adăugat pe 27.11.2026. Precizările de mai jos completează acest document; unde textul de mai sus spune altceva, precizarea are prioritate.

- **D101**: amortizarea contabilă (nedeductibilă) și cea fiscală (deducere), partea nedeductibilă (plafon, uz mixt), rezerva din reevaluare devenită impozabilă și valoarea fiscală rămasă la ieșiri vin din `IFiscalDepreciationQuery` ([M3 §6](../15-mijloace-fixe/M3-AMORTIZARE.md)) și din evenimentul `MijlocFixIesit` (marcajele fiscale, M5). Implementat la M3.7 (10.12.2026): fișa de calcul (regimul de profit) primește, cumulat pe trimestru, rândurile `DEPRECIATION_BOOK` (amortizarea contabilă, adăugată ca nedeductibilă; în XML-ul D101 cu cheltuielile nedeductibile) și `DEPRECIATION_TAX` (amortizarea fiscală deductibilă, scăzută; în XML cu deducerile), numai când modulul e licențiat și are sume. Exercițiul financiar diferit de anul calendaristic și valoarea fiscală rămasă la ieșire (M5) rămân de făcut. Rândurile fișei: `DEPRECIATION_BOOK` (P34, rd. 28), `DEPRECIATION_TAX` (P16, rd. 11) și `REVALUATION_RESERVE_TAXABLE` (P8, rd. 8, elemente similare veniturilor; P10 = P7 + P8).
- **D406 active**: secțiunea `Assets` și `AssetTransactions` vine din `ISaftAssetsQuery` ([M7 §6](../15-mijloace-fixe/M7-INVENTARIERE-RAPOARTE.md)), implementarea pentru Mijloace fixe a contractului de mai sus.
- **TVA**: semnalele de ajustare din M5 și M6 (lipsuri neimputabile, donații, bunuri de capital) apar în lista de ajustări propuse pentru decont, confirmate de contabil. Donația de mijloc fix (`MijlocFixIesit` cu `IsFreeSupply`): autofactura pe valoarea netă contabilă; cea marcată `IsSponsorship` intră în plafonul anual de 3‰ și numai depășirea se colectează, în ultima perioadă a anului (temeiul verificat în [M5](../15-mijloace-fixe/M5-IESIRI.md), precizările M5.5).
- **Sponsorizarea**: valoarea donațiilor de mijloace fixe (`IMF-DON`) intră în calculul limitei.

## Decizii de validare

Toate deciziile au fost confirmate de Aurelian pe 15.11.2026:

| # | Întrebare | Decizia | Unde e aplicată | Stare |
| --- | --- | --- | --- | --- |
| 1 | Depunerea declarațiilor | În faza 1, ERP generează XML-ul validat și PDF-ul; semnarea și depunerea pe portalul ANAF le face utilizatorul, apoi încarcă recipisa. Depunerea automată vine când ANAF oferă un API pentru declarații | 4.1, 3.3 | Decis de Aurelian (15.11.2026) |
| 2 | Sursa datelor de TVA | Un registru de TVA propriu, scris odată cu nota contabilă, din care se fac jurnalele și toate declarațiile de TVA | 2 (regula 1), 3.1 | Decis de Aurelian (15.11.2026) |
| 3 | Când se generează fișierul final | Doar după închiderea lunii în C3; calculul în ciornă oricând | 2 (regula 4) | Decis de Aurelian (15.11.2026) |
| 4 | Corecții manuale în declarații | Rândurile calculate nu se editează (corecția se face prin document sau notă); doar rândurile pur declarative se completează manual, cu motiv | 2 (regula 5) | Decis de Aurelian (15.11.2026) |
| 5 | Diferențele față de RO e-TVA | Nu blochează generarea D300; cele peste prag cer explicație scrisă pe fiecare rând | 3.4 | Decis de Aurelian (15.11.2026) |
| 6 | Impozitul pe profit | Calculat în ERP (fișa de calcul), din conturi marcate deductibil, nedeductibil, limitat sau neimpozabil (atribut nou în C1), plus rânduri manuale cu motiv | 3.6 | Decis de Aurelian (15.11.2026) |
| 7 | Obligațiile de plată | Fiecare declarație depusă cu sumă de plată intră automat în Planificare (F5) ca sumă planificată, la scadență | 2 (regula 7), 3.7 | Decis de Aurelian (15.11.2026) |

## Note de implementare (24.11.2026)

| Pas | Ce s-a implementat | Decizii și abateri |
| --- | --- | --- |
| C4.1 | Migrarea `2026.11.067` (`fin.VatOperationType`, `fin.VatEntry`); seed-ul `13_VatOperationTypes` (21 de tipuri, cu cotele vechi până la 31.07.2025); clasificarea pură `VatRegister` (`Erp.Finance.Domain.Declarations`); procedurile `fin.usp_VatEntry_Write`, `_WriteExigible`, `fin.usp_VatJournal_Get`; cotele Nucleului în contextul contării; registrul scris de `PostingService` odată cu nota facturilor de vânzare și de furnizor și cu nota TVA la încasare devenite exigibile; stornarea la sursă copiază rândurile cu semn schimbat; interogarea `GetVatJournal`; permisiunea `Fin.Tax.View` (Contabil, Auditor, Director financiar); API `/api/finance/vat-journal`; testele C4-A1, A3 și clasificarea C4-A4 (unitar) | **Tipul de operațiune** vine din sensul documentului, categoria cotei (S, Z, E, AE, K, G, O), tipul partenerului (UE → intracomunitar, non-UE → export / import), marcajele `ReverseCharge` și `Services` sau tipul articolului. **Facturile pe totaluri** (fără cotă pe componente, ca evenimentele F3 de acum) primesc cota standard în vigoare cea mai apropiată de raportul TVA / bază; fără TVA, regimul după partener. **TVA la încasare**: rândul facturii e neexigibil (fără perioadă), iar fiecare `TvaLaIncasareExigibil` adaugă rânduri copil, împărțite proporțional pe cotele facturii, în luna încasării (evenimentul poartă acum și baza, componenta `Base`). Perioada rândurilor e data contabilă a documentului. Rândurile deconturilor de cheltuieli, cota de deducere limitată și statusul e-Factura pe rând au venit cu C4.1b |
| C4.1b | Migrarea `2026.12.164` (`VatEntry.EInvoiceStatus`, `ExpenseType.VatDeductionPercent`); contractul de contare cu `EInvoiceStatus`, `VatDeductionPercent` (deducerea limitată a achiziției) și `VatLines` (`VatDocumentLine`: furnizorul și bonul pe linie); `DecontLinie` cu furnizorul, documentul și cota de deducere; `PostingAdapters.ExpenseReport` lasă partea nedeductibilă a TVA în cheltuială și trimite rândurile de TVA ale liniilor fără factură; `PostingService` scrie registrul deconturilor (un rând pe linie, partenerul găsit după codul fiscal); statusul e-Factura din facturile de vânzare și de furnizor (1 în e-Factura, 2 lipsă); procedurile `fin.usp_VatEntry_Write`, `_WriteExigible`, `fin.usp_JournalEntry_ReverseFromEvent` (copiază și marcajul pro-rata și statusul), `fin.usp_VatJournal_Get`, `fin.usp_ExpenseType_Save`, `_List`, `fin.usp_ExpenseReport_Get`; ecranele Tipuri de cheltuieli (cota de deducere) și Jurnale de TVA (statusul e-Factura, cota de deducere); testele C4-A1 (decont) și C4.1b | **Deconturile** intră în registru doar pentru liniile cu TVA fără factură de furnizor (facturile vin din Achiziții, deci nu se dublează); un decont contat înainte de C4.1b nu primește rânduri. **Cota** liniei vine din raportul TVA / bază, ca la facturile pe totaluri. **Deducerea limitată** a decontului vine din tipul de cheltuială (de exemplu 50% la autoturisme); la factura de furnizor, din contractul trimis de Achiziții (`VatDeductionPercent`), pe care Achizițiile nu îl completează încă. **Statusul e-Factura** e al documentului, nu se reverifică în SPV; comparația cu facturile din SPV e a Integrărilor (RAMAS 2) |
| C4.2 | Migrarea `2026.11.068` (`fin.TaxForm`, `fin.TaxReturn`, `fin.TaxReturnLine`, `fin.TaxReturnFile`, `fin.TaxCalendarItem`, `fin.TaxObligation`); seed-ul `14_TaxForms`; calendarul pur `TaxCalendar` (termenele pe periodicitatea TVA a anului, mutate pe ziua lucrătoare după sărbătorile legale, Paștele ortodox calculat); calculul pur `D300` din rezumatul registrului (`fin.usp_VatRegister_Summary`, cu amprenta datelor); procedurile `fin.usp_TaxReturn_Save`, `_Get`, `_Transition`, `_SaveFile`, `_GetFile`, `_MarkReview`, `_ClearReview`, `fin.usp_TaxCalendar_Save`, `_List`; comenzile `CalculateTaxReturn`, `VerifyTaxReturn`, `GenerateTaxReturn`, `SubmitTaxReturn`, `GenerateTaxCalendar`; consumatorii redeschiderii și reînchiderii lunii; evenimentul `DeclaratieDepusa`; permisiunile `Fin.Tax.Prepare` (Contabil), `Fin.Tax.Generate`, `Fin.Tax.Submit`; API `/api/finance/tax-returns`, `/tax-calendar`, `/tax-return-files/{id}`; testele C4-A5, A10, A11 | **Amprenta** e `CHECKSUM_AGG` pe rândurile registrului perioadei, reținută la calcul și comparată la generare (51944) și la reînchiderea lunii (marcajul „De verificat” se șterge doar dacă amprenta e aceeași). **Fișierul generat** e, până la C4.3, instantaneul JSON al calculului (generatorul XML se înregistrează pe formular prin `ITaxReturnFileGenerator`). **Obligația de plată** se scrie la depunere, cu suma planificată în F5 (categoria TAXE, probabilitate 100%) la scadența din calendar; `ObligatieFiscalaCreata` și `DeclaratieDeVerificat` se publică din C4.2b. Doar D300 se calculează; celelalte formulare răspund `51949` până la pașii lor |
| C4.2b | Migrarea `2026.12.165` (indecșii unici „o declarație în lucru” și „o declarație depusă în vigoare” pe perioadă, `TaxObligation.PaymentOrderId`, `PaidAmount`, `PaidAt`, tabelul `fin.TaxObligationPayment`); seed-ul `20` mapează rândurile `ADJUST`; rândurile manuale ale D300 (`ADJUST` colectată și deductibilă, `CARRIED`), cu procedura `fin.usp_TaxReturn_SetManualValue` (51945, 51946) și comanda `SetTaxReturnManualValue`; rectificativa (`fin.usp_TaxReturn_CreateCorrective`, comanda `CreateCorrectiveTaxReturn`, Kind 2, depusă înlocuiește declarația corectată, Status 5); procedurile `fin.usp_TaxObligation_Get`, `_LinkPaymentOrder`, `_Pay`, `_Unpay`, `_Refresh`; evenimentele `DeclaratieGenerata`, `DeclaratieDeVerificat`, `ObligatieFiscalaCreata` cu consumatorii `NotifyTaxReturnGenerated`, `NotifyTaxReturnReview`, `ProposeTaxPayment` (OP ciornă către contul unic) și `SettleTaxObligations` (`PlataInregistrata`, `DocumentTrezorerieStornat`); setările `Fin.Tax.PaymentAccountId`, `Fin.Tax.BudgetIban`; API `/tax-returns/{id}/manual-value`, `/corrective`; ecranele cu rândurile manuale, rectificativa, obligațiile și setările de plată; testele C4-A11 (rectificativa) și C4.2b | **Rândurile manuale** sunt doar cele pur declarative (decizia 4): valoarea manuală înlocuiește propunerea în totaluri și intră în amprentă, iar rectificativa le preia cu motivul lor. **Rectificativa** se creează din declarația depusă în vigoare (`Fin.Tax.Submit`), se recalculează din datele de acum și arată, pe totaluri și pe rândurile manuale, valoarea din declarația corectată; obligația ei e diferența în plus față de cea înlocuită. **Propunerea de OP** e un OP ciornă (scop buget de stat, CUI-ul firmei, numărul de înregistrare al declarației ca referință, linia `BANK-PLATA-BUGET` cu referința `TAX:{obligație}`), numai cu contul plătitor și IBAN-ul contului unic setate; altfel doar notificarea. **Stingerea** vine din orice plată cu referința `TAX:{obligație}` pe linie (OP, extras, casă), reținută o dată pe document; plata parțială nu închide obligația; stornarea o redeschide și reactivează suma planificată în F5. Marcajul de rectificativă din XML-ul D300 și propunerea automată a regularizării nu sunt făcute (RAMAS 4, decizia P1.30) |
| C4.3 | Migrarea `2026.11.069` (`fin.TaxReturnComparison`, `TaxReturn.PrecompletedAt`); maparea pură `D300Layout` (tipurile de operațiuni pe rândurile formularului; taxarea inversă la achiziții pe un rând colectat și unul deductibil); comparația pură `PrecompletedVatComparison` (pragurile 5.000 lei și 20%); generatorul `D300XmlGenerator` (antetul firmei la sfârșitul perioadei din `ICompanyDirectory`, tipul decontului după lungimea perioadei, valorile în lei întregi); procedurile `fin.usp_TaxReturn_SaveComparison`, `_Explain`; verificarea refuză diferențele peste prag neexplicate (51946); comenzile `ImportPrecompletedVat`, `ExplainTaxDifference`; API `/tax-returns/{id}/precompleted`, `/explain`; testele C4-A2 (adaptat), C4-A7 | **Maparea rândurilor** e în cod (`D300Layout`, versiunea livrată), nu în tabelul `TaxFormRowMapping`: tabelul versionat vine odată cu a doua versiune a formularului (RAMAS 1.31). **C4-A2** se verifică pe datele testului, nu pe setul „Exemplu Distribuție”: totalurile D300 (colectată, deductibilă, de plată) sunt egale cu nota de regularizare a TVA din simularea închiderii (C3). **P300** se încarcă deocamdată prin comandă (rândurile `R{rând}` × `BASE`/`VAT`); descărcarea din SPV și facturile care explică diferența vin cu Integrări (RAMAS 2). Recalcularea păstrează valorile P300 și explicațiile, refăcând marcajele. Diferențele nu blochează generarea (decizia 5), ci verificarea până la explicare. **XML-ul** urmează structura formularului (atributele `R{rând}_1`, `R{rând}_2` pe `declaratie300`); numerele de rând și spațiul de nume se confirmă pe XSD-ul ANAF al versiunii (RAMAS 4), iar validarea cu DUKIntegrator și PDF-ul cu XML-ul atașat sunt ale Integrărilor. Rândurile de regularizări, prorata și soldul de rambursat din perioada anterioară au venit cu C4.3b; maparea e acum în tabelul versionat (C4.3b) |
| C4.3b | Migrarea `2026.12.163` (`fin.TaxFormVersion`, `fin.TaxFormRowMapping`, `TaxReturn.FormVersionId`, `TaxReturn.RefundRequested`, `VatEntry.IsProrata`); seed-ul `20_TaxFormRowMapping` (D300 versiunea 11, rândurile tipurilor de operațiuni și ale rândurilor calculate) și tipurile `L-REG`, `A-REG` în seed-ul `13`; `D300Layout` citește maparea versiunii în vigoare (`fin.usp_TaxFormMapping_Get`, 51949 fără versiune), nu mai are rânduri în cod; `D300.Compute` cu regularizările, pro-rata (rândul `PRORATA`) și soldul de rambursat reportat (`CARRIED`, `fin.usp_TaxReturn_CarriedRefund`); setarea `Fin.Vat.ProrataPercent` (`GetVatSettings`, `SaveVatSettings`), aplicată la contare achizițiilor marcate `Prorata` (`DeductionPercent`); marcajul `Regularization` pe documente; comanda `SetVatRefundOption` (`fin.usp_TaxReturn_SetRefundOption`); XML-ul cu spațiul de nume al versiunii, `pro_rata` și `solicit_ramb`; pasul `VAT_CLOSING` (`VatClosingCheck`, `fin.usp_VatClosing_Balances`); API `/tax-returns/{id}/refund-option`, `/vat-settings`; ecranul Decont TVA cu ajustările, opțiunea de rambursare și setările de TVA; testele C4-A2 (pasul de închidere) și C4.3b | **Maparea** stă în tabel (versiunea formularului × rândul calculat × coloană → rândul și câmpul formularului); declarația reține versiunea după care s-a calculat. Numerele rândurilor noi (16 și 29 regularizări, 32 pro-rata, 42 sold reportat) și atributele `pro_rata`, `solicit_ramb` se confirmă pe XSD-ul ANAF (RAMAS 4), ca restul rândurilor. **Regularizările** sunt documentele marcate `Regularization` (corecții ale perioadelor anterioare); regularizările cerute de lege fără document se completează manual, cu motiv (rândurile `ADJUST`, C4.2b); propunerea automată din rectificative nu se face. **Pro-rata** e procentul provizoriu al firmei, aplicat doar achizițiilor marcate `Prorata` contate după salvare; partea nedeductibilă rămâne în `4426` până la nota contabilului (635 = 4426), iar `VAT_CLOSING` o arată ca diferență; regularizarea anuală cu pro-rata definitivă rămâne manuală. **Soldul reportat** e suma de rambursat a ultimului D300 depus înaintea perioadei, dacă pentru el nu s-a cerut rambursarea; el scade TVA de plată, dar nu schimbă colectata și deductibila perioadei. **VAT_CLOSING** compară, în ultima lună a perioadei de TVA, colectata și deductibila D300 cu soldurile `4427` și `4426` pe care le regularizează nota (anul până la sfârșitul lunii, fără nota lunii); e blocant, cu trecere permisă (ca `RECONCILIATION`), iar în celelalte luni e „Nu se aplică” |
| C4.4 | Migrarea `2026.11.070` (`fin.TaxReturnPartnerLine`); calculul pur `InformativeReturns` (D394 pe secțiunile L, V, A, C, pe partener și cotă; D390 pe codurile L, S, A, P, pe partener și țară; problemele pe linie); procedurile `fin.usp_VatRegister_ByPartner`, `fin.usp_TaxReturn_SavePartnerLines`; `CalculateTaxReturn` acceptă D394 și D390 (rânduri = totalurile pe secțiune, cu numărul de parteneri; liniile pe partener separat); generatoarele `D394XmlGenerator`, `D390XmlGenerator`; testul C4-A4 (integrare: D300 colectat și deductibil, D390 cu codul `P`) | **Problemele pe linie** (partener din țară fără cod fiscal, partener UE fără cod de TVA sau cu țara România) se arată, dar nu blochează: verificarea CUI la ANAF și VIES, la data facturii, vine cu Integrări (RAMAS 2.12). Completitudinea seriilor de facturi emise și secțiunile D394 pentru persoane fizice, bonuri fiscale și regimuri speciale sunt în C4.4b. Tipul partenerului (UE, non-UE) vine din `core.Partner.PartnerType`. Structura XML (`declaratie394` / `declaratie390`, elementele `op`) se confirmă pe XSD-urile ANAF (RAMAS 4.3) |
| C4.4b | Migrarea `2026.12.166` (`VatEntry.IsSpecialRegime`, `TaxReturnPartnerLine.PartnerKind`, `CorrectionPeriod`, tabelul `fin.TaxReturnInvoiceSeries`); marcajul `SpecialRegime` pe documente, purtat de registru și de storno; `fin.usp_VatRegister_ByPartner` cu tipul partenerului (persoană fizică), regimul special, bonul fiscal și perioada corectată; procedura `fin.usp_VatRegister_InvoiceNumbers`; `InformativeReturns.ComputeD394` cu linia cumulată „Persoane fizice” (pe secțiune și cotă), secțiunea `I` (bonuri fiscale) și `R` (regimuri speciale), rândurile `SERIES` (emise, anulate, lipsă); `InvoiceSeriesCheck`; `ComputeD390` pe perioada corectată; XML-ul cu `tip_partener`, `an_rect`, `luna_rect` și `serieFacturi`; ecranul cu seriile facturilor; testele C4.4b | **Seriile** se citesc din facturile de vânzare emise (fără cele de corecție), cu numărul terminat în cifre: seria e prefixul, numărul e partea numerică; succesiunea se verifică de la începutul anului (numerele lipsă dintre primul și ultimul număr al anului, ultimele 20 listate). **Anulată** e factura stornată în aceeași perioadă. **Persoanele fizice** (partener `PartnerType` 4 sau fără partener și fără cod fiscal) se cumulează pe secțiune și cotă, fără identificare. **Bonurile fiscale** sunt documentele `Sales.FiscalReceipt` și `Pos.Receipt` (fără producător încă). **Corecțiile D390** sunt stornările din perioadă ale documentelor din perioade anterioare, raportate pe perioada documentului corectat. Codurile secțiunilor `I` și `R` și atributele XML se confirmă pe XSD-ul ANAF (RAMAS 4.3) |
| C4.5 | Funcția `fin.ufn_SaftAccountCode` (contul SAF-T al contului sau al celui mai apropiat părinte); procedurile `fin.usp_Saft_Summary` (rezumatul și amprenta: notele și registrul), `_Check` (conturi fără cont SAF-T, parteneri fără cod fiscal sau UE fără prefixul țării, note fără număr), `_ReadMasterData`, `_ReadGeneralLedger` (paginat pe jurnal, după cheia notei și a liniei), `_ReadInvoices` (paginat); `SaftFileGenerator` (fișierul scris în flux într-un fișier temporar, salvat în flux, fără să încarce luna în memorie); `CalculateTaxReturn` acceptă D406 (rândurile = rezumatul perioadei); interogarea `GetSaftChecks`; API `/api/finance/saft-checks`; codurile 51951, 51952 | **Generarea** rulează sincron în comanda „Generează” (nu în job Hangfire cu progres) și verifică întâi problemele blocante (conturi, parteneri); notele fără număr sunt doar avertisment. **Soldurile conturilor** vin din balanță (`IBalanceQuery`, regula 1 din C5). **Facturile** sunt rândurile registrului de TVA grupate pe document (o linie pe cotă); articolele, plățile, segmentele, jobul în fundal și descărcarea în flux au venit cu C4.5b, iar fișierele anuale de active și cele de stocuri rămân (RAMAS 2.13). C4-A9 (2 milioane de linii, 15 minute, 1 GB) rămâne test de performanță neexecutat (RAMAS 3). Structura și spațiul de nume se confirmă pe XSD-ul ANAF (RAMAS 4.3) |
| C4.5b | Migrarea `2026.12.167` (`fin.TaxReturnGeneration`, `fin.InvoiceItemLine`); contractul `AccountingPayload.Items` (`AccountingItemLine`), completat de Vânzări și Achiziții la facturi și reținut la contare (`fin.usp_InvoiceItemLine_Write`); procedurile `fin.usp_TaxReturnGeneration_Queue` (51955), `_Next`, `_Update`, `fin.usp_Saft_Segments`, `_ReadPayments`, `_ReadInvoiceItems`, `fin.usp_Saft_Summary` cu plățile și `_ReadMasterData` cu produsele, `fin.usp_TaxReturn_SaveFile` cu `@Append`; jobul `TaxReturnGenerationJob` (Worker, la fiecare minut) și comanda `CompleteTaxReturnGeneration`; `SaftFileGenerator` pe segmente, cu `Products`, liniile pe articole și `Payments`; setarea `Fin.Saft.SegmentLines`; interogarea `OpenTaxReturnFile` și API `/tax-return-files/{id}/content` (descărcarea în flux); ecranul cu progresul generării; testul C4.5b | **Generarea D406** verifică la cerere aceleași condiții ca pasul „Generează” și problemele blocante, apoi pune cererea în coadă (una activă pe declarație); jobul scrie segmentele în fișiere temporare, cu progresul confirmat pe parcurs, iar comanda finală trece declarația în Generată, salvează segmentele în flux și publică `DeclaratieGenerata` în aceeași tranzacție. O modificare a declarației sau a datelor între timp face generarea să eșueze (51942, 51944), cu mesajul pe declarație; o generare întreruptă de 2 ore se consideră eșuată. **Segmentele** au cel mult `Fin.Saft.SegmentLines` linii de notă (implicit 1.000.000), o notă nu se rupe; primul segment are nomenclatoarele, ultimul documentele sursă. **Articolele** vin de la Vânzări și Achiziții la contarea facturii (codul variantei, cantitatea, unitatea, prețul din document, valoarea și TVA-ul în lei); facturile contate înainte rămân pe rândurile registrului de TVA. **Plățile** sunt notele documentelor de casă și bancă, cu liniile din afara conturilor de trezorerie (contrapartidele), în lei din registru; metoda de plată e `01` la casă și `03` la bancă. Elementele, codurile metodei de plată și împărțirea pe segmente se confirmă pe XSD-ul și ghidul ANAF (RAMAS 4.3); C4-A9 rămâne test de performanță neexecutat (RAMAS 3) |
| C4.5c (02.15 M7.6) | Formularul `D406A` (seed `14_TaxForms`), termenul în calendar, calculul (rezumatul `SaftAssetsComputation` din `ISaftAssetsQuery`), generatorul `SaftAssetsFileGenerator`, procedurile `fin.usp_Saft_ReadSourceEntries` și `fin.usp_Saft_ReadCompanyContact`, setarea `Fin.Saft.ContactPerson` în Setări TVA; testele `SaftAssetsFileGeneratorTests` și `SaftAssetsIntegrationTests` (Mijloace fixe) cu schema ANAF v2.4.9 | **D406 active** e un fișier separat, anual, pe exercițiul financiar, cu antetul `A`: secțiunile obligatorii ale schemei goale, `MasterFiles/Assets` și `SourceDocuments/AssetTransactions` din Mijloace fixe (02.15 M7 precizările M7.6). Antetul are, cum cere schema 2.4.9, persoana de contact (setarea, cu `FirstName` = `NotUsed`), telefonul firmei și conturile IBAN active; lipsa lor oprește generarea (`FIN_SAFT_CONTACT_MISSING`). Fiecare tranzacție trimite prin `TransactionID` la prima notă validată a documentului (numărul ca în `GeneralLedgerEntries`), altfel la numărul documentului. Fără modulul Mijloace fixe formularul nu se calculează |
| C4.6 | Migrarea `2026.11.071` (`fin.ProfitTaxComputation`, `fin.ProfitTaxComputationLine`); tratamentul fiscal livrat al conturilor în seed-ul `09` (6581, 6582 nedeductibile; 6231 limitat; 7611, 7613 neimpozabile); calculul pur `ProfitTax` (regimul de profit și de microîntreprindere); procedurile `fin.usp_ProfitTax_Data`, `_Save`, `_Get`, `_SetPosted`; comenzile `CalculateProfitTax`, `SetProfitTaxManualRow`, `PostProfitTax` (nota 691 = 4411 prin `fin.usp_SystemEntry_Write`), interogarea `GetProfitTax`; `CalculateTaxReturn` acceptă D100 și D101 din fișă; permisiunea `Fin.ProfitTax.Manage` (Contabil șef); API `/api/finance/profit-tax/{an}/{trimestru}`; testele C4-A8 (unitar) și fișa trimestrială (integrare) | **Datele** sunt rulajele cumulate de la începutul anului, fără 691, 698 și fără notele de închidere a claselor 6 și 7. **Limita de protocol** e 2% din rezultatul contabil plus cheltuielile de protocol; alte limite (ajutoare sociale, sponsorizarea ca credit calculat) sunt rânduri manuale (`DEDUCTIONS`, `LOSS`, `CREDITS`, cu motiv). **Impozitul trimestrelor anterioare** e suma contată (sau calculată) a fișelor anterioare din an; trimestrul 4 e calculul anual (D101). **Nota** e SourceKind 4 în jurnalul IN, în ultima zi a trimestrului, după închiderea operativă a lunii (51954), rescrisă la o nouă contare. **Regimul și cota** vin din setările firmei `Fin.Tax.ProfitRegime` și `Fin.Tax.Rate` (implicit profit, 16%; microîntreprindere 1%), nu din Nucleu, și nu au încă ecran; seed-ul aplică tratamentul fiscal doar conturilor rămase pe cel implicit. Regimul pe perioade, limitele versionate, pierderea fiscală și XML-ul D100/D101 au venit cu C4.6b |
| C4.6b | Migrarea `2026.12.168` (`fin.ProfitTaxRule` versionat pe data de vigoare, `fin.ProfitTaxRegime` pe perioade, tratamentele fiscale 5 cheltuieli sociale și 6 sponsorizări, regimul vechi din setări mutat în istoric, 6582 pe sponsorizări); seed-ul `21` (cota de profit, protocolul 2%, cheltuielile sociale 5% din salarii, sponsorizarea 0,75% din cifra de afaceri și 20% din impozit, pierderea recuperată 70% din profit și 5 ani de la 2024, cota și plafonul microîntreprinderii, codurile obligațiilor D100 și D101; 6458 pe cheltuieli sociale); `ProfitTax.Compute` cu regulile și bazele (rândurile `SOCIAL_OVER`, `FISCAL_RESULT`, `LOSS_AVAILABLE`, `SPONSORSHIP`, `MICRO_EXCEEDED`) și `ProfitTax.AvailableLoss`; procedurile `fin.usp_ProfitTax_Data` (regimul în vigoare, salariile 641, cifra de afaceri 70x, cursul EUR, regulile, anii anteriori), `_RowAccounts`, `fin.usp_ProfitTaxRegime_List`, `_Save` (51956), `fin.usp_ProfitTaxRule_List`; comenzile `SaveProfitTaxRegime`, interogările `GetProfitTaxSettings`, `GetProfitTaxRowAccounts`; generatoarele `D100XmlGenerator` și `D101XmlGenerator`; API `/profit-tax/settings`, `/profit-tax/regimes`, `/profit-tax/{an}/{trimestru}/rows/{rând}/accounts`; ecranul cu regimul pe perioade, regulile în vigoare, rândurile detaliate pe conturi (cu legătura spre fișa contului) și avertismentul plafonului; testele de domeniu, XML și integrare | **Regimul** vine din `fin.ProfitTaxRegime` (în vigoare la sfârșitul trimestrului, de la începutul unei luni; cota proprie opțională, altfel cea legală din reguli), cu setările vechi doar ca rezervă; nu se schimbă peste un trimestru al cărui impozit e contat (51956), nu din Nucleu. **Limitele**: protocolul din regula `PROTOCOL_PCT`; cheltuielile sociale peste procentul din salariile 641 se adaugă; sponsorizările (tratamentul 6) sunt nedeductibile și se scad din impozit în limita minimului dintre procentul din cifra de afaceri 70x și procentul din impozit; reportarea sponsorizărilor nescăzute (5 ani) rămâne rândul manual `CREDITS`. **Pierderea fiscală** de recuperat vine din fișele trimestrului 4 ale anilor anteriori (rezultatul fiscal negativ, recuperat în ordinea vechimii, în anii regulii `LOSS_YEARS` de la sfârșitul anului pierderii) și se recuperează automat în limita `LOSS_PROFIT_PCT`; rândul manual `LOSS` o înlocuiește. **Microîntreprinderea**: veniturile cumulate peste plafonul în euro (la cursul BNR din ultima zi a anului precedent) apar pe rândul `MICRO_EXCEEDED`, iar regimul se schimbă manual din setări; condițiile de salariați și de acționariat nu se verifică. **D100** are un element `obligatie` cu codul din reguli (103 profit, 121 microîntreprindere cu cota), impozitul datorat, cel deductibil și cel de plată; **D101** pune rândurile fișei anuale pe rândurile P (fără separarea activității financiare); codul bugetar, numărul de evidență, CAEN și declarantul se completează la validarea cu DUKIntegrator (02.14). Valorile legale și codurile obligațiilor vin din surse secundare și se confirmă pe Codul fiscal și pe XSD-urile ANAF în vigoare (RAMAS 4) |
| C4.7 | Ecranele `DeclarationsPages`: Calendar declarații (c4-01: termenele lunii, numărătorile, generarea calendarului, panoul declarației cu fișierele, verificarea, generarea și înregistrarea depunerii), Decont TVA (c4-02: rândurile pe secțiuni, comparația cu P300 și explicațiile), Jurnale de TVA (c4-03: vânzări / cumpărări, totalurile pe tip de operațiune), SAF-T (c4-04: verificările pe categorii, rezumatul, panoul), Impozit pe profit (c4-05: trimestrele și anul, rândurile manuale cu motiv, contarea); modelul `taxModel`; interogarea `FindTaxReturn` (API `GET /api/finance/tax-returns`); meniul Declarații | Calendarul pe firmele grupului, exportul Excel, recipisa din ecran, documentele rândurilor, avertismentul documentelor care așteaptă redeschiderea lunii și conturile nedeductibile au venit cu C4.7b; descărcarea P300 rămâne la Integrări (02.14). Sumele rămân text, fără calcule în browser (numărătorile din antet sunt doar număr de declarații) |
| C4.7b | Procedurile `fin.usp_TaxCalendar_Group` (firmele active la care utilizatorul are `Fin.Tax.View`, prin `core.fn_UserCompanies`), `fin.usp_TaxReturn_RowDocuments` (documentele unui rând intern sau al formularului, din maparea versiunii), `fin.usp_PostingQueue_Waiting`, `fin.usp_GlAccount_TaxTreatments`, `_SetTaxTreatment`; interogările `GetGroupTaxCalendar`, `ExportTaxCalendar` (Excel prin `ISpreadsheetFiles`), `GetTaxReturnRowDocuments`, `GetWaitingTaxDocuments`, `GetTaxTreatmentAccounts` și comanda `SetAccountTaxTreatment` (`Fin.Account.Manage`); validarea recipisei la depunere (PDF, cel mult 10 MB); API `/tax-calendar/group`, `/tax-calendar/export`, `/tax-returns/{id}/rows/{rând}/documents`, `/tax-waiting-documents`, `/tax-treatment-accounts`; ecranele: calendarul pe firma curentă sau pe toate firmele, exportul Excel, recipisa PDF din ecran, documentele rândurilor D300 și ale rândurilor P300 peste prag (cu legătura spre notă), avertismentul documentelor din „De contat” respinse pe luna închisă (decont și jurnale de TVA), conturile cu tratament fiscal special (c4-05); testul C4.7b în testul decontului de TVA | **Calendarul pe grup** e doar consultare: panoul declarației și acțiunile rămân pe firma curentă. **Documentele care explică diferențele P300** sunt documentele rândului din registrul de TVA, în ordinea descrescătoare a valorii (cel mult 500), nu o potrivire factură cu factură: P300 nu are încă detaliul pe factură (Integrări, 02.14). **Documentele care așteaptă** sunt rândurile cozii „De contat” în așteptare cu motivul perioadă închisă și data contabilă în lună; registrul de TVA se scrie odată cu nota, deci ele lipsesc din decont până la contare. **Tratamentul fiscal** se schimbă pe cont, cu `RowVersion` (51801, 51802), și se aplică la următorul calcul al fișei; seed-ul nu suprascrie tratamentele schimbate |

| C4.6c | `SaftAssetsFileGenerator`, `D101XmlGenerator`, setările declarantului și CAEN (`Fin.Tax.DeclarantLastName`, `Fin.Tax.DeclarantFirstName`, `Fin.Tax.DeclarantFunction`, `Fin.Tax.Caen`, în `VatSettings` și pe cardul setărilor) (13.12.2026, planul Mijloacelor fixe 5.4) | Validate cu DUKIntegrator (D406Validator J2.2.18, D101Validator J11.0.4). D406 active: secțiunile fără date goale, `SupplierID` „00”/„01”/„02” + cod. D101: opțiunile nebifate, `Data_I`/`Data_S`, scadența ZZLLAA (ziua 25 a lunii a șasea după sfârșitul exercițiului, regula R17), codul bugetar `20470101XX` (al structurii; DUK nu îl verifică), numărul de evidență cu suma de control, CIF-ul numeric, declarantul și CAEN (lipsind, `FIN_D101_DECLARANT_MISSING`), rândurile structurii 2024+ și suma de control R19 |
| C4.5d | Procedurile `fin.usp_Saft_ReadGeneralLedger`, `fin.usp_Saft_Segments`, `fin.usp_Saft_Summary` și `fin.usp_Saft_ReadMasterData` (13.12.2026, planul Mijloacelor fixe 5.4) | Postările în partidă simplă din clasa 8 (`IsOffBalance`) și cele din clasa 9 (`IsManagement`) nu intră în `GeneralLedgerEntries`, în segmente și în totaluri (numărul notelor, rulajele); nota numai cu astfel de linii lipsește din fișier. Conturile de clasa 8 rămân în `GeneralLedgerAccounts` cu soldurile, clasa 9 nu apare. Sursa: întrebările frecvente SAF-T v1.2 și ghidul contribuabilului D406 (ANAF). Amprenta datelor (51944) rămâne pe toate notele |
