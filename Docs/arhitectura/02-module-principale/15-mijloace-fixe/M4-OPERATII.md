# ERP · 02.15 Mijloace fixe și obiecte de inventar · M4 Operații: mișcări, modernizări, deprecieri, reevaluări, conservare, compunere și descompunere

27 noiembrie 2026 · Aurelian · **✓ Aprobat autonom (27.11.2026)** (lucru autonom cerut de Aurelian; deciziile 1–12 adoptate pe recomandare). A patra din cele 7 părți ale modulului 02.15. Compunerea și descompunerea au fost adăugate la M4 la cererea lui Aurelian (27.11.2026).

Schema `fa`, prefix `Erp.FixedAssets`, erorile M4 în plaja `65400–65599`. Această parte acoperă **tot ce se întâmplă cu un bun între punerea în funcțiune și ieșire**: bonul de mișcare (loc, responsabil, centru de cost), modernizarea (din factură, din investiție sau manuală), deprecierea și reluarea ei, reevaluarea (ocazională și în masă), schimbarea duratei sau a estimării, reclasificarea între grupe, conservarea și repunerea în funcțiune, **compunerea** (mai multe fișe devin una) și **descompunerea** (o fișă devine mai multe). Documente părinte: [M1](M1-CONFIGURARE.md) §3.2 (tranzacțiile `BMF`, `MVM`, `CNS`, `CDM`), §3.5 (grupele), §3.9 (modelele de contare), §3.11 (setările de conservare și reevaluare); [M2](M2-REGISTRU-INTRARI.md) (fișa, regimurile, jurnalul valorilor, componentele); [M3](M3-AMORTIZARE.md) (planul, recalcularea prospectivă). Reguli de cod: [Bune practici](../../bune-practici/BUNE_PRACTICI.md).

**Ce trebuie știut înainte de citire (context autonom):**

- Produs ERP on-premise, SQL Server case sensitive (`SQL-21`), .NET 10 + MediatR, Dapper și proceduri stocate, **fără ORM**, fără componente plătite.
- Fișa (`fa.Asset`) nu se editează pentru nimic din ce are efect în valoare, loc sau amortizare. Toate schimbările se fac prin **documente** cu tranzacție (Nucleu §3.6), care se validează, scriu în jurnalul valorilor (`fa.AssetLedger`, M2 §2 regula 2) sau în istoricul locului (`fa.AssetPlacement`) și publică evenimente cu blocul `Accounting` (C2). Fiecare document poate avea **mai multe fișe** pe linii.
- După orice operație de valoare sau durată, planul de amortizare se recalculează **prospectiv** (M3 §2 regula 4): valoarea rămasă se împarte pe lunile rămase, lunile trecute nu se schimbă. Recalcularea se face în aceeași tranzacție cu validarea documentului.
- **Data operației** trebuie să fie după ultima lună cu amortizare validată pentru fișă (`65402`): o operație cu efect din octombrie nu se mai poate valida după ce octombrie are `AML` validat; se înregistrează cu data primei luni deschise.
- Regimurile: operațiile se aplică implicit pe `BOOK` și `TAX`; reevaluarea se aplică pe `TAX` doar dacă grupa are `RevaluationAffectsTax = 1` (clădiri, terenuri, M1 §3.5); deprecierea e doar contabilă (`BOOK`, și `IFRS` dacă e activ).

## 1. Scop și perimetru

| Zonă | Ce face M4 | Ce NU face (și cine face) |
| --- | --- | --- |
| Mișcări | Bonul de mișcare pentru unul sau mai multe bunuri: locație, gestiune, responsabil, centru de cost, departament; predare-primire semnată | Mutarea obiectelor de inventar în folosință (M6); transferul în altă firmă a grupului (M5, `IMF-GRP`) |
| Modernizări | Creșterea valorii din factură (coada „Imobilizări de preluat”), din investiția în curs sau din producție proprie; componentă nouă sau valoare adăugată părintelui | Reparațiile (cheltuială, A5) |
| Depreciere | Ajustarea pentru depreciere (`29xx`) și reluarea ei, cu raport de evaluare | Testul de depreciere ca atare (făcut de evaluator) |
| Reevaluare | Ocazională pe o fișă și în masă pe filtre, cu import din raportul evaluatorului; metoda netă sau brută (M1 §3.11) | Transferul lunar al surplusului (M3) |
| Estimări | Schimbarea duratei, a metodei contabile, a valorii reziduale sau a totalului de unități | Metoda fiscală (blocată după prima amortizare, M1 `65005`) |
| Reclasificare | Mutarea în altă grupă (alt cont `21x` / `28xx`), cu notă între conturi | Trecerea în obiecte de inventar (M5, `IMF-OB`) |
| Conservare | Punerea în conservare și repunerea în funcțiune, cu suspendarea amortizării pe regimurile din setare | — |
| Restructurare | Compunerea și descompunerea fișelor, cu proces-verbal | Componentele la intrare (M2 §3.6) |

## 2. Model de domeniu

```
 fa.AssetTransfer (BMF) ──── fa.AssetTransferLine × N        (fișă: loc vechi → loc nou)            → fa.AssetPlacement (rând nou)
 fa.AssetValueChange (MVM) ─ fa.AssetValueChangeLine × N     (fișă × regim: delta brut, amortizare, depreciere, rezervă, durată)
                                                                → fa.AssetLedger + plan nou (M3)
 fa.AssetConservation (CNS) ─ fa.AssetConservationLine × N   (fișă: de la / până la, regimuri suspendate) → fa.AssetBook.IsSuspended
 fa.AssetRestructure (CDM) ─┬ fa.AssetRestructureSource × N  (fișe care se închid sau se micșorează)
                            └ fa.AssetRestructureTarget × N  (fișe care se creează sau cresc, cu procent sau valoare)
```

Reguli de business:

1. **O operație = un document cu tranzacție.** Fiecare fel de operație are tipul lui de document (`BMF`, `MVM`, `CNS`, `CDM`) și tranzacțiile din M1 §3.2; documentul are antet, linii, stare (1 Ciornă · 3 Validat · 8 Stornat · 9 Anulat), atașamente și audit.
2. **Valorile rămân în jurnal.** Fiecare linie validată scrie un rând în `fa.AssetLedger` pe fiecare regim afectat, cu tipul mișcării (`IMPROVEMENT`, `IMPAIRMENT`, `IMPAIRMENT_REVERSAL`, `REVALUATION`, `RECLASS_OUT` / `RECLASS_IN`, `MERGE_OUT` / `MERGE_IN`, `SPLIT_OUT` / `SPLIT_IN`). Schimbările de durată, metodă și conservare nu au sumă, dar creează o versiune nouă a planului.
3. **Stornarea se face doar pe ultima operație.** Un document validat se stornează dacă nu există, pe aceleași fișe, o operație sau o amortizare validată ulterioară (`65490`). Altfel se face o operație inversă.
4. **Locul are istoric, fără suprapuneri.** Bonul de mișcare închide rândul curent din `fa.AssetPlacement` la data bonului și deschide unul nou. Amortizarea lunii merge pe centrul de cost valabil la sfârșitul lunii (M3 decizia 4).
5. **Compunerea și descompunerea nu schimbă totalurile.** Suma valorilor brute, a amortizării, a deprecierii și a rezervei pe fiecare regim e aceeași înainte și după (`65473`, `65482`). Nota contabilă apare doar dacă grupele sursă și țintă au conturi diferite.
6. **Operațiile cer documentul justificativ.** Deprecierea, reevaluarea și schimbarea duratei cer un atașament (raport de evaluare, decizie, notă de fundamentare) când setarea `RequireJustification` a tranzacției e activă (implicit da, `65430`).

## 3. Entități și documente

### 3.1 Bonul de mișcare (`fa.AssetTransfer`, `BMF`)

**Antet**: tranzacția `BMF-MAN`, numărul, data, motivul (nomenclatorul `TransferReason`: reorganizare, angajat nou, plecare, reparație, alt sediu), predătorul și primitorul (implicit responsabilii), starea, semnăturile (PDF semnat atașat sau confirmarea primitorului în aplicație).

**Linia**: fișa, locul vechi (citit, nu editat), locul nou: `LocationId`, `ResponsibleEmployeeId`, `CostCenterId`, `DepartmentId`, `CustodyId` (gestiunea de mijloace fixe, opțional). Selecția în masă: toate fișele unui responsabil, ale unei locații sau dintr-un filtru salvat (folosită la plecarea unui angajat, împreună cu M6).

**Validarea**: scrie `fa.AssetPlacement`; publică `MijlocFixMutat` v1. Fără notă contabilă implicit. Cu analitice pe loc sau gestiune (`PlacementAccountAnalytics` > 0 sau `CustodyAccountAnalytics`, M1 §3.11), publică și `Accounting` cu mutarea valorii brute, a amortizării și a deprecierii între analitice (`21x.TM` = `21x.CJ`, `28xx.CJ` = `28xx.TM`).

**Confirmarea primitorului**: dacă tranzacția cere confirmare (`RequireReceiverConfirmation`), bonul validat rămâne „în așteptarea primirii” până confirmă primitorul (în aplicație sau prin scanarea etichetei); locul se schimbă la data bonului, dar raportul „bunuri neconfirmate” îl arată administratorului de patrimoniu.

**Precizări de implementare (M4.1, 10.12.2026; propuneri, nu decizii validate):**
- Nomenclatorul `TransferReason` este `fa.AssetReason` cu `Kind = 7` (M1 §3.10), cu motivele livrate `REORG`, `ANG-NOU`, `PLECARE`, `REPARATIE` și `ALT-SEDIU`.
- `RequireReceiverConfirmation` este cheia `requireReceiverConfirmation` din `DefaultsJson` al tranzacției `BMF-MAN`, fără coloană nouă în Nucleu. La validare se copiază pe bon (`RequiresReceipt`). Confirmarea se face pe linie, prin scanarea etichetei sau pentru toate liniile odată. Responsabilul de loc fără `Transfer.Validate` confirmă numai ca primitor al bonului sau ca responsabil nou al liniei.
- Stornarea bonului cere `FixedAssets.Transfer.Validate`. `Operation.Reverse` rămâne pentru modificările de valoare, conservare și restructurare.
- Pe un loc nou, un câmp gol înseamnă „fără”, nu „neschimbat”: ecranul pornește de la locul curent.
- **Analiticele pe loc și gestiune (M4.1b; decizia responsabilului proiectului din 10.12.2026; forma propusă și aprobată autonom):**
  - Analiticul e sufixul contului grupei: `<cont>.<loc>.<gestiune>`, de exemplu `2131.CJ.G01`. „Locul” e codul locației (`PlacementAccountAnalytics = 1`) sau al punctului de lucru al locației (`= 2`). Gestiunea e codul din nomenclatorul firmei `CUSTODY` (`fa.AssetCustody`), dacă `CustodyAccountAnalytics = 1`. Se aplică numai la cheile `FixedAsset`, `AccumulatedDepreciation` și `ImpairmentAllowance` (21x, 28xx, 29x); cheltuielile și contul de pe linie rămân neschimbate.
  - Modulul trimite segmentele (`AccountingComponent.AccountAnalytic`), iar Finanțele lipesc sufixul la contul găsit pe grupă. Contul analitic trebuie să existe în planul de conturi; altfel nota intră în coada „De contat” (`AccountInvalid`), cu contul lipsă.
  - Bonul de mișcare: `CustodyId` pe linie și pe `fa.AssetPlacement`. Pe fiecare linie la care analiticul se schimbă, nota `MijlocFixMutat` mută soldurile BOOK: `21x.nou` = `21x.vechi` (valoarea brută), `28xx.vechi` = `28xx.nou` (amortizarea cumulată), `29x.vechi` = `29x.nou` (deprecierea). Stornarea face aceeași notă cu semn opus. Un bon care nu schimbă analiticul nu are notă.
  - Amortizarea lunii se contează pe analiticul locului valabil la sfârșitul lunii (`fa.fn_AssetAccountAnalytic`). Celelalte evenimente cu fișă (intrarea, modernizarea etc.) primesc analiticul fișei la data contării, la consumator. O fișă încă neașezată ia primul ei loc.
  - Un segment cerut care lipsește (loc fără locație, fără gestiune) lasă analiticul gol, deci nota merge pe contul sintetic și intră în coadă.
- **Gestiunea la intrare și nota de repartizare (M4.1c; deciziile responsabilului proiectului din 10.12.2026; forma propusă și aprobată autonom):**
  - **Gestiunea la intrare:** se alege pe linia intrării, inclusiv la preluarea inițială (coloana „Gestiune (cod)” a fișierului). La validare se copiază pe locul fișei.
  - **Gestiunea la punerea în funcțiune:** se alege pe linia PIF-ului și completează locul fișei care nu are încă gestiune. O gestiune diferită de cea a locului se schimbă numai prin bonul de mișcare (`65117`), fiindcă numai bonul face nota de mutare între analitice.
  - **Componenta creată la modernizare** copiază și gestiunea părintelui.
  - **Validarea intrării** cere locația (analitic pe loc) și gestiunea (analitic pe gestiune) pe fiecare linie (`FA_PLACEMENT_REQUIRED`), ca nota să nu ajungă în coadă din lipsa lor; preluarea inițială nu are notă și nu le cere. Gestiunea se pune și la decontarea investiției în curs.
  - **Conturile analitice** se creează manual în planul de conturi (decizia din 10.12.2026).
  - **Nota de repartizare** (`fa.AnalyticAllocation`, ecran în Configurare › Mijloace fixe, sub setări, cât timp analiticele sunt active):
    - la o dată aleasă, soldul BOOK al fiecărei fișe trece de pe contul sintetic al grupei pe analiticul ei: `21x.<loc>.<gestiune>` = `21x`, `28xx` = `28xx.<loc>.<gestiune>`, `29x` = `29x.<loc>.<gestiune>`;
    - soldul e cel din registrul fișei până la luna datei, iar analiticul e cel de la data repartizării;
    - previzualizarea arată fișele fără analitic complet; acestea nu intră în notă;
    - documentul se creează direct validat, fără serie (referința notei e `REP-<Id>`), cu evenimentul `MijloaceFixeRepartizate`;
    - nota e o reclasificare (`IsReclassification`, C2 4.1), ca să poată credita contul sintetic care are deja analitice;
    - o singură repartizare nestornată pe firmă (`65407`); stornarea pune soldul înapoi pe contul sintetic.
- **Formularul 14-2-3A (pasul M4.10).** Sursa e verificată în [anexele 2 și 3 la OMFP 2634/2015](anexe2_3ordin2634_2015.pdf). Anexa 2 spune la ce servește bonul: predare-primire între două locuri de folosință, însoțirea bunului la transport și înregistrarea la responsabil și în contabilitate. Modelul din anexa 3 are:
  - antetul: numărul documentului, data eliberării, predătorul și primitorul;
  - textul „Subsemnații din partea … și din partea … am procedat la predarea-primirea mijloacelor fixe în baza … din …”;
  - liniile: nr. crt., denumirea și caracteristicile tehnice, numărul de inventar, bucăți, valoarea de inventar;
  - semnăturile subunității predătoare și ale celei primitoare (nume, semnătură), plus „Aprobat” (data, semnătura).

  Se tipărește cu QuestPDF din bonul validat, după cum urmează:
  - predătorul și primitorul sunt locurile de folosință;
  - „în baza” primește motivul și observațiile bonului;
  - valoarea de inventar e valoarea brută BOOK și se tipărește numai cu permisiunea de valori.

  Precizări M4.10 (10.12.2026): bonul se tipărește din lista bonurilor (butonul „Bon 14-2-3A (PDF)”, `GET /api/fixed-assets/transfers/{id}/pdf`), din orice stare în afară de anulat; ciorna apare ca „(ciornă)”, iar bonul stornat e marcat „STORNAT”. Datele firmei sunt cele valabile la data bonului (`ICompanyDirectory`). Sub linii se tipăresc responsabilii vechi și noi, când există.
- **Rămase:** lista „Rămase de făcut” din planul părții (secțiunea 5).

### 3.2 Documentul de modificare a valorii (`fa.AssetValueChange`, `MVM`)

Un singur tip de document pentru toate operațiile de valoare și estimare, cu felul dat de tranzacție (M1 §3.2). Antetul: tranzacția, numărul, data, data efectului (prima zi a lunii de la care se aplică planul nou, implicit luna următoare datei), motivul, atașamentele. Linia: fișa, regimul (sau „toate”), valorile vechi (citite din jurnal), valorile noi sau delta, durata nouă.

| Tranzacție | Ce face pe linie | Jurnal | Nota (C2, M1 §3.9) |
| --- | --- | --- | --- |
| `MVM-MOD` (din factură) | Adaugă valoarea liniei de factură la fișă sau creează o **componentă nouă** (dacă grupa are `ComponentPolicy = 1` și utilizatorul alege „componentă”) | `IMPROVEMENT` pe `BOOK` și `TAX` | `21x` = `231.PRL` |
| `MVM-MODM` (manuală, din investiție) | Ca mai sus, cu sursa investiția în curs sau producția proprie | `IMPROVEMENT` | `21x` = `231` sau `21x` = `722` |
| `MVM-DEP` (depreciere) | Valoarea recuperabilă introdusă; deprecierea = valoarea netă − valoarea recuperabilă | `IMPAIRMENT` pe `BOOK` (și `IFRS`) | `6813` = `29xx` |
| `MVM-DEPR` (reluare) | Generată din deprecierea validată; cel mult deprecierea existentă (`65421`) | `IMPAIRMENT_REVERSAL` | `29xx` = `7813` |
| `MVM-REV` / `MVM-REVM` (reevaluare) | Valoarea justă introdusă sau importată; diferența față de valoarea netă | `REVALUATION` pe `BOOK` (și `TAX` dacă `RevaluationAffectsTax`) | Creștere: `28xx` = `21x` (metoda netă), `21x` = `105` (sau `7813` până la descreșterea anterioară recunoscută ca cheltuială); descreștere: `105` = `21x` până la rezerva existentă, apoi `6813` = `21x` |
| `MVM-DNU` (estimare) | Durata totală nouă, metoda contabilă nouă, valoarea reziduală nouă sau totalul de unități nou | Fără sumă; plan nou | Fără notă |
| `MVM-RCL` (reclasificare) | Grupa nouă (și clasa, dacă se schimbă); verifică conturile | `RECLASS_OUT` / `RECLASS_IN` | `21x` nou = `21x` vechi; `28xx` vechi = `28xx` nou; `29xx` la fel |

**Modernizarea**, reguli:

- Valoarea se adaugă la valoarea brută pe ambele regimuri. Pe `BOOK`, planul nou împarte valoarea rămasă pe durata rămasă sau pe o durată nouă (câmp opțional pe linie, „modernizarea prelungește durata”). Pe `TAX`, conform Codului fiscal: valoarea modernizării se amortizează pe durata rămasă sau pe o durată nouă în limita clasei (art. 28).
- **Componentă nouă** (doar pe `BOOK`, abordarea pe componente din OMFP 1802): se creează fișa `MF 000412/2` cu durata ei; pe `TAX`, valoarea se adaugă la fișa părinte (legea fiscală nu are componente). Fișa componentă are regimul `TAX` cu profilul `NONE`, iar raportul contabil vs fiscal (M3) arată diferența pe părinte.
- Sursa din factură consumă linia din coada „Imobilizări de preluat” (grupul `ASSET_IN`, M2 §3.3); o linie nu se consumă de două ori (`65411`).
- **Precizări de implementare (M4.2, 10.12.2026; propuneri aprobate autonom, de confirmat cu contabilul):**
  - Luna de efect (`EffectiveMonth`) e prima zi a lunii, implicit luna următoare datei documentului. Planul se reface din luna de efect. Lunile dinainte rămân cu sumele din planul curent, iar valoarea lor nu se mai împarte o dată.
  - `RemainingLifeMonths` pe linie e durata rămasă de la luna de efect. Durata totală nouă a regimului e: lunile scurse + lunile până la efect + durata rămasă. Câmpul gol păstrează durata. La un bun amortizat complet, durata e obligatorie (`65412`); bunul revine din starea 4 în funcțiune, iar stornarea îl readuce.
  - Pe `TAX`, durata rămasă nu poate depăși durata maximă a clasei (`MaxLifeYears × 12`, `65440`).
  - Componenta nouă:
    - pe `BOOK` (și `IFRS`), copiază profilul părintelui cu durata rămasă și începe în luna de efect;
    - pe `TAX`, primește profilul `NONE` cu durata 0, iar valoarea fiscală intră pe părinte;
    - locul îl copiază de la părinte;
    - nu se acceptă pe o fișă care e deja componentă (`65406`).
  - Producția proprie (`722`) ia centrul de cost din locul bunului: contul cere dimensiunea `COST_CENTER`.
  - Sursa „investiție în curs” (`MVM-MODM` cu investiția aleasă) decontează din grupul `SETTLE_CIP` cu nota `21x` = `231.INV`. Testele de integrare nu o acoperă încă; intră în E2E-ul M4.9.
  - Evenimentul `LinieImobilizarePreluata` nu se publică: coada M2 citește starea din legăturile documentelor (`ASSET_IN`).
  - *Precizare D5 (13.12.2026; decizia responsabilului proiectului, plan 5.3, punctul 5):* în coada „Imobilizări de preluat” (m2-03), liniile facturilor au butonul „Adaugă ca modernizare” (dreptul `FixedAssets.ValueChange.Create`): deschide ciorna nouă din „Modernizări” cu tranzacția din factură aleasă, iar linia facturii se pune pe prima fișă adăugată (fișa modernizată se alege în ecran; coada nu are o propunere de fișă). Liniile NIR-urilor nu au butonul.

**Deprecierea și reluarea ei**, precizări de implementare (M4.3, 10.12.2026; propuneri aprobate autonom, de confirmat cu contabilul):

- Pe linie se introduce fie valoarea recuperabilă din raport (`RecoverableValue`), fie direct suma. Suma finală se calculează la validare, din valoarea netă `BOOK` de atunci: deprecierea = valoarea netă − valoarea recuperabilă; reluarea = valoarea recuperabilă − valoarea netă. Suma rămâne pe linie (`Amount`). Fără efect (sumă ≤ 0): `65410`.
- Deprecierea se scrie pe `BOOK`. Pe `IFRS` se scrie numai când linia are valoarea recuperabilă: valoarea netă `IFRS` − valoarea recuperabilă, dacă e pozitivă. `TAX` nu se schimbă (deprecierea nu e deductibilă). Se depreciază numai fișele în funcțiune sau în conservare.
- Reluarea (`MVM-DEPR`) se creează din deprecierea validată („Reluare depreciere”, `ImpairmentId` pe comandă). Fiecare linie se leagă de linia aceleiasi fișe din depreciere (`SourceDocumentType`/`SourceLineId`), fără legături în Nucleu. Limita `65421` e cel mult ce a rămas din deprecierea sursă după reluările validate și cel mult deprecierea curentă a fișei. Pe `IFRS`, reluarea e în limita deprecierii `IFRS`.
- Justificarea (`65430`): cel puțin un atașament pe document (`core.Attachment`, tipul `FixedAssets.AssetValueChange`), cerut la depreciere și la reluare. Tranzacția o oprește numai cu `"requireJustification": false` în `DefaultsJson`. Atașamentele se adaugă cât timp documentul e ciornă și nu se șterg.
- Nota: componenta `AssetImpairment`, cu operația `IMPAIRMENT` („`6813` = `29xx`”, `6813` cu centrul de cost al locului) sau `IMPAIRMENT_REVERSAL` („`29xx` = `7813`”). Contul `29xx` e al grupei, cu analiticul de loc și gestiune dacă e activ. Stornarea vine cu sumele de semn opus.
- Ecranul m4-03 („Deprecieri”) e separat de „Modernizări”; tabul „Reluări” din machetă e un filtru al listei (*Precizare D5*, 13.12.2026): Toate, Deprecieri, Reluări.

**Reevaluarea**, reguli:

- **Metoda netă** (implicită, M1 §3.11 `RevaluationMethod = 1`): amortizarea cumulată se elimină din valoarea brută (`28xx` = `21x`), apoi valoarea netă se aduce la valoarea justă; noua valoare brută = valoarea justă, amortizarea cumulată = 0, durata rămasă neschimbată (sau nouă, din raport).
- **Metoda brută** (`RevaluationMethod = 2`): valoarea brută și amortizarea cumulată se recalculează proporțional cu indicele (valoarea justă / valoarea netă).
- Deprecierea existentă se închide la reevaluare (`29xx` = `21x`), înainte de calculul diferenței.
- Rezerva din reevaluare se ține pe fișă (`ReserveDelta` în jurnal), ca transferul lunar în `1175` (M3) și cel de la ieșire (M5) să fie pe bun.
- **În masă** (`MVM-REVM`): selecție pe filtre (grupă, locație, clasă), apoi import CSV din raportul evaluatorului (număr de inventar, valoare justă, durata rămasă opțională). Liniile fără valoare justă rămân neschimbate și apar ca avertisment; documentul se validează doar întreg.

**Reevaluarea**, precizări de implementare (M4.4, 10.12.2026; propuneri aprobate autonom, de confirmat cu contabilul):

- Pe linie se introduce valoarea justă din raport (`RecoverableValue`, obligatorie) și, opțional, durata rămasă nouă; efectul îl calculează la validare `RevaluationCalculator` (C#), din soldurile de atunci, pe `BOOK`, pe `IFRS` și pe `TAX` numai la grupele cu `RevaluationAffectsTax`. Variația netă `BOOK` rămâne pe linie (`Amount`). Se reevaluează fișele în funcțiune, în conservare sau amortizate complet (acestea cer durata rămasă nouă, `65412`, și revin în funcțiune).
- Metoda brută pe o valoare netă zero se aplică drept metoda netă (indicele nu există).
- Creșterea recuperează întâi cheltuiala recunoscută de reevaluările anterioare ale aceluiași regim (`7813`), restul merge în rezervă; scăderea consumă întâi rezerva fișei, restul pe `6813` (cu centrul de cost al locului).
- Transferul lunar (`RevaluationSurplusTransfer = 1`): cota lunii din planul curent minus cota planului dinaintea primei reevaluări a regimului (`HistoricalDepreciation`), cel mult rezerva rămasă; pe `TAX` suma e rezerva devenită impozabilă (`RevaluationReserveTaxable`; în Finanțe rândul fișei `REVALUATION_RESERVE_TAXABLE`, adăugat la rezultatul fiscal, și `P8` în D101, element similar veniturilor după art. 26 alin. (6) și normele, pct. 5 alin. (2) lit. b); legat la 12.12.2026 pe structura D101 a OPANAF 206/2025, corectată la 26.01.2026). Suma cuprinde și rezerva `TAX` rămasă la ieșirile validate din an pe care valoarea fiscală rămasă e deductibilă: vânzarea, transferul în grup și casarea (art. 26 alin. (6), „la momentul scăderii din gestiune”); donația, aportul și lipsa nu intră până la confirmarea contabilului. Cu `RevaluationSurplusTransfer = 2` nu se transferă lunar; rezerva rămasă se transferă la ieșire (M5).
- Justificarea `65430` se cere ca la depreciere.

**Reevaluarea în masă**, precizări de implementare (M4.5, 10.12.2026; propuneri aprobate autonom):

- Filtrul (grupa, locul, gestiunea din amplasarea curentă; fără filtru, toate) dă liniile ciornei, fără valori; documentul are cel mult 1000 de fișe. *Precizare D5 (13.12.2026):* filtrul are și clasa din catalog (codul, fără majuscule), cu toate subclasele ei (`fa.usp_AssetValueChange_RevaluationCandidates`, `@ClassificationCode`); fișele fără clasă nu intră. Păstrarea filtrului pe document și reclasificarea unei grupe întregi sunt amânate (plan 5.6).
- Importul (CSV sau, din 13.12.2026, *Precizare D5*, prima foaie a unui fișier Excel `.xlsx` cu aceleași coloane A–D, de la rândul 1; numărul de inventar cu formatul celulei, sumele numerice independente de limba calculatorului) completează liniile documentului: „în afara filtrului” înseamnă o fișă care nu e linie a documentului (`65431`). Un rând greșit oprește tot importul; mesajul listează rândurile greșite. Un import nou suprascrie valorile fișelor din fișier și le păstrează pe celelalte.
- Liniile fără valoare justă rămân în ciornă (avertisment în previzualizare); validarea cere documentul întreg (`65406`), deci se completează sau se scot.
- Nota pe grupă din previzualizare e orientativă (conturile grupei); nota reală e cea a reevaluării (M4.4), pe fișă.

**Schimbarea estimărilor și reclasificarea**, precizări de implementare (M4.6, 10.12.2026; propuneri aprobate autonom):

- `MVM-DNU` (felul `ESTIMATE`): fiecare linie numește regimul și cel puțin o estimare nouă (durata rămasă, profilul de amortizare, valoarea reziduală, unitățile totale la metoda pe unități). Pe `TAX` se schimbă numai durata, iar durata totală rezultată trebuie să fie în intervalul clasei din catalog (`65440`); profilul trebuie să fie activ și permis pe regim. Valoarea reziduală nu depășește valoarea netă. Fără sumă și fără notă: planul se recalculează de la luna efectului, iar fișa amortizată complet revine în funcțiune când primește o durată nouă.
- `MVM-RCL` (felul `RECLASS`): fișa trece în grupa nouă (și, opțional, în clasa nouă, selectabilă și în vigoare), de aceeași natură (corporal/necorporal), activă pe firmă; aceeași grupă dă `65450`. Jurnalul primește `RECLASS_OUT` (−) și `RECLASS_IN` (+) pe fiecare regim cu sold, iar nota mută valoarea, amortizarea, deprecierea și rezerva între conturile grupelor (componentele `Reclass*In/Out` ale modelului `MijlocFixModificat`). Durata și planul rămân neschimbate.
- Stornarea readuce valorile vechi (estimarea) sau grupa și clasa vechi (reclasificarea); un document de modificare validat ulterior pe aceleași fișe o blochează (`65490`, extins și la documentele `fa.AssetValueChange`).

### 3.3 Conservarea (`fa.AssetConservation`, `CNS`)

`CNS-PUN` pune fișele în starea 3 și marchează regimurile suspendate după setările `ConservationSuspendsBook` (implicit 0) și `ConservationSuspendsTax` (implicit 1) din M1 §3.11, de la luna următoare documentului. `CNS-REP`, generată din punerea validată, le repune în starea 2 și reia amortizarea de la luna următoare; durata de amortizare se prelungește cu lunile suspendate pe regimurile suspendate. Fără notă contabilă. Cel mult o conservare deschisă pe fișă (`65460`).

Precizări de implementare (M4.7, 10.12.2026; propuneri aprobate autonom):

- Sursa fiscală verificată: Codul fiscal, art. 28 alin. (12) lit. k) (textul ANAF actualizat prin Legea 204/2026): la trecerea în conservare, „în funcție de politica contabilă adoptată”, valoarea fiscală rămasă neamortizată se recuperează pe durata normală de utilizare rămasă, începând cu luna următoare ieșirii din conservare, prin recalcularea cotei. Setarea `ConservationSuspendsTax` (implicit 1) aplică această regulă. Normele metodologice (HG 1/2016, forma consolidată din 31.03.2026, citită la 12.12.2026) nu au prevederi pentru lit. k): secțiunea „Amortizarea fiscală” (pct. 25–31) nu pomenește conservarea, iar singura trimitere la alin. (12) e la lit. c) (pct. 26). Regula rămâne cea din Cod.
- Se pun în conservare fișele în funcțiune sau amortizate complet (`65401`); repunerea le readuce în starea dinainte. `IFRS` urmează setarea contabilă `ConservationSuspendsBook`.
- Suspendarea începe în luna efectului (implicit luna următoare documentului; `fa.AssetBook.SuspendedFrom`): amortizarea lunii documentului se calculează încă. Planul regimului suspendat nu are rate de la luna efectului; la repunere planul nou împarte valoarea rămasă pe lunile rămase din durată, iar lunile suspendate nu se numără (durata se prelungește cu ele; linia repunerii păstrează lunile suspendate).
- Repunerea poate lua o parte din fișele punerii; celelalte rămân în conservare. Legătura cu punerea e `SourceConservationId`, nu `core.DocumentLink`.
- Stornarea punerii e blocată cât timp există o repunere validată pe fișele ei (`65490`, care vede și conservările ulterioare); stornarea repunerii readuce fișele în conservare.
- Procesul-verbal (M4.10): butonul „Proces-verbal (PDF)” din lista conservărilor (`GET /api/fixed-assets/conservations/{id}/pdf`) tipărește procesul-verbal de punere în conservare sau de repunere în funcțiune: constatarea comisiei, luna efectului și regimurile suspendate, motivul, data estimată a repunerii, fișele cu valoarea brută (numai cu permisiunea de valori) și luna suspendării sau lunile suspendate, observațiile și semnăturile comisiei (președinte, membri) și aprobarea. Comisia nu se păstrează pe document; numele se scriu de mână.

### 3.4 Compunerea și descompunerea (`fa.AssetRestructure`, `CDM`)

**Compunerea** (`CDM-CMP`): două sau mai multe fișe sursă (`65470`) devin o fișă nouă (sau se adaugă la o fișă țintă existentă). Exemple: server, unitate de stocare și UPS cumpărate separat, care funcționează ca un sistem; un utilaj asamblat din subansamble.

- Sursele trec în starea 7 „Compusă”, cu legătura spre ținta (`core.DocumentLink`); numerele lor de inventar nu se refolosesc.
- Ținta preia pe fiecare regim suma valorilor brute, a amortizării, a deprecierii și a rezervei (`MERGE_OUT` pe surse, `MERGE_IN` pe țintă). Durata rămasă și profilul se aleg pe document (implicit cea mai lungă durată rămasă și profilul grupei țintei). Pe `TAX`, sursele trebuie să aibă aceeași metodă (`65471`); dacă niciuna nu a început amortizarea, ținta primește profilul grupei.
- Sursele cu componente active sau în conservare nu pot fi compuse (`65472`).
- Dacă toate sursele sunt „în curs de punere în funcțiune”, ținta e tot în curs, iar PIF-ul se face pe țintă (M2 §3.7).

**Descompunerea** (`CDM-DSC`): o fișă sursă devine două sau mai multe fișe (`65481`): sursa rămâne cu o parte (sau se închide) și se creează fișe noi pentru restul. Exemple: o linie de rafturi mutată parțial în alt depozit; o clădire împărțită în corpuri cu durate diferite (abordarea pe componente aplicată ulterior).

- Repartizarea: procent pe fiecare țintă (suma 100 %, `65480`) sau valoare brută explicită; amortizarea, deprecierea și rezerva urmează aceeași proporție pe fiecare regim, cu diferența de rotunjire pe ultima țintă.
- Fiecare țintă primește grupa, clasa, locul și durata rămasă (implicit ale sursei); o țintă în alt loc evită un bon de mișcare separat.
- Componentele sursei se distribuie explicit pe ținte.

**Restul de reluat și durata fiscală (5.1, 12.12.2026).** Restul de reluat pe `7584` al unei donații sau al unui plus la inventar (`4753`/`4754`, M7.8) trece pe fișele noi proporțional cu valoarea brută contabilă mutată (`fa.AssetGrantTransfer`, migrarea `2026.12.234`); ultima fișă nouă ia diferența de rotunjire când sursa nu păstrează nimic, iar stornarea documentului îl readuce pe surse. Linia lunară `GRANT_RELEASE` se calculează din restul de reluat raportat la valoarea netă de la începutul lunii. Pe `TAX`, durata rămasă a fișei noi e cel mult durata maximă a clasei ei (`65440`).

**Procesul-verbal** de compunere sau descompunere (șablon QuestPDF, semnat de comisie) se atașează documentului. Fiscal, compunerea și descompunerea nu sunt intrări sau ieșiri: valoarea fiscală totală și amortizarea fiscală cumulată se păstrează.

Precizări de implementare (M4.8, 10.12.2026; propuneri aprobate autonom):

- Sursele sunt fișe în funcțiune sau amortizate complet (`65472` și pentru starea 1, conservare, ieșire sau componente active). Compunerea fișelor în curs de punere în funcțiune (PIF pe țintă) și ținta existentă la compunere nu sunt implementate. *Precizare 5.1 (12.12.2026):* compunerea fișelor în curs și ținta existentă sunt implementate (răspunsul 10, mai jos).
- Sursele și țintele sunt din aceeași grupă (altfel `65406`: întâi reclasificarea, M4.6), deci compunerea și descompunerea nu au notă contabilă; `MijlocFixRestructurat` nu poartă `Accounting`.
- Sumele mutate le calculează C# la validare (`RestructureCalculator`, rotunjirea firmei): compunerea mută toate soldurile pe țintă; descompunerea aplică procentul sau raportul valorii brute la brutul `BOOK` al sursei pe fiecare regim și sold, cu diferența pe ultima țintă. Procedura verifică totalurile față de soldurile curente (`65473`/`65482`).
- Fișele noi primesc numărul de inventar următor, grupa și clasa sursei, locul ales sau al sursei, durata rămasă (aleasă pe `BOOK`/`IFRS`; pe `TAX` cea mai lungă durată rămasă a surselor) și amortizarea din luna efectului (implicit luna următoare). Pe `TAX`, compunerea ia profilul surselor cu amortizarea începută (`65471` dacă diferă), altfel profilul grupei.
- Legătura surse–ținte e în tabelele documentului (`fa.AssetRestructureSource`/`Target`), nu în `core.DocumentLink`. Componentele sursei nu se distribuie: sursa cu componente active e refuzată (`65472`).
- Stornarea (numai ultima operație pe toate fișele implicate, `65490`) anulează jurnalul, trece fișele noi în starea 9 (numerele nu se refolosesc) și readuce sursele în starea dinainte.
- Procesul-verbal (M4.10) se tipărește din lista documentelor (`GET /api/fixed-assets/restructures/{id}/pdf`), nu se atașează automat: fișele sursă cu grupa și valoarea brută dinainte, fișele rezultate cu partea, locul și valoarea brută (valorile numai cu permisiunea de valori), mențiunea că valoarea fiscală și amortizarea cumulată se păstrează, semnăturile comisiei și aprobarea.

## 4. Fluxuri principale

### 4.1 Laptopuri mutate la Timișoara

`BMF 000057` din 25.11.2026, motiv „alt sediu”: MF 000434 și MF 000435 trec de la Birou Cluj (Bogdan Neagu, `CC-ADM-CJ`) la PL Timișoara (Cristina Marin, `CC-VNZ-TM`). Cristina confirmă primirea pe 26.11 scanând etichetele. Amortizarea din decembrie (prima lună) merge pe `CC-VNZ-TM`. Fără notă (firma nu are analitice pe gestiuni).

### 4.2 Bateria de schimb a stivuitorului

Factura `FF LND 55188` din 21.11.2026 (Linde Material Handling SRL), baterie de tracțiune 80V pentru al doilea schimb, 14.200,00 lei, apare în coada „Imobilizări de preluat” cu propunerea „Modernizare / componentă MF 000412”. Sorina Munteanu alege „Adaugă ca modernizare” → `MVM 000021` (`MVM-MOD`), varianta componentă:

- `BOOK`: fișa nouă `MF 000412/2`, durata 48 de luni, liniar, 295,83 / lună din decembrie 2026;
- `TAX`: 14.200,00 adăugați la MF 000412 (valoarea fiscală 112.600,00), cota degresivă recalculată pe durata rămasă de 88 de luni din decembrie;
- nota: `2131` = `231.PRL` 14.200,00.

### 4.3 Deprecierea autoutilitarei avariate

Autoutilitara MF 000391 (Iveco Daily CJ-21-EXD) e avariată pe 14.11.2026. Valoarea netă contabilă 62.400,00; evaluatorul estimează valoarea recuperabilă la 48.000,00. `MVM 000022` (`MVM-DEP`) cu raportul atașat: depreciere 14.400,00 pe `BOOK`, nota `6813` = `2913`; amortizarea scade din decembrie: fișa e amortizată pe kilometri, iar cota pe km se recalculează pe valoarea rămasă de 48.000,00 și kilometrii rămași (de la 0,2400 la 0,1846 lei/km). După reparație (martie 2027), o reevaluare a valorii recuperabile la 54.000,00 generează `MVM-DEPR` de 6.000,00: `2913` = `7813`.

### 4.4 Reevaluarea clădirii depozitului

`MVM 000024` (`MVM-REV`) la 31.12.2026, pentru MF 000012 Clădire depozit Cluj (grupa `CLAD`, `RevaluationAffectsTax = 1`), cu raportul evaluatorului autorizat ANEVAR atașat:

| | Înainte | După (metoda netă) |
| --- | --- | --- |
| Valoare brută | 1.250.000,00 | 1.080.000,00 |
| Amortizare cumulată | 314.583,33 | 0,00 |
| Valoare netă | 935.416,67 | 1.080.000,00 |
| Durata rămasă | 450 de luni | 450 de luni |
| Cota lunară `BOOK` | 2.083,33 | 2.400,00 |

Nota: `2812` = `212` 314.583,33 (eliminarea amortizării); `212` = `105` 144.583,33 (surplusul). Din ianuarie 2027, documentul lunar `AML` (M3) transferă `105` = `1175` 316,67 / lună (diferența dintre 2.400,00 și 2.083,33). Pe `TAX` se aplică aceeași reevaluare; amortizarea fiscală pe partea reevaluată e deductibilă, iar rezerva aferentă devine impozabilă lunar (`IFiscalDepreciationQuery.RevaluationReserveTaxable`, M3 §6).

### 4.5 Reevaluarea în masă a clădirilor

`MVM 000025` (`MVM-REVM`) la 31.12.2026: filtru grupa `CLAD` (14 fișe, fără MF 000012 deja reevaluată), import CSV din raportul evaluatorului. 12 fișe cresc (+356.900,00 în `105`), 2 scad (−25.000,00: −18.000,00 pe `105` existent din reevaluarea din 2023, −7.000,00 în `6813`). Previzualizarea arată nota pe grupă înainte de validare.

### 4.6 Conservarea depozitului din Arad

Depozitul din Arad se închide temporar. `CNS 000003` din 31.10.2026 pune MF 000288 și MF 000289 (rafturi) în conservare de la 01.11.2026: `TAX` suspendat, `BOOK` continuă (setarea implicită). Repunerea `CNS-REP` va prelungi durata fiscală cu lunile suspendate.

### 4.7 Compunerea sistemului server

MF 000442 (server Dell PowerEdge R760, 18.900,00), MF 000443 (unitate de stocare Dell ME5024, 12.400,00) și MF 000444 (UPS APC Smart-UPS 3000, 6.200,00) au intrat separat în noiembrie și sunt toate în curs de punere în funcțiune. Echipa IT decide că funcționează ca un singur sistem. `CDM 000002` (`CDM-CMP`) din 28.11.2026 creează **MF 000450** „Sistem server Dell R760 cu stocare și UPS”, 37.500,00 lei, grupa `IT`, `BOOK` liniar 48 de luni, `TAX` accelerat. Sursele trec în starea 7. Grupele sunt aceleași, deci fără notă. PIF-ul se face pe MF 000450 (`PIF 000101`, 01.12.2026), amortizarea din ianuarie 2027.

### 4.8 Descompunerea liniei de rafturi

MF 000290 Sistem rafturi paletizare depozit Cluj: brut 84.000,00, amortizat `BOOK` 21.000,00, `TAX` 26.250,00. 40 % din rafturi se mută la Timișoara. `CDM 000003` (`CDM-DSC`) din 30.11.2026: MF 000290 rămâne cu 60 % (50.400,00 / 12.600,00 / 15.750,00), iar fișa nouă **MF 000451** primește 40 % (33.600,00 / 8.400,00 / 10.500,00), cu locul PL Timișoara și centrul de cost `CC-DEP-TM`. Aceeași grupă: fără notă.

### 4.9 Cazuri limită

| Caz | Comportament |
| --- | --- |
| Bon de mișcare pe o fișă în conservare | Permis (mutarea fizică e posibilă); conservarea rămâne |
| Modernizare pe o fișă amortizată complet | Permisă: fișa revine în starea 2, iar modernizarea se amortizează pe durata nouă introdusă obligatoriu (`65412`) |
| Depreciere mai mare decât valoarea netă | Refuzată (`65420`) |
| Reevaluare a unei fișe cu depreciere | Deprecierea se închide întâi; diferența se calculează pe valoarea netă după depreciere |
| Reevaluare cu valoare justă egală cu valoarea netă | Linie fără efect, avertisment; în masă se păstrează pentru dovada reevaluării |
| Schimbarea duratei fiscale în afara intervalului clasei HG 2139 | Refuzată (`65440`) |
| Reclasificare într-o grupă cu alt cont, după reevaluare | Rezerva se mută odată cu fișa (pe analiticul `105` al grupei noi, dacă există) |
| Compunere între grupe diferite | Permisă; nota mută valorile între conturi, ca la reclasificare |
| Descompunere cu o țintă de 0 % | Refuzată (`65480`) |
| Stornarea unei compuneri după PIF-ul țintei | Refuzată (`65490`); se face o descompunere |

## 5. Evenimente

| Eveniment | Direcție | Conținut | Consumatori |
| --- | --- | --- | --- |
| `MijlocFixMutat` v1 | Publicat | Fișele, locul vechi și nou, data, `Accounting` doar cu analitice pe gestiuni | M3 (centrul de cost), M7 (liste de inventar), 02.11 HR (bunuri pe angajat, viitor) |
| `MijlocFixModificat` v1 | Publicat | Felul operației, fișele, delta pe regim, `Accounting` (`AssetCost`, `Impairment`, `RevaluationSurplus`, `Reclassification`) | C2 (notă), M3 (plan, în aceeași tranzacție), 02.13 |
| `MijlocFixConservat` / `MijlocFixRepusInFunctiune` v1 | Publicate | Fișele, regimurile suspendate, data | M3, M7 |
| `MijlocFixRestructurat` v1 | Publicat | Sursele, țintele, valorile mutate, `Accounting` doar între grupe diferite | C2, M7 (etichete noi) |
| `LinieImobilizarePreluata` v1 | Publicat | Linia de factură consumată ca modernizare | A5 (starea liniei), C3 (`ASSET_PENDING`) |

## 6. Contracte publice (`Erp.FixedAssets.Contracts`, partea M4)

```csharp
public interface IAssetPlacementQuery
{
    /// Locul valabil la o dată: folosit de M3 (centrul de cost), M6 (bunuri pe persoană), 02.11 HR (fișa de lichidare).
    Task<AssetPlacementDto?> GetAtAsync(long assetId, DateOnly date, CancellationToken ct);
    Task<IReadOnlyList<AssetPlacementDto>> GetByEmployeeAsync(int employeeId, DateOnly date, CancellationToken ct);
}
public sealed record AssetPlacementDto(long AssetId, string InventoryNumber, string Name, int? LocationId,
    int? ResponsibleEmployeeId, int? CostCenterId, int? DepartmentId, DateOnly ValidFrom);

public sealed record RevaluationImportRowDto(string InventoryNumber, decimal FairValue, int? RemainingLifeMonths, string? Note);
```

Comenzile MediatR (interne modulului): `CreateAssetTransfer`, `ValidateAssetTransfer`, `ConfirmAssetTransferReceipt`, `CreateAssetValueChange`, `ImportRevaluationRows`, `ValidateAssetValueChange`, `ReverseAssetValueChange`, `CreateConservation`, `EndConservation`, `CreateRestructure`, `ValidateRestructure`.

## 7. Schema SQL `fa` (partea M4)

| Tabel | Cheie primară | Chei unice / străine | Indecși |
| --- | --- | --- | --- |
| `fa.AssetTransfer` | `Id bigint` | UX `(CompanyId, NumberKey)`; FK `TransactionTypeId` | `(CompanyId, DocumentDate)` |
| `fa.AssetTransferLine` | `Id bigint` | FK `AssetTransferId`, `AssetId`, locul nou | `(AssetId)` |
| `fa.AssetValueChange` | `Id bigint` | UX `(CompanyId, NumberKey)`; `CHECK (ChangeKind IN ('IMPROVEMENT','IMPAIRMENT','IMPAIRMENT_REVERSAL','REVALUATION','ESTIMATE','RECLASS'))` | `(CompanyId, EffectiveMonth)` |
| `fa.AssetValueChangeLine` | `Id bigint` | FK `AssetValueChangeId`, `AssetId`, `BookCode`; `SourceLinkId` (linia de factură) | `(AssetId, BookCode)` |
| `fa.AssetConservation` · `fa.AssetConservationLine` | `Id bigint` | FK `AssetId`; UX `(AssetId) WHERE EndDate IS NULL AND Status = 3` | — |
| `fa.AssetRestructure` | `Id bigint` | UX `(CompanyId, NumberKey)`; `CHECK (RestructureKind IN ('MERGE','SPLIT'))` | — |
| `fa.AssetRestructureSource` · `fa.AssetRestructureTarget` | `Id bigint` | FK `AssetRestructureId`, `AssetId`; `SharePercent decimal(9,6) NULL`, `GrossAmount decimal(19,4) NULL` | — |

Procedurile de validare (`fa.usp_AssetTransfer_Validate`, `fa.usp_AssetValueChange_Validate`, `fa.usp_AssetConservation_Validate`, `fa.usp_AssetRestructure_Validate`) primesc planurile noi calculate în C# (`IDepreciationCalculator`, M3) ca TVP și scriu jurnalul, planul și outbox-ul în aceeași tranzacție (`SP-09`). Concurența: `rowversion` pe `fa.Asset`; validarea refuză documentul dacă o fișă a fost modificată de alt document între timp (`65403`).

**Erorile M4** (`65400–65599`):

| Cod | Nume | HTTP | Când |
| --- | --- | --- | --- |
| 65401 | `FA_ASSET_STATE_INVALID` | 409 | Operația nu e permisă în starea fișei (de exemplu depreciere pe o fișă ieșită) |
| 65402 | `FA_OPERATION_IN_CLOSED_MONTH` | 409 | Data efectului e într-o lună cu amortizare validată pentru fișă |
| 65403 | `FA_ASSET_CONCURRENT_CHANGE` | 409 | Fișa a fost modificată de alt document după încărcarea ciornei |
| 65404 | `FA_TRANSFER_SAME_PLACE` | 400 | Locul nou e identic cu cel vechi pe toate câmpurile |
| 65405 | `FA_OPERATION_STATUS` | 409 | Documentul nu e în starea cerută de acțiune (de exemplu validarea unui document care nu e ciornă); adăugat la M4.1 |
| 65406 | `FA_OPERATION_INVALID` | 400 | Date invalide ale documentului (valori din altă firmă, fișă repetată, dată înaintea locului curent, primire străină); adăugat la M4.1 |
| 65407 | `FA_ANALYTIC_ALLOCATION_ACTIVE` | 409 | Există deja o repartizare pe analitice nestornată; adăugat la M4.1c |
| 65410 | `FA_IMPROVEMENT_AMOUNT_INVALID` | 400 | Valoarea modernizării ≤ 0; deprecierea sau reluarea fără efect (M4.3) |
| 65411 | `FA_SOURCE_LINE_CONSUMED` | 409 | Linia de factură a fost deja preluată |
| 65412 | `FA_NEW_LIFE_REQUIRED` | 400 | Modernizare pe o fișă amortizată complet fără durată nouă |
| 65420 | `FA_IMPAIRMENT_EXCEEDS_NET` | 400 | Deprecierea depășește valoarea netă |
| 65421 | `FA_REVERSAL_EXCEEDS_IMPAIRMENT` | 400 | Reluarea depășește deprecierea existentă |
| 65422 | `FA_REVERSAL_EXCEEDS_UNIMPAIRED_NET` | 400 | Reluarea ar duce valoarea netă peste valoarea netă fără depreciere (răspunsul 8, 12.12.2026) |
| 65430 | `FA_JUSTIFICATION_REQUIRED` | 400 | Lipsește atașamentul cerut de tranzacție |
| 65431 | `FA_REVALUATION_IMPORT_UNKNOWN_ASSET` | 400 | Număr de inventar din import inexistent sau în afara filtrului |
| 65440 | `FA_TAX_LIFE_OUT_OF_RANGE` | 400 | Durata fiscală în afara intervalului clasei |
| 65450 | `FA_RECLASS_SAME_GROUP` | 400 | Grupa nouă e aceeași |
| 65460 | `FA_CONSERVATION_OPEN` | 409 | Fișa are deja o conservare deschisă |
| 65470 | `FA_MERGE_MIN_SOURCES` | 400 | Compunere cu mai puțin de două surse |
| 65471 | `FA_MERGE_TAX_METHOD_MIXED` | 400 | Sursele au metode fiscale diferite și amortizare începută |
| 65472 | `FA_MERGE_SOURCE_BLOCKED` | 409 | Sursă cu componente active, în conservare sau ieșită |
| 65473 | `FA_RESTRUCTURE_TOTALS_MISMATCH` | 500 | Totalurile după compunere nu se potrivesc (eroare internă, verificare de siguranță) |
| 65480 | `FA_SPLIT_SHARES_INVALID` | 400 | Procentele nu fac 100 % sau o țintă are 0 % |
| 65481 | `FA_SPLIT_MIN_TARGETS` | 400 | Descompunere cu mai puțin de două fișe rezultate |
| 65482 | `FA_SPLIT_TOTALS_MISMATCH` | 500 | Verificare de siguranță la descompunere |
| 65490 | `FA_REVERSE_BLOCKED` | 409 | Există operații sau amortizare validată ulterior pe aceleași fișe |

## 8. Permisiuni și roluri

| Permisiune | Contabil mijloace fixe | Administrator patrimoniu | Șef administrativ | Responsabil de loc |
| --- | --- | --- | --- | --- |
| `FixedAssets.Transfer.Create` / `.Validate` | ✓ | ✓ | ✓ (aprobare) | — |
| `FixedAssets.Transfer.ConfirmReceipt` | — | ✓ | — | ✓ (doar ca primitor) |
| `FixedAssets.ValueChange.Create` / `.Validate` | ✓ | — | — | — |
| `FixedAssets.Revaluation.Import` | ✓ | — | — | — |
| `FixedAssets.Conservation.Manage` | ✓ | ✓ (ciornă) | ✓ | — |
| `FixedAssets.Restructure.Create` / `.Validate` | ✓ | ✓ (ciornă) | — | — |
| `FixedAssets.Operation.Reverse` | ✓ | — | — | — |

## 9. Cerințe legale și integrări

| Cerință | Ce înseamnă pentru M4 |
| --- | --- |
| OMFP 1802 (evaluarea ulterioară) | Modernizările cresc valoarea; reparațiile sunt cheltuieli; reevaluarea la valoarea justă cu rezerva în `105`, transferată în `1175` pe măsura amortizării sau la ieșire; deprecierea prin `29xx`; schimbarea estimărilor prospectiv |
| Codul fiscal art. 28 și art. 26 | Investițiile la mijloace fixe majorează valoarea fiscală și se amortizează pe durata rămasă sau pe una nouă; reevaluarea clădirilor recunoscută fiscal, cu rezerva impozabilă pe măsura deducerii; conservarea suspendă amortizarea fiscală |
| HG 2139/2004 | Durata fiscală nouă în intervalul clasei |
| Legea 82/1991 și OMFP 2634/2015 | Bonul de mișcare a mijloacelor fixe (14-2-3A) ca formular tipizat (QuestPDF), procesul-verbal de compunere/descompunere |
| SAF-T D406 | Tipurile de tranzacții pe active (modernizare, reevaluare, depreciere, transfer) din jurnal |

**Precizări aplicate (27.11.2026):** M1 §3.5 (câmpul `RevaluationAffectsTax` pe grupă, cu valoarea 1 pentru `CLAD` și `TEREN` în datele livrate); M2 §3.1 (starea 7 „Compusă”); C2 (componenta `Reclassification` și modelele din M1 §3.9 pentru `MijlocFixModificat` și `MijlocFixRestructurat`); A5 (linia de imobilizare consumată ca modernizare primește starea „preluată”, ca la intrare).

## 10. Rapoarte

| Raport | Conținut |
| --- | --- |
| Bunuri pe responsabil | Fișele și obiectele de inventar (cu M6) ale unei persoane la o dată, tipăribil ca anexă la fișa postului sau la lichidare |
| Mișcări în perioadă | Bonurile de mișcare, cu neconfirmatele |
| Modernizări și reevaluări | Pe an, grupă și fișă, cu rezerva rămasă pe bun |
| Deprecieri active | Fișele cu `29xx` deschis și ultima evaluare |
| Bunuri în conservare | De când, regimurile suspendate, lunile de prelungire |
| Istoricul fișei | Toate documentele M2–M5 pe o fișă, în ordine (tab-ul „Istoric” din fișă) |

Precizări de implementare (M4.9, 10.12.2026): rapoartele sunt tab-uri ale paginii Mijloace fixe › Rapoarte, cu exportul comun; „Modernizări și reevaluări” și „Deprecieri active” cer dreptul de valori, celelalte ascund valorile fără el. „Bunuri pe responsabil” ia locul valabil la data aleasă. Lunile suspendate din „Bunuri în conservare” se numără până la luna curentă.

## 11. Ecrane principale

Machetele sunt în [ecrane/m4-operatii/](ecrane/m4-operatii/).

| Ecran | Conținut principal | Machetă |
| --- | --- | --- |
| Bon de mișcare | Formularul `BMF 000057`: laptopurile mutate la Timișoara, locul vechi și nou, confirmarea primitorului | `m4-01-bon-miscare` |
| Modernizare din factură | `MVM 000021`: bateria de schimb ca componentă MF 000412/2, efectul pe `BOOK` și `TAX`, nota | `m4-02-modernizare` |
| Depreciere | `MVM 000022`: autoutilitara avariată, valoarea recuperabilă, raportul atașat, planul nou | `m4-03-depreciere` |
| Reevaluare | `MVM 000024`: clădirea depozitului, metoda netă, înainte și după, nota, transferul lunar al surplusului | `m4-04-reevaluare` |
| Reevaluare în masă | `MVM 000025`: filtrul, importul raportului, liniile cu creștere și scădere, nota pe grupă | `m4-05-reevaluare-masa` |
| Conservare | `CNS 000003`: rafturile din Arad, regimurile suspendate | `m4-06-conservare` |
| Compunere | `CDM 000002`: trei fișe în curs de PIF compuse în MF 000450 | `m4-07-compunere` |
| Descompunere | `CDM 000003`: rafturile MF 000290 împărțite 60/40, ținta la Timișoara | `m4-08-descompunere` |

## 12. Criterii de acceptare și teste cheie

| # | Criteriu | Test |
| --- | --- | --- |
| M4-A1 | `BMF 000057` închide locul vechi la 25.11 și deschide locul nou; amortizarea din decembrie e pe `CC-VNZ-TM` | Test de integrare (cu M3) |
| M4-A2 | `MVM 000021` creează MF 000412/2 doar pe `BOOK` (295,83 / lună) și adaugă 14.200,00 pe `TAX` la MF 000412; linia de factură e consumată o singură dată (`65411` la a doua încercare) | Test de integrare |
| M4-A3 | Deprecierea de 14.400,00 dă nota `6813` = `2913` și o cotă nouă pe valoarea de 48.000,00; o depreciere de 70.000,00 e refuzată (`65420`) | Test de integrare |
| M4-A4 | Reevaluarea MF 000012 dă exact tabelul din 4.4 (metoda netă) și transferul lunar de 316,67 din ianuarie 2027 | Test unitar (calculator) și de integrare |
| M4-A5 | Reevaluarea în masă cu o descreștere mai mare decât rezerva împarte diferența în `105` și `6813` | Test de integrare |
| M4-A6 | Conservarea suspendă doar `TAX` cu setările implicite; repunerea prelungește durata fiscală cu lunile suspendate | Test de integrare (cu M3) |
| M4-A7 | Compunerea a trei fișe păstrează totalurile pe fiecare regim; sursele trec în starea 7; compunerea a două surse cu metode fiscale diferite și amortizare începută e refuzată (`65471`) | Test de integrare |
| M4-A8 | Descompunerea 60/40 a MF 000290 dă valorile din 4.8 la ban, cu rotunjirea pe ultima țintă | Test unitar |
| M4-A9 | O operație cu efect într-o lună cu `AML` validat e refuzată (`65402`) | Test de integrare |
| M4-A10 | Stornarea unei modernizări după care s-a validat amortizarea e refuzată (`65490`) | Test de integrare |

**Răspunsurile expertului contabil la întrebările 5.2 (12.12.2026).** Răspunsurile vin din fișierul „Raspunsuri expert contabil - intrebari specificatie.md” (expertul contabil al proiectului, 12.12.2026; OMFP 1802/2014, Codul fiscal, HG 2139/2004, Ghidul D406). Sunt opinia profesională a expertului, nu decizii ale responsabilului proiectului; punctele marcate de el „confirmare fiscală” așteaptă avizul unui consultant fiscal (planul, 5.4). Ce schimbă programul a intrat în lista planului (5.1).
- **5 Transferul `105` = `1175` pe măsura amortizării (M4.4).** Nu cu baza fixă din luna primei reevaluări: termenul de comparație este amortizarea pe costul istoric, ținută ca plan-umbră pe fiecare fișă (cost inițial plus investiții, aceeași metodă și durată, recalculat la schimbarea duratei); transferul lunar = max(0, min(amortizarea reevaluată − amortizarea pe cost istoric, soldul rezervei fișei)); politica „transfer lunar” sau „numai la ieșire” e o setare. Transferul contabil și impozitarea rezervei (art. 26 alin. (6)) sunt calcule separate. Punct nou în 5.1.
  - *Precizare 5.1 (12.12.2026):* politica există deja (`RevaluationSurplusTransfer`: 1 lunar, 2 numai la ieșire), la fel plafonul la rezerva fișei și calculul separat pe `BOOK` (nota `105` = `1175`) și pe `TAX` (rezerva impozabilă). Se schimbă termenul de comparație al liniei `SURPLUS_TRANSFER` din `AML` (`fa.usp_DepreciationRun_Generate`): la metoda liniară, cota planului-umbră e valoarea rămasă la cost istoric (brutul din jurnal fără rândurile `REVALUATION`, deci cu investițiile; amortizarea fără `REVALUATION`, minus transferurile deja făcute) împărțită la lunile rămase din planul curent, refăcută la fiecare calcul, deci și după schimbarea duratei. La celelalte metode rămâne cota istorică fixată la prima reevaluare (`HistoricalDepreciation`), pentru că planul-umbră degresiv sau accelerat cere istoricul cotelor; diferența e acceptată până la o cerere.
- **6 Reevaluarea unei fișe cu valoarea netă zero (M4.4).** Metoda netă e acceptată ca rezervă, cu trei condiții: costul de înlocuire brut din raportul evaluatorului, când există, dă brutul nou (amortizarea = costul de înlocuire − valoarea justă); regula e scrisă în politica contabilă și aplicată uniform (textul apare în raportul reevaluării); durata rămasă nouă e obligatorie. Fiscal, surplusul se recuperează la ieșire (confirmare fiscală). Punct nou în 5.1.
  - *Precizare 5.1 (12.12.2026):* linia reevaluării are costul de înlocuire opțional (`fa.AssetValueChangeLine.ReplacementCost`, migrarea `2026.12.242`; pozitiv și cel puțin valoarea justă, numai la reevaluare). La fișa cu valoarea netă zero, cu costul dat, calculatorul pune brutul nou = costul de înlocuire și amortizarea = costul de înlocuire − valoarea justă, pe orice metodă; fără el rămâne metoda netă (brutul = valoarea justă). Pe o fișă cu valoare netă costul nu se folosește. Durata rămasă nouă era deja obligatorie la fișa amortizată complet (`65412`). Textul politicii contabile nu are încă un loc: aplicația nu are un raport al reevaluării (punct în 5.1, Ecrane).
  - *Precizare 5.1 (13.12.2026, sesiunea 6, E12):* setarea firmei `RevaluationPolicyText` (`fa.FixedAssetSettings`, migrarea `2026.12.252`, cel mult 2.000 de caractere; în Configurare › Mijloace fixe, sub transferul surplusului) ține textul politicii contabile. Butonul „Proces-verbal de reevaluare” din m4-04 (`GET /value-changes/{id}/revaluation-report`, dreptul de a vedea valorile) tipărește, pe fiecare fișă și regim afectat: valoarea netă dinainte, valoarea justă, modificarea brută, amortizarea și deprecierea, rezerva `105` și rezultatul (`7813`/`6813`), plus costul de înlocuire și totalul contabil. La ciornă efectul e cel calculat ca la validare (marcat), iar la documentul validat vine din jurnal (valoarea netă dinainte = valoarea justă − efectul net). Când are fișe cu valoarea netă zero, procesul-verbal le enumeră și tipărește textul politicii, dacă e completat.
- **7 Rezerva rămasă la ieșire pe evidența fiscală (M4.4).** Rezerva devine impozabilă dacă și numai dacă cheltuiala de ieșire e deductibilă. Vânzarea, casarea, transferul în grup (ca vânzare), donația și aportul în regim neutru rămân cum sunt. Se schimbă: lipsa **imputată** și lipsa neimputată din calamitate, forță majoră sau acoperită de asigurare devin impozabile (rândul 8 din D101 se alimentează din deductibilitatea ieșirii, nu din felul tranzacției); aportul simplu al unui bun individual devine impozabil numai după confirmarea fiscală. Punct nou în 5.1 (lipsurile, cu indicatorul „calamitate sau forță majoră”) și în 5.4 (aportul).
  - *Precizare 5.1 (12.12.2026):* tratamentul neimputabil al lipsei are indicatorul `IsCalamity` (`fa.AssetDisposalCharge`, migrarea `2026.12.241`; refuzat la celelalte tratamente). Valoarea fiscală rămasă a lipsei imputate, asigurate sau neimputabile din calamitate intră în `DisposedTaxNetValue` (deductibilă), iar rezerva `TAX` rămasă a acelorași fișe în `RevaluationReserveTaxable` (D101 rd. 8); `ShortageNonDeductible` și marcajul `IsNonDeductible` din `MijlocFixIesit` rămân numai pentru lipsa neimputabilă fără calamitate. Marcajul de ajustare a TVA dedus nu se schimbă: C4 decide pe baza dovezilor, ca la lipsa asigurată. Trecerea în obiecte de inventar (`TO_OB`) intră în aceleași valori, ca la casare (răspunsul 2, M6).
- **8 Reluarea deprecierii (M4.3).** Verificarea separată nu e necesară cât timp baza amortizării rămâne brutul. Programul recalculează însă planul pe valoarea rămasă **după** depreciere (`DepreciationPlans.Plan`: brut − amortizare − depreciere − valoare reziduală), deci echivalența se rupe. Punct nou în 5.1: recalculările folosesc brut − amortizare, fără `29xx`, iar excedentul de ajustare (când amortizarea plus ajustarea depășesc brutul) se reia automat (`29xx` = `7813`), cel târziu la amortizarea completă sau la ieșire; dacă se păstrează recalcularea pe valoarea depreciată, se adaugă plafonul separat.
  - *Precizare 5.1 (12.12.2026), propunere aprobată autonom, de confirmat cu contabilul:* s-a ales a doua variantă, plafonul separat, pentru că exemplul validat 4.3 cere planul pe valoarea depreciată (cota pe km scade de la 0,2400 la 0,1846). Planul nou e proporțional cu valoarea rămasă pe aceleași luni, deci partea reluabilă din deprecierea sursă scade cu amortizarea în aceeași proporție: la fiecare amortizare `BOOK` plafonul devine plafon × (1 − amortizarea / valoarea netă dinainte); deprecierea sursă îl crește, reluările ei îl scad. O reluare peste plafon e refuzată (`65422`, cu suma maximă în mesaj). Cu planul pe valoarea depreciată, amortizarea plus deprecierea nu depășesc brutul, deci nu apare un excedent de reluat automat. Modernizarea adăugată după depreciere nu schimbă plafonul (aproximare).
- **9 Reclasificarea în altă clasă din catalog (M4.6).** La reclasificarea propriu-zisă durata fiscală veche rămâne (comportamentul de acum e corect, HG 2139/2004). La corectarea unei încadrări greșite, durata în afara intervalului clasei corecte se recalculează în interval (durata nouă − lunile amortizate), cu diferența de amortizare fiscală a anilor anteriori afișată. Punct nou în 5.1: câmpul „cauza” pe reclasificare.
  - *Precizare 5.1 (12.12.2026), propunere aprobată autonom:* linia `MVM-RCL` are cauza obligatorie (`ReclassCause`: 1 reclasificare, 2 corectarea încadrării; ciornele vechi fără cauză se validează ca 1). La cauza 2 se poate da durata fiscală rămasă nouă; durata totală `TAX` (lunile amortizate + lunile până la luna efectului + durata rămasă, ori durata de acum) trebuie să fie în intervalul clasei corecte (`65440`), iar durata veche rămâne pentru stornare. Pe metoda liniară, linia arată diferența de amortizare fiscală a anilor anteriori: amortizarea cu durata nouă a lunilor dinainte de 1 ianuarie al anului efectului minus cea realizată atunci (informativă; corecția declarațiilor anilor anteriori nu se face din program). Ecranul „Estimări și reclasificări” are coloanele cauzei, duratei fiscale și diferenței.
- **10 Compunerea (M4.8).** Prioritare: compunerea fișelor nepuse în funcțiune și adăugarea la o fișă existentă (cu opțiunea duratei: rămasă sau prelungită); descompunerea există; grupele diferite rămân opționale (reclasificarea întâi e acceptată). La orice compunere sau descompunere toate valorile trec separat (brut, amortizare contabilă și fiscală, rezervă, `29xx`, `475x`), cu istoricul surselor păstrat. Punct nou în 5.1. *Precizare 5.1 (12.12.2026):* compunerea fișelor nepuse în funcțiune e făcută: sursele sunt toate în starea 1 (amestecul cu fișe în funcțiune și descompunerea lor sunt refuzate, `65472`), ținta rămâne în starea 1, fără data PIF, fără începutul amortizării și fără plan, cu valorile intrării ale surselor pe fiecare regim (`MERGE_OUT`/`MERGE_IN`) și restul `475x` mutat ca la orice compunere. PIF-ul se face pe țintă: tranzacția `PIF-MFI` are sursa nouă `FixedAssets.AssetRestructure` (compunerea validată, linia = ținta, o bucată, `fa.usp_AssetRestructure_Source`), iar liniile intrării ale surselor compuse nu se mai oferă (cantitatea 0). Compunerea se stornează cât ținta e încă în curs; după PIF, nu (`65401`). *Precizare 5.1 (12.12.2026, a doua parte):* și adăugarea la o fișă existentă e făcută: compunerea poate avea în antet fișa țintă existentă (`fa.AssetRestructure.TargetAssetId`, migrarea `2026.12.245`), din grupa surselor, alta decât ele și în aceeași stare (toate în curs sau toate în funcțiune ori amortizate complet; altfel `65406`); ținta își păstrează numărul, locul și denumirea și primește valorile surselor pe fiecare regim (`MERGE_IN`, restul `475x` ca la fișa nouă). Opțiunea duratei e pe linia țintei: gol = durata ei rămasă; completată = durata rămasă prelungită, pe toate regimurile (`BOOK`, `IFRS`, `TAX`: durata = lunile consumate + durata nouă; pe `TAX` cel mult maximul clasei, `65440`); ținta amortizată complet cere durata prelungită (`65406`). Durata dinainte a regimurilor se ține pe document (`fa.AssetRestructureTargetBook`), iar stornarea o reface și lasă ținta în starea ei. Luna efectului trebuie să fie neamortizată și pe țintă (`65402`).

## Decizii

| # | Întrebare | Decizia | Stare |
| --- | --- | --- | --- |
| 1 | Un document comun pentru toate operațiile de valoare | Da: `MVM` cu felul dat de tranzacție; bonul de mișcare, conservarea și restructurarea au documente proprii | ✓ Aprobat autonom (27.11.2026) |
| 2 | Notă la bonul de mișcare | Nu implicit; doar cu analitice pe gestiuni (setare) | ✓ Aprobat autonom |
| 3 | Confirmarea primitorului | Opțională pe tranzacție, cu scanarea etichetei; bunurile neconfirmate apar în raport | ✓ Aprobat autonom |
| 4 | Componentă nouă la modernizare | Permisă pe grupele cu componente amortizate separat; pe `TAX` valoarea merge la părinte | ✓ Aprobat autonom |
| 5 | Metoda de reevaluare | Metoda netă implicit, cea brută ca setare | ✓ Aprobat autonom |
| 6 | Reevaluarea pe regimul fiscal | Doar pentru grupele cu `RevaluationAffectsTax` (clădiri, terenuri) | ✓ Aprobat autonom |
| 7 | Rezerva din reevaluare | Ținută pe fișă, în jurnal, ca transferul în `1175` să fie pe bun | ✓ Aprobat autonom |
| 8 | Deprecierea | Doar contabilă, cu raport atașat obligatoriu; reluarea generată din depreciere | ✓ Aprobat autonom |
| 9 | Conservarea | Suspendă fiscal implicit, contabil doar prin setare; durata se prelungește cu lunile suspendate | ✓ Aprobat autonom |
| 10 | Compunerea | Sursele trec în starea 7 „Compusă”, ținta preia totalurile; metode fiscale diferite doar dacă nicio sursă nu a început amortizarea | ✓ Aprobat autonom |
| 11 | Descompunerea | Pe procente sau valori, cu amortizarea în aceeași proporție; ținta poate avea alt loc | ✓ Aprobat autonom |
| 12 | Corecția operațiilor | Stornare doar pe ultima operație; altfel operație inversă | ✓ Aprobat autonom |

*Precizare 5.1 (13.12.2026, sesiunea 6, E2):* tab-ul „Istoric” al fișei arată felul mișcării cu eticheta din resurse (`fa.mov.<COD>`; codul tehnic rămâne în indicația câmpului, iar un cod nou fără etichetă se afișează ca atare); listele Locație și Centru de cost din liniile compunerii și descompunerii (m4-07, m4-08) au lățimea minimă de 220 px, ca denumirea să se vadă întreagă.

*Precizare 5.1 (13.12.2026, sesiunea 6, E11):* ecranul „Estimări și reclasificări” (fără machetă) are coloana „Unități totale” (`NewUnitsTotal`, numai pentru metoda pe unități de producție): în formular și în vizualizarea documentului validat. Unitățile singure sunt o schimbare a estimării; zero sau negativ sunt refuzate în formular (`fa.est.unitsInvalid`), iar serverul le verifică deja.

*Precizare 5.1 (13.12.2026, sesiunea 7, E19f):* documentul de modificare a valorii (sumele liniilor, valoarea recuperabilă, valoarea reziduală nouă, diferența fiscală din exercițiile anterioare, costul de înlocuire, soldurile și efectele pe regim) și lista lui pleacă spre ecran ca text (UI-05); totalul de unități nou e cantitate. Validarea, notele, planul de amortizare, procesul-verbal al reevaluării și formularele lucrează pe tipurile interne cu `decimal`. Previzualizarea reevaluării în masă rămâne cu numere până la E19g. Cererile rămân deocamdată cu numere.

*Precizare 5.1 (13.12.2026, sesiunea 7, E19g):* previzualizarea reevaluării în masă (totalurile, liniile și nota pe grupe), restructurarea (valorile fișelor sursă, suma pe fișa nouă și efectele pe regim, ca `AssetValueDeltaDto`), conservarea (valoarea brută pe linie) și repartizarea analitică (previzualizarea și lista) pleacă spre ecran ca text (UI-05). Procentul cotei din restructurare rămâne număr. Calculul reevaluării, validarea, notele și formularele lucrează pe tipurile interne cu `decimal`; `AssetValueDelta` din Contracts rămâne cu `decimal`.

*Precizare 5.4 (13.12.2026):* surplusul la reevaluarea fișei cu valoarea netă zero (răspunsul 6). Valoarea fiscală după reevaluare include surplusul (art. 7 pct. 44 lit. c)), amortizarea lui e deductibilă, iar rezerva se impozitează concomitent cu deducerea (art. 26 alin. (6)), deci efectul net în rezultatul fiscal e zero. Regula veche „nu se recuperează reevaluările fără valoare fiscală rămasă” (normele la Legea 571/2003) nu mai apare în normele actuale. Programul aplică deja regula: pe grupele cu reevaluarea care afectează fiscalul, transferul lunar al rezervei pe regimul TAX intră în `RevaluationReserveTaxable`; nu există și nu se adaugă un test pe valoarea fiscală rămasă. Sursa: [Puncte fiscale deschise](Puncte-fiscale-deschise-D406-aport-reevaluare-micro.md), confirmat indirect.
