# ERP · 02.15 Mijloace fixe și obiecte de inventar · M7 Inventariere și rapoarte: listele, scanarea, diferențele, registrele, situațiile anuale

27 noiembrie 2026 · Aurelian · **✓ Aprobat autonom (27.11.2026)** (lucru autonom cerut de Aurelian; deciziile 1–10 adoptate pe recomandare). Ultima din cele 7 părți ale modulului 02.15. Fișa mijlocului fix tipizată se tipărește din această parte (formularul), cu datele din M2.

Schema `fa`, prefix `Erp.FixedAssets`, erorile M7 în plaja `65850–65949`. Această parte acoperă **inventarierea** mijloacelor fixe, a obiectelor de inventar în folosință și a bunurilor terților (decizia, comisiile, listele pe locații, scanarea etichetelor, constatarea stării, diferențele și documentele generate din ele, procesul-verbal) și **rapoartele modulului**: registrul numerelor de inventar, fișa mijlocului fix tipizată, balanța pe grupe, situația activelor imobilizate pentru situațiile financiare anuale, situația amortizării, contabil vs fiscal, proiecția, secțiunea de active din SAF-T (D406) și tabloul de bord. Documente părinte: [M1](M1-CONFIGURARE.md)–[M6](M6-OBIECTE-FOLOSINTA.md); [Stocuri S6](../05-stocuri/README.md) (inventarierea stocurilor, același model de liste și scanare); [Finanțe C4 și C5](../02-finante-contabilitate/README.md) (D406, situațiile financiare). Reguli de cod: [Bune practici](../../bune-practici/BUNE_PRACTICI.md).

**Ce trebuie știut înainte de citire (context autonom):**

- Produs ERP on-premise, SQL Server case sensitive (`SQL-21`), .NET 10 + MediatR, Dapper și proceduri stocate, **fără ORM**, fără componente plătite (scanarea în browser folosește biblioteca open source ZXing, licență Apache 2.0; terminalele cu scaner lucrează ca tastatură).
- Inventarierea e un document `INV` (`fa.AssetCount`) cu **instantaneul** evidenței la data inventarului (ce ar trebui să fie, unde, la cine) și cu **constatările** comisiei (ce s-a găsit). Diferențele nu schimbă nimic direct: la validare, M7 generează **documentele celorlalte părți** (lipsă `IMF-LIP` / `OBC-LIP`, plus `MFI-PLS`, bon de mișcare pentru bunurile găsite în alt loc, depreciere sau casare propuse), prin grupul de consum `COUNT_DIFF` (M1 §3.3).
- Rapoartele citesc **jurnalele** (valorile din `fa.AssetLedger`, M2; folosința din `fa.InUseMovement`, M6; locul din `fa.AssetPlacement`, M4), la orice dată. Rapoartele mari rulează pe replica de raportare, dacă există (doc 01, NFR).
- **Ce NU face M7:** nu inventariază stocurile (S6); nu întocmește situațiile financiare (C5) și nu generează fișierul D406 (C4), doar le dă datele prin contracte.

## 1. Scop și perimetru

| Zonă | Ce face M7 | Ce NU face (și cine face) |
| --- | --- | --- |
| Decizia și comisiile | Documentul de inventariere: data, perimetrul (firmă, locații, grupe, ce se inventariază), comisia centrală și comisiile pe locații | Decizia semnată (atașament) |
| Listele | Generate pe locație și persoană din instantaneu, tipărite sau pe telefon | — |
| Scanarea | În browser (camera telefonului) sau cu terminalul; marcarea găsit / alt loc / necunoscut, starea tehnică, poza | Inventarul stocurilor (S6) |
| Diferențe | Lipsuri, plusuri, bunuri în alt loc, propuneri de depreciere și casare; documentele M4–M6 generate la validare | Înregistrarea contabilă (din documentele generate) |
| Rapoarte | Registre, fișe, balanțe, situații anuale, D406, tablou de bord | Bugetul și analizele (02.13) |

## 2. Model de domeniu

```
 fa.AssetCount (INV: data, perimetrul, comisia centrală, starea)
   ├─ fa.AssetCountCommittee × N (locație sau grup de locații, membrii)
   ├─ fa.AssetCountLine × N      (instantaneul: mijloc fix / poziție OB / bun al terților, locul și persoana așteptate,
   │                               valoarea contabilă; constatarea: găsit, cantitate, loc constatat, stare, poza, scanat de, la)
   ├─ fa.AssetCountExtra × N     (bunuri găsite fără corespondent: etichetă necunoscută, bun fără etichetă)
   └─ fa.AssetCountResolution × N (diferența → documentul generat: IMF-LIP, OBC-LIP, MFI-PLS, BMF, OBT, MVM-DEP, IMF-CAS)
```

Reguli de business:

1. **Instantaneul se ia la pornire** (`Status` 2 „În desfășurare”): liniile se generează din evidență la data inventarului; operațiile cu dată ulterioară nu schimbă lista. Operațiile cu dată anterioară validate după pornire apar ca avertisment („evidența s-a schimbat după instantaneu”) și pot fi aduse în listă cu „Reîmprospătează liniile nescanate”.
2. **Un bun e într-un singur inventar deschis** (`65851`): două inventare cu perimetre care se suprapun nu pot fi în desfășurare în același timp.
3. **Pe durata inventarului, mișcările în locațiile inventariate cer confirmare** (avertisment pe bonul de mișcare și pe transfer), dar nu sunt blocate.
4. **Fiecare diferență are o rezolvare** înainte de validare (`65860`): lipsă (imputată sau nu), plus (cu valoarea justă), alt loc (mutare), stare (depreciere, casare, nicio acțiune), sau „eroare de scanare” cu motiv.
5. **Validarea generează documentele ca ciorne legate** (`COUNT_DIFF`) și închide inventarul doar după validarea lor, ca procesul-verbal să arate documentele finale (starea 3 „Validat”, apoi 4 „Închis”).
6. **Bunurile neinventariabile fizic** (necorporale, investiții în curs, terenuri) apar în listă ca „verificare documentară” (contract, licență, extras de carte funciară), confirmată de comisie fără scanare.

## 3. Entități și documente

### 3.1 Documentul de inventariere (`fa.AssetCount`, `INV`)

**Antet**: tranzacția (`INV-ANUAL`, `INV-PARTIAL`, `INV-PREDARE` pentru schimbarea gestionarului), numărul, data inventarului, perimetrul (locații, grupe; bife: mijloace fixe, obiecte în folosință, bunuri ale terților), comisia centrală (președinte, membri), decizia (atașament), termenul, starea (1 Ciornă · 2 În desfășurare · 3 Validat · 4 Închis · 9 Anulat).

**Comisiile pe locații**: fiecare comisie primește locațiile ei și vede pe telefon doar listele lor.

### 3.2 Scanarea

Pagina de scanare (responsivă, pentru telefon) are: locația curentă (aleasă sau scanată de pe eticheta locației), lista așteptată, câmpul de scanare (camera sau terminalul). La scanarea unei etichete:

| Situație | Marcare |
| --- | --- |
| Bunul e pe lista locației | Găsit ✓; opțional starea tehnică (bun, uzat, defect, nefolosit) și o poză |
| Bunul e în evidență, dar în altă locație sau la altă persoană | „Găsit în alt loc” → rezolvare propusă: bon de mișcare (`BMF` / `OBT`) |
| Eticheta nu există în evidență sau bunul e ieșit | Linie „extra”, de identificat (plus sau eroare) |
| Bun fără etichetă | Linie „extra” adăugată manual, cu descriere și poză |

Obiectele de inventar pe cantitate se numără (cantitatea găsită pe poziție); cele pe bucată se scanează. Scanarea merge și offline (lista se descarcă pe telefon, rezultatele se trimit la reconectare, cu deduplicare pe `ScanId`).

### 3.3 Diferențele și documentele generate

| Diferență | Rezolvare | Document generat (ciornă) |
| --- | --- | --- |
| Mijloc fix negăsit | Lipsă imputată sau neimputabilă | `IMF-LIP` (M5) |
| Obiect de inventar negăsit (sau cantitate mai mică) | Lipsă imputată sau neimputabilă | `OBC-LIP` (M6) |
| Bun găsit fără corespondent, care e al firmei | Plus la valoarea justă | `MFI-PLS` (M2) pentru mijloace fixe; pentru obiecte de inventar, intrare în stoc prin S2 (plus de inventar) și apoi dare în folosință |
| Găsit în alt loc | Mutare | `BMF` (M4) sau `OBT` (M6) |
| Stare „defect”, „nefolosit” | Depreciere, casare sau conservare propuse | `MVM-DEP`, `IMF-CAS`, `CNS-PUN` (M4, M5) |
| Bun al terților negăsit | Notificare proprietar (fără document contabil) | Sarcină pentru administrator |

### 3.4 Procesul-verbal și registrul-inventar

Procesul-verbal de inventariere (QuestPDF) cuprinde perimetrul, comisiile, rezultatele pe locații, diferențele cu documentele lor și propunerile. Listele de inventariere se tipăresc în formatul tipizat (lista de inventariere pentru mijloace fixe și obiecte de inventar, OMFP 2634) cu valoarea contabilă și valoarea de inventar. Rândurile pentru **registrul-inventar** (formular 14-1-2, ținut de Finanțe) se dau prin `IAssetCountResultQuery` (6), pe conturi.

### 3.5 Rapoartele modulului

| Raport | Conținut | Sursa |
| --- | --- | --- |
| Registrul numerelor de inventar | Numerele alocate în ordine, cu denumirea, data intrării, ieșirea; inclusiv cele anulate și cele ale componentelor (formularul tipizat) | `fa.Asset` |
| Fișa mijlocului fix | Formularul tipizat (OMFP 2634): identificare, intrare, PIF, durată, metodă, modernizări, reevaluări, amortizare anuală, ieșire; pe regimul contabil, opțional și fiscal | M2–M5 |
| Balanța pe grupe | Pe grupă sau cont: sold inițial, intrări, ieșiri, sold final, pentru brut, amortizare, depreciere; concordată cu balanța contabilă (C3) | Jurnalul |
| Situația activelor imobilizate | Anexa la situațiile financiare (formularul F40 al bilanțului anual): valori brute, amortizare și ajustări pe categoriile din formular, cu creșteri, reduceri, transferuri și reevaluări | Jurnalul, prin `IFixedAssetStatementQuery` către C5 |
| Situația amortizării | Pe grupă și fișă: amortizarea lunii, a anului, cumulată | M3 |
| Contabil vs fiscal · Proiecția | Din M3 (ecranele `m3-03`, `m3-05`) | M3 |
| D406 active (SAF-T) | Secțiunea `Assets` și `AssetTransactions` pentru D406 anual sau la cerere: fiecare activ cu valorile pe an, tranzacțiile de intrare, amortizare, reevaluare, ieșire | Jurnalul, prin `ISaftAssetsQuery` către C4 |
| Tablou de bord | Valoare brută și netă pe grupe, amortizarea lunii, investiții în curs, coada de preluat, fișe fără PIF, bunuri neconfirmate, garanții care expiră, inventarul în curs, predări deschise | Toate |

## 4. Fluxuri principale

### 4.1 Inventarul anual 2026

1. Pe 01.12.2026, Paul Constantin creează `INV 000012` (`INV-ANUAL`), data 31.12.2026, perimetrul: toate locațiile Exemplu Distribuție, mijloace fixe + obiecte în folosință + bunuri ale terților. Decizia administratorului 22/2026 atașată; comisia centrală: Adrian Barbu (președinte), Sorina Munteanu, Mihai Stan; 4 comisii pe locații (Cluj birouri, Cluj depozit, Timișoara, Arad).
2. Pe 29.12, la pornire, instantaneul are 441 de mijloace fixe, 1.184 de poziții de obiecte de inventar (2.906 bucăți) și 14 bunuri ale terților.
3. Comisiile scanează între 29 și 31.12. Rezultate: 1 mijloc fix lipsă (MF 000402 videoproiector, sala de ședințe Cluj), 1 plus (un monitor fără etichetă în depozitul Cluj, identificat ca obiect de inventar neînregistrat, valoare justă 600,00), 3 bunuri găsite în alt loc, 2 bunuri cu stare „defect” propuse pentru depreciere (`DEPR`: linia de ambalare MF 000377 și cântarul de platformă), căștile Jabra ale lui Mihnea Pavel lipsă.
4. Rezolvări: `IMF 000034` (M5, imputată), `OBC 000019` (M6, imputată), plus OB prin S2, 3 bonuri de mișcare, `MVM 000027` (depreciere linie ambalare, cu evaluare) și un proces-verbal de constatare pentru cântar (fără depreciere, valoare mică).
5. Validarea inventarului pe 08.01.2027 generează ciornele; după validarea lor, `INV 000012` trece în „Închis”, iar procesul-verbal se tipărește și se semnează.

### 4.2 Situația activelor imobilizate la 31.12.2026

C5 cere `IFixedAssetStatementQuery` pentru 2026: rândurile pe categoriile formularului (terenuri și construcții, instalații tehnice și mașini, alte instalații și mobilier, avansuri și imobilizări în curs, imobilizări necorporale), cu sold inițial, creșteri (intrări, modernizări, reevaluări), reduceri (ieșiri, eliminarea amortizării la reevaluare), sold final, și separat amortizarea și ajustările. Concordanța cu balanța e verificată înainte (C3).

### 4.3 Cazuri limită

| Caz | Comportament |
| --- | --- |
| Bun scanat de două comisii | A doua scanare e marcată „deja găsit de comisia X”; nu dublează cantitatea |
| Bun vândut după data inventarului, înainte de scanare | Rămâne în instantaneu (exista la dată); scanarea lipsă e rezolvată ca „ieșit ulterior”, fără document |
| Etichetă deteriorată | Căutare după serie sau denumire; marcare „găsit, etichetă de reînnoit” → coada de etichete |
| Inventar parțial pe o locație în timpul anului | `INV-PARTIAL`, aceleași reguli, fără suprapunere cu alt inventar deschis |
| Schimbarea responsabilului de loc | `INV-PREDARE` pe locație, cu predătorul și primitorul în comisie |

## 5. Evenimente

| Eveniment | Direcție | Conținut | Consumatori |
| --- | --- | --- | --- |
| `InventariereMfPornita` v1 | Publicat | Perimetrul, data | M4, M6 (avertismentele de mișcare) |
| `InventariereMfValidata` v1 | Publicat | Rezultatele, documentele generate | Finanțe (registrul-inventar), 02.13 |
| `InventariereMfInchisa` v1 | Publicat | — | C3 (verificarea anuală „inventar efectuat”) |
| `MijlocFix*`, `ObiectInventar*` | Consumate | — | Tabloul de bord, rapoartele (proiecții de citire) |

## 6. Contracte publice (`Erp.FixedAssets.Contracts`, partea M7)

```csharp
public interface IFixedAssetStatementQuery
{
    /// Pentru C5 (pasul M7.5): situația activelor imobilizate pe conturile grupelor, pe regimul contabil, între lunile din from și to.
    Task<IReadOnlyList<FixedAssetStatementRowDto>> GetAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);
}
public sealed record FixedAssetStatementRowDto(string AccountCode, string? DepreciationAccountCode, string? ImpairmentAccountCode,
    decimal GrossOpening, decimal GrossIncreases, decimal GrossDecreases, decimal GrossScrapped, decimal GrossClosing,
    decimal DepreciationOpening, decimal DepreciationYear, decimal DepreciationDecreases, decimal DepreciationClosing,
    decimal ImpairmentOpening, decimal ImpairmentIncreases, decimal ImpairmentDecreases, decimal ImpairmentClosing);

public interface ISaftAssetsQuery
{
    /// Pentru C4 (pasul M7.6): secțiunea de active a D406 anuale pe exercițiul financiar (lunile din from și to): fișele și tranzacțiile lor.
    Task<SaftAssetsDto> GetAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);
}
public sealed record SaftAssetsDto(IReadOnlyList<SaftAssetDto> Assets, IReadOnlyList<SaftAssetTransactionDto> Transactions);

public interface IAssetCountResultQuery
{
    /// Pentru registrul-inventar (Finanțe): valoarea contabilă și de inventar pe conturi, după inventariere.
    Task<IReadOnlyList<AssetCountAccountRowDto>> GetByAccountAsync(long assetCountId, CancellationToken ct);
}
```

## 7. Schema SQL `fa` (partea M7)

| Tabel | Cheie primară | Chei unice / străine | Indecși |
| --- | --- | --- | --- |
| `fa.AssetCount` | `Id bigint` | UX `(CompanyId, NumberKey)`; FK `TransactionTypeId` | `(CompanyId, CountDate)` |
| `fa.AssetCountCommittee` · `fa.AssetCountCommitteeMember` | `Id int` | FK `AssetCountId`, `EmployeeId` | — |
| `fa.AssetCountLine` | `Id bigint` | FK `AssetCountId`; exact una dintre `AssetId`, `InUseRecordId`, `ThirdPartyAssetId` (`CHECK`); UX `(AssetCountId, AssetId)` etc. | `(AssetCountId, ExpectedLocationId)`; `(AssetCountId, LabelCode)` pentru scanare |
| `fa.AssetCountScan` | `Id bigint` | FK `AssetCountLineId NULL`; UX `(ScanId)` (deduplicare offline) | `(AssetCountId, ScannedAt)` |
| `fa.AssetCountExtra` · `fa.AssetCountResolution` | `Id bigint` | FK `AssetCountId`; rezoluția cu `DocumentType` + `DocumentId` | — |

Rapoartele mari (balanța pe grupe, situația activelor, D406) sunt proceduri set-based pe jurnal (`fa.usp_Report_GroupBalance`, `fa.usp_Report_FixedAssetStatement`, `fa.usp_Report_SaftAssets`), cu ținta sub 5 secunde pentru 10.000 de fișe și un an de mișcări.

**Erorile M7** (`65850–65949`):

| Cod | Nume | HTTP | Când |
| --- | --- | --- | --- |
| 65850 | `FA_COUNT_STATUS` | 409 | Inventarul nu este în starea cerută (ciornă la salvare și pornire, în desfășurare la reîmprospătare; pasul M7.1) |
| 65851 | `FA_COUNT_OVERLAP` | 409 | Alt inventar în desfășurare cu perimetru comun |
| 65852 | `FA_COUNT_NOT_RUNNING` | 409 | Scanare într-un inventar care nu e în desfășurare |
| 65853 | `FA_COUNT_LOCATION_NOT_ASSIGNED` | 403 | Comisia scanează într-o locație care nu e a ei |
| 65854 | `FA_COUNT_INVALID` | 400 | Date invalide ale ciornei: tranzacția, locațiile, grupele, membrii comisiilor, președintele, locația comisiei în afara perimetrului (pasul M7.1) |
| 65860 | `FA_COUNT_UNRESOLVED_DIFFERENCES` | 409 | Validare cu diferențe fără rezolvare |
| 65861 | `FA_COUNT_DOCUMENTS_PENDING` | 409 | Închidere cu documente generate încă în ciornă |
| 65862 | `FA_COUNT_LOCATIONS_UNFINISHED` | 409 | Validare cu locații neîncheiate, fără motivul forțării (Precizare D6) |
| 65870 | `FA_SUBSIDY_INVALID` | 400 | Subvenție invalidă: contul, suma, documentul, starea fișei sau suma peste valoarea netă rămasă (plan 5.1, răspunsul 14) |
| 65871 | `FA_SUBSIDY_PERIOD_DEPRECIATED` | 409 | Subvenție adăugată sau ștearsă într-o lună cu rularea de amortizare validată (plan 5.1) |
| 65870 | `FA_REPORT_PERIOD_OPEN` | 409 | Situația activelor imobilizate cerută pentru un an neînchis (avertisment, confirmabil pentru simulare) |

## 8. Permisiuni și roluri

| Permisiune | Contabil MF | Administrator patrimoniu | Șef administrativ | Membru comisie | Responsabil de loc |
| --- | --- | --- | --- | --- | --- |
| `FixedAssets.Count.View` (precizare M7.1) | ✓ | ✓ | ✓ | — | — |
| `FixedAssets.Count.Create` / `.Start` | ✓ | ✓ | — | — | — |
| `FixedAssets.Count.Scan` | — | ✓ | — | ✓ (locațiile comisiei) | ✓ (doar `INV-PREDARE`) |
| `FixedAssets.Count.Resolve` / `.Validate` | ✓ | ✓ (rezolvare) | ✓ (aprobare PV) | — | — |
| `FixedAssets.Count.ForceUnfinished` (Precizare D6) | ✓ | — | — | — | — |
| `FixedAssets.Reports.View` | ✓ | ✓ (fără valori fiscale) | ✓ | — | — |
| `FixedAssets.Reports.Statutory` (situații, D406) | ✓ | — | — | — | — |

## 9. Cerințe legale și integrări

| Cerință | Ce înseamnă pentru M7 |
| --- | --- |
| Legea contabilității 82/1991 și OMFP 2861/2009 | Inventarierea anuală și la schimbarea gestionarului; comisia numită prin decizie; listele de inventariere; procesul-verbal; valorificarea diferențelor; registrul-inventar |
| OMFP 2634/2015 | Registrul numerelor de inventar, fișa mijlocului fix, listele de inventariere (formulare tipizate, cu conținutul minim obligatoriu) |
| OMFP 1802 și formatul situațiilor financiare anuale | Situația activelor imobilizate (anexa F40) |
| SAF-T D406 (Ordinul ANAF 1783/2021 și modificările) | Secțiunea `MasterFiles/Assets` și `AssetTransactions`, la D406 anual pentru active |

**Precizări aplicate (27.11.2026):** C4 (D406 citește `ISaftAssetsQuery` pentru secțiunea de active); C5 (situația activelor imobilizate din `IFixedAssetStatementQuery`); Finanțe (registrul-inventar primește rândurile de mijloace fixe din `IAssetCountResultQuery`); C3 (verificarea anuală „inventarierea mijloacelor fixe închisă” la închiderea anului, din `InventariereMfInchisa`); S6 (aceeași componentă de scanare, cu ZXing, refolosită).

## 10. Rapoarte

Lista completă e în 3.5. Toate se exportă în Excel (ClosedXML) și PDF (QuestPDF), se pot programa (trimitere lunară pe e-mail, 02.13) și respectă drepturile pe firmă și pe valorile fiscale.

## 11. Ecrane principale

Machetele sunt în [ecrane/m7-inventariere-rapoarte/](ecrane/m7-inventariere-rapoarte/).

| Ecran | Conținut principal | Machetă |
| --- | --- | --- |
| Inventariere | Formularul `INV 000012`: perimetrul, comisiile, progresul pe locații, diferențele | `m7-01-inventariere` |
| Scanare | Pagina de telefon a comisiei pentru sala de ședințe Cluj: lista așteptată, scanările, lipsa | `m7-02-scanare` |
| Diferențe | Diferențele inventarului cu rezolvările și documentele generate | `m7-03-diferente` |
| Fișa mijlocului fix (tipizată) | Formularul tipărit pentru stivuitorul MF 000412 | `m7-04-fisa-mf-tipizata` |
| Balanța pe grupe | Sold inițial, intrări, ieșiri, sold final pe grupe, brut și amortizare, cu concordanța | `m7-05-balanta-grupe` |
| Registrul numerelor de inventar | Numerele alocate, inclusiv componentele și numerele ieșite | `m7-06-registru-numere` |
| Tablou de bord | Indicatorii modulului pentru contabil și administratorul de patrimoniu | `m7-07-tablou-de-bord` |

## 12. Criterii de acceptare și teste cheie

| # | Criteriu | Test |
| --- | --- | --- |
| M7-A1 | Instantaneul la pornire are exact evidența de la data inventarului; o operație ulterioară nu schimbă lista | Test de integrare |
| M7-A2 | Scanările offline trimise de două ori nu dublează (deduplicare pe `ScanId`) | Test de integrare |
| M7-A3 | Validarea `INV 000012` cu diferențele din 4.1 generează exact ciornele din 4.1; închiderea e refuzată cât una e ciornă (`65861`) | Test de integrare (cu M2, M4, M5, M6) |
| M7-A4 | Două inventare suprapuse nu pot fi pornite (`65851`) | Test de integrare |
| M7-A5 | Balanța pe grupe la 31.12.2026 se potrivește cu soldurile `21x`, `28xx`, `29xx` din balanța contabilă | Test de integrare (cu C3) |
| M7-A6 | Situația activelor imobilizate: sold inițial + creșteri − reduceri = sold final pe fiecare categorie | Test de proprietăți |
| M7-A7 | `ISaftAssetsQuery` produce secțiunea validă după schema XSD a SAF-T pentru datele de test | Test de integrare (cu C4) |
| M7-A8 | Rapoartele mari rulează sub 5 secunde pe 10.000 de fișe | Test de performanță |

**Precizări M7.1 (11.12.2026):** documentul `INV` (`fa.AssetCount`, migrarea `2026.12.228`, seria `INV` existentă) are perimetrul pe locații și grupe (fără rânduri = toate; grupele filtrează numai mijloacele fixe, ecranul alege doar locațiile), cele trei bife, decizia ca referință text (atașamentul semnat rămâne în fișierele documentului) și comisiile: cel mult una centrală, fiecare cu membri și exact un președinte, iar comisiile pe locații numai cu locații din perimetru (`65854`). Instantaneul (`fa.tvf_AssetCountSnapshot`) ia la pornire: mijloacele fixe intrate până la dată și neieșite la ea (o ieșire ulterioară le lasă în listă), fără componente și fără grupele de obiecte de inventar, cu locul și persoana din plasarea valabilă la dată și valoarea contabilă netă `BOOK` din jurnal (lunile până la data inventarului, inclusiv luna ei); necorporalele, terenurile și investițiile în curs ca „verificare documentară”; conservarea la dată marcată pe linie; pozițiile de obiecte de inventar cu cantitate la dată (o poziție fără locație intră numai în perimetrul complet); bunurile terților primite și nerestituite la dată. Suprapunerea (`65851`) înseamnă o categorie comună și o locație comună (perimetrul complet se suprapune cu orice); grupele nu intră în comparație. Avertismentul „evidența s-a schimbat după instantaneu” numără diferențele dintre liniile nescanate și instantaneul recalculat; „Reîmprospătează liniile nescanate” le șterge, actualizează sau adaugă, fără a atinge liniile cu constatare. Permisiunea nouă `FixedAssets.Count.View` (vederea inventarelor și a listelor; atributul de permisiune acceptă una singură); scanarea nu e a contabilului (rolul `CONTABIL_MF` primește toate drepturile modulului, mai puțin aprobarea ieșirilor și `Count.Scan`); `MEMBRU_COMISIE` (rolul Stocurilor) primește `Count.Scan`. `InventariereMfPornita` are perimetrul, categoriile și numărul liniilor; avertismentul pe bonul de mișcare și pe transferul de obiecte de inventar se citește sincron (`/asset-counts/running`) pentru locațiile de destinație ale liniilor (și sursele liniilor deja salvate ale bonului), nu din eveniment. Listele de inventariere urmează formularul Cod 14-3-12/b din OMFP 2634/2015 (anexa din dosarul modulului): câte o listă pe locație și fel, bunurile terților separat cu proprietarul și actul de predare, semnăturile comisiei locației (sau ale celei centrale) și ale gestionarului. Ecranul „Inventarieri” (`/mijloace-fixe/inventarieri`, m7-01) are lista, ciorna cu comisiile, pornirea, progresul pe locații cu liniile, avertismentul cu reîmprospătarea, listele PDF și anularea. *Precizare 5.1 (13.12.2026):* coloanele „Valoarea de inventar” și „Depreciere” din listele tipărite se completează din rezultat (`AssetCountValuation`): pentru bunul negăsit rămân goale, pentru cel rezolvat cu depreciere valoarea de inventar e valoarea recuperabilă stabilită de comisie și deprecierea = valoarea contabilă − valoarea recuperabilă, cu motivul; pentru bunul găsit fără depreciere valoarea de inventar = valoarea contabilă. Decizia de inventariere semnată se atașează într-un câmp propriu al inventarului (`fa.AssetCount.DecisionAttachmentId`, migrarea `2026.12.246`; `POST`/`GET /asset-counts/{id}/decision`, dreptul `FixedAssets.Count.Create` pentru atașare și `FixedAssets.Count.View` pentru descărcare), lângă referința text; o decizie nouă o înlocuiește pe cea veche, iar la inventarul închis sau anulat atașarea e refuzată (`65405`). Ecranul m7-01 are butoanele „Atașează decizia semnată” (sau „Înlocuiește decizia”) și descărcarea ei (sesiunea 6, E1). Avertismentul de mișcare ia și locul sursă al liniilor noi, nesalvate, ale transferului de obiecte de inventar. Componentele (fișe cu părinte) nu intră ca linii proprii în listă: s-ar număra ca lipsă, deși se inventariază odată cu bunul principal. *Precizare 5.1 (13.12.2026, sesiunea 5, T4; decizia responsabilului proiectului: afișare informativă sub bunul principal, fără scanare proprie):* componentele la data inventarului (`fa.tvf_AssetComponentsAt`: intrate până la dată și neieșite la ea, valoarea `BOOK` după aceeași regulă a lunii) apar sub bunul principal în ecranul m7-01 și în listele PDF, cu numărul, denumirea și valoarea contabilă; valoarea lor intră în totalurile inventarului și pe locații și în rezultatul pe conturi (pe contul grupei componentei). Urmează constatarea principalului: găsit sau confirmat documentar = valoarea de inventar a componentei; lipsă = 0 (ieșirea principalului include componentele); deprecierea hotărâtă pe principal (valoarea recuperabilă a principalului) nu le schimbă. Nu au diferențe sau rezolvări proprii. Eticheta unei componente scanate se recunoaște ca „componentă a MF …” (rezultatul `5`; migrarea `2026.12.249`: `fa.AssetCountScan.ComponentOfLineId`/`ComponentAssetId`), nu ca bun extra, și nu marchează principalul găsit. Valoarea componentelor se calculează la citire, nu e păstrată în instantaneu.

**Precizări M7.2 (11.12.2026):** scanările stau în `fa.AssetCountScan` (migrarea `2026.12.229`), una pe `ScanId` generat pe telefon (indexul unic face retrimiterea offline inofensivă: lotul primit deja întoarce aceleași rezultate, marcate „duplicat”, M7-A2). Comisia scanează numai locațiile ei (`fa.tvf_AssetCountUserLocations`): cele ale comisiilor pe locații din care face parte angajatul utilizatorului și, pentru membrii comisiei centrale, tot perimetrul (perimetrul complet = toate locațiile active); altfel `65853` (403). Scanările se primesc numai cu inventarul în desfășurare (`65852`). Rezultatul: eticheta liniei (comparată fără majuscule) în locația ei sau pe o linie fără locație = găsit; în altă locație = „găsit în alt loc” (constatarea trece pe locul scanat; bonul de mișcare se propune la diferențe, M7.3); eticheta necunoscută în instantaneu, inclusiv a unui bun ieșit = extra; codul lipsă cu descriere = bun fără etichetă. Cantitatea: mijloacele fixe și bunurile terților găsite = 1; pe pozițiile OB cantitatea numărată înlocuiește constatarea, iar o scanare fără cantitate adaugă 1. Bunul găsit deja de altă comisie primește în răspuns numărul acelei comisii („deja găsit de comisia X”, 4.3), fără dublarea cantității la mijloacele fixe și bunurile terților. Starea tehnică (bun, uzat, defect, nefolosit) e ultima dată; poza se atașează scanării (`core.Attachment` pe documentul `INV`, numai cu legătură la server, de cel care a scanat). Pagina „Scanare” (`/mijloace-fixe/scanare`, m7-02, permisiunea `FixedAssets.Count.Scan`) alege locația din lista comisiei sau după codul locației, primește codul de la terminal ca tastatură (Enter) sau de la cameră (ZXing, `@zxing/browser`, componenta comună `BarcodeCamera`), păstrează lista locației și coada scanărilor în browser și trimite coada la reconectare (cel mult 500 de scanări într-un lot; o eroare a serverului 5xx o păstrează, o eroare a cererii o scoate cu mesaj; când serverul refuză numai anumite scanări, cu erorile pe `scans[i]` (de exemplu codul mai lung de 40 de caractere), ies din coadă numai acelea, fiecare cu mesajul ei, iar restul lotului pleacă imediat din nou, R137). Loturile pleacă unul după altul cât timp coada scade, deci și scanarea făcută cât timp pleca lotul dinainte pleacă imediat după el, iar „Încheie locația” le așteaptă pe toate (R136).

*Precizare 5.1 (13.12.2026, sesiunea 6, E20):* etichetele locațiilor se tipăresc din ecranul inventarului („Etichetele locațiilor (PDF)”, dreptul `FixedAssets.Count.View`; `GET /api/fixed-assets/asset-counts/{id}/location-labels`, `fa.usp_AssetCount_LocationLabels`): câte una pe locația perimetrului (perimetrul complet = toate locațiile active), cu codul locației drept cod de bare, denumirea și firma, în formatul ales sau în cel implicit al etichetelor; tipărirea nu se jurnalizează. Pagina de scanare descarcă dintr-o dată listele tuturor locațiilor comisiei („Descarcă listele tuturor locațiilor”, cu scanările din coadă reaplicate) și păstrează locațiile comisiei pe telefon, așa că fără legătură cu serverul se poate trece și în altă locație, cât timp pagina e deschisă.

**Precizări M7.3 (11.12.2026):** diferențele se calculează din linii și scanări (`fa.tvf_AssetCountDifferences`): lipsă (mijloc fix sau bun al terților nescanat, poziție OB cu cantitate mai mică), plus de obiecte de inventar, găsit în alt loc, stare „defect” sau „nefolosit”, extra (scanare fără linie, inclusiv bunul fără etichetă) și verificare documentară neconfirmată. Tabelul `fa.AssetCountExtra` din 7 nu se creează: rândul de scanare extra ține locul lui. Rezolvările stau în `fa.AssetCountResolution` (migrarea `2026.12.230`), una pe linie și fel de diferență sau pe scanarea extra, cu rezolvările permise pe felul diferenței și al bunului (aceeași matrice în server și în ecran; altfel `65854`): lipsa imputată (persoana și suma, fără TVA), neimputabilă, plus, mutare, depreciere (cu valoarea de inventar, adică recuperabilă, stabilită de comisie), casare, conservare, fără acțiune sau eroare de scanare (ambele cu motiv), ieșit ulterior, confirmat documentar. Validarea cere toate diferențele rezolvate (`65860`, cu numărul lor) și generează în aceeași tranzacție câte o ciornă pe fel, datată în ziua curentă și legată de rezolvările ei: `IMF-LIP` cu imputările, `OBC-LIP` cu tratamentul pe linie, `BMF-MAN` spre locul găsit (persoana, centrul de cost, departamentul și custodia rămân ale plasării curente), `OBT-MAN`, `MVM-DEP` cu valoarea recuperabilă, `IMF-CAS`, `OBC-MAN` (casarea OB), `CNS-PUN` și `MFI-PLS` pentru plusul de mijloc fix, cu valoarea justă (intrare sursată din inventar, linia sursă fiind rezolvarea; contată `21x` = `4754` și reluată pe `7584` din M7.8; ciorna se completează pe loc cu locul, responsabilul și centrul de cost); plusul sub pragul de valoare, pe o grupă corporală fără bunuri sub prag, e refuzat la rezolvare (`FA_COUNT_INVALID`), ca bunul să fie trecut ca plus de obiecte de inventar. Ciornele se creează prin comenzile modulelor, fără pipeline-ul lor; permisiunile utilizatorului care validează se verifică pentru fiecare fel de operație OB, iar din 12.12.2026 (plan 5.1) și pentru celelalte documente generate, înainte de orice ciornă: `FixedAssets.Disposal.Create` (lipsa și casarea de mijloace fixe), `FixedAssets.Transfer.Create`, `FixedAssets.ValueChange.Create`, `FixedAssets.Conservation.Manage` și `FixedAssets.Intake.Create` (plusul); lipsa unui drept refuză validarea cu 403. Plusul de obiecte de inventar și bunul extra trecut la o grupă OB nu generează document: intrarea în stoc prin S2 se face manual. Bunul terților negăsit se rezolvă „fără acțiune” cu motivul, fără sarcină pentru administrator. Închiderea cere toate documentele generate validate (`65861`; o ciornă anulată sau ștearsă blochează închiderea). `InventariereMfValidata` are diferențele și documentele generate, iar `InventariereMfInchisa` antetul. Rezultatul pe conturi (`IAssetCountResultQuery`) grupează mijloacele fixe pe contul de imobilizare al grupei: valoarea contabilă și valoarea de inventar (zero pentru lipsă, valoarea recuperabilă pentru depreciere, la care se adaugă plusul la valoarea justă). Verificarea de închidere `FA_ANNUAL_COUNT` (C3, blocantă, cu derogare) se aplică la închiderea lunii decembrie, dacă firma are mijloace fixe: cere un inventar închis în anul respectiv. Procesul-verbal PDF cuprinde perimetrul, comisiile, rezultatele pe locații, diferențele cu rezolvarea și documentul lor și semnăturile. Ecranul m7-03 este panoul „Diferențe la inventar” din fișa inventarului, cu filtrele, rezolvarea pe rând, salvarea, validarea, închiderea și procesul-verbal.

**Precizări M7.4 (11.12.2026):** rapoartele se citesc din jurnalul `fa.AssetLedger` (și `fa.InUseMovement` pentru obiectele de inventar), set-based. Grupa unui rând din jurnal este grupa în care era fișa atunci (`fa.tvf_AssetLedgerGroup`): reclasificarea apare ca ieșire din grupa veche și intrare în cea nouă. Balanța pe grupe ia lunile unui an (implicit ianuarie–luna curentă): soldul de dinainte de prima lună, intrările (mișcările pozitive), ieșirile (mișcările negative) și soldul final, pentru brut, amortizare și depreciere, fără grupele de obiecte de inventar. Concordanța (C3, M7-A5) se face numai pe regimul contabil: soldul final al fiecărui cont al grupelor (21x debitor, 28xx și 29xx creditoare, cu analiticele lor) față de `IBalanceQuery` la sfârșitul ultimei luni; diferența = registru − balanță. Situația amortizării dă, pe fișă și grupă, amortizarea lunii (mișcările de amortizare ale lunii, nete de stornări), a anului până la lună și cumulată, cu valoarea brută și netă. Registrul numerelor de inventar are numerele în ordine, cu data intrării ca dată a alocării, documentul de intrare, grupa, situația (în evidență, ieșit sau compus, anulat) și data ieșirii, cu filtrele „inclusiv ieșite”, „inclusiv anulate” și „componente”, căutarea după prefixul numărului sau al denumirii și pagini de 100 (exportul le ia pe toate). Raportul „Obiecte în folosință” (M6 10) grupează pozițiile cu cantitate la o dată după grupa articolului, locație, centru de cost, vechimea dării (sub 1 an, 1–3 ani, peste 3 ani) sau articol. Fișa mijlocului fix (Cod 14-2-2) se tipărește pe un regim cu identificarea și operațiile pe document; amortizarea lunară se adună pe an. Rapoartele de valori cer `FixedAssets.Asset.ViewValues`, situația amortizării `FixedAssets.Depreciation.View`, registrul `FixedAssets.Asset.View`, raportul obiectelor `FixedAssets.InUse.View`.

**Precizări M7.5 (11.12.2026):** formularul F40 (structura OMF 2036/2025, rd. 01–56) e deja definit în Finanțe, cu formule pe conturi (C5 3.6); Mijloacele fixe nu îl mai calculează pe categorii, ci dau situația pe **contul grupei** (`IFixedAssetStatementQuery`, din `fa.usp_Report_FixedAssetStatement`, pe regimul contabil, fără obiectele de inventar, cu grupa de la data fiecărui rând din `fa.tvf_AssetLedgerGroup`), iar Finanțele pun contul pe rândul formularului. Semnătura din secțiunea 6 se schimbă față de schița inițială (an și cod de categorie) în perioadă și cont. Coloana 4 „din care dezmembrări și casări”, până acum 0, se calculează cu funcția nouă `DC(cont)` a formulelor (C5 3.5): reducerea valorii brute prin ieșirile de casare validate (`DisposalKind = SCRAP`, nete de stornări) pe contul grupei; rândurile 01–03, 05, 07–14 și 18 o folosesc cu aceleași conturi ca reducerile, avansurile (409x), plantele, leasingul și imobilizările financiare rămân 0. Fără modulul Mijloace fixe sau cu un filtru de dimensiune, `DC` dă 0. *Precizare 5.1 (12.12.2026):* cu filtru pe centrul de cost, `DC` ia casările după centrul de cost al liniei ieșirii (`fa.usp_Report_FixedAssetScrap`, `IFixedAssetStatementQuery.GetScrapByCostCenterAsync`); cu alt tip de dimensiune (proiect etc.) rămâne 0. Restul coloanelor rămân din balanță (sold, rulaje), concordate cu registrul în M7.4 (M7-A5). Vederea publicată `fa.vw_AssetLedgerFact` v1 are un rând pe mișcarea din jurnal: firma, fișa, numărul de inventar, grupa curentă, regimul, luna, tipul de operație, documentul (tip, id, linie) și deltele de brut, amortizare, depreciere și rezervă.

**Precizări M7.6 (11.12.2026):** D406 active (SAF-T Active) se depune **anual**, separat de D406 lunar/trimestrial, până la termenul situațiilor financiare (150 de zile de la încheierea exercițiului; clarificarea ANAF din 14.11.2022, `static.anaf.ro`, pagina SAF-T). Schema în vigoare: `Ro_SAFT_Schema_v249_2025.xsd` (pagina D406, actualizată 08.07.2025), cu definițiile `RO_SAFT_SchemaDefCod_16.02.2026.xlsx` (republicat 19.02.2026), din care vin codurile `AssetTransactionType` (foaia „Nomenclator imobilizări”: 10 achiziție, 20 vânzare, 30 amortizare, 40 transfer intern, 50 casare, 60/70 reevaluare negativă/pozitivă, 80/90 plus/minus de inventar, 100/110 ajustare/reversare, 120 cu titlu gratuit, 130 alte tranzacții), iar din exemplele ANAF de imobilizări (actualizate 26.05.2023) `AssetValuationType` = `contabil`, `ValuationClass` = codul din catalogul de clasificare și metoda în cuvinte („liniara”). Contractul `ISaftAssetsQuery` (secțiunea 6) ia perioada exercițiului în locul anului și dă două liste. Registrul (`fa.usp_Saft_Assets`) dă, pe regimul contabil și fără obiectele de inventar, fișele în evidență în perioadă (sold la început sau mișcări): bruta la început și la sfârșit, intrările (intrări și modernizări), transferurile (reclasificări, transferuri), ieșirile (bruta scoasă), valoarea netă la început și la sfârșit (bruta − amortizare − depreciere), amortizarea perioadei, reevaluarea netă, deprecierea perioadei (ca amortizare extraordinară, metoda „ajustare pentru depreciere”) și amortizarea cumulată; durata în luni și rata lunară liniară (100 / luni). Tranzacțiile sunt mișcările perioadei pe fișă și document: intrarea 10 (plusul de inventar `MFI-PLS` 80), modernizarea 10, amortizarea 30, reclasificarea și transferul 40, ieșirea după fel (vânzare 20, casare 50, lipsă 90, donație 120, celelalte 130), deprecierea 100 sau 110 după semn, reevaluarea 70 sau 60 după semnul variației nete, restul 130; valoarea de achiziție numai la intrări, valoarea contabilă ca variație a valorii nete (scăderile negative), suma tranzacției = câștigul sau pierderea la vânzare (venitul liniei − valoarea netă scoasă) sau variația netă la reevaluare, altfel 0. `InvestmentSupport` (subvențiile pentru investiții) este 0: registrul nu le ține. *Precizare 5.2 (12.12.2026):* `InvestmentSupport` este restul de reluat pe `7584` al fișei la sfârșitul perioadei (`fa.tvf_AssetGrantAt`: donațiile `4753` și plusurile `4754`), vezi răspunsul 14 al contabilului. Furnizorul activului (opțional în schemă) nu se trimite. Fișierul îl face Finanțele (`D406A`, C4 nota C4.5c).

**Precizări M7.7a (11.12.2026):** tabloul de bord (3.5, m7-07) e pe regimul contabil, la o dată aleasă, fără obiectele de inventar în valori (acestea au indicatorul lor, „Obiecte în folosință”); amortizarea lunii fără AML validat se arată ca estimare din planul curent. „Încheie locația” (m7-02) e informativ: păstrează momentul, utilizatorul și comisia, nu blochează scanările (o scanare nouă redeschide locația) și nu e condiție pentru închiderea inventarului. Eticheta deteriorată (4.3): bunul se caută în lista locației după cod, denumire sau serie și se marchează „găsit, etichetă de reînnoit” (scanarea cu marcaj, păstrată și offline); coada etichetelor de reînnoit e a mijloacelor fixe (singurele cu tipărire de etichete) și se golește la tipărirea etichetei după scanare.

*Precizare D6 (13.12.2026; decizia responsabilului proiectului, plan 5.3, punctul 6):* „Încheie locația” devine condiție: validarea inventarului (pasul dinaintea închiderii, singurul care generează documente) cere încheiate toate locațiile cu linii așteptate (`65862`, `FA_COUNT_LOCATIONS_UNFINISHED`). Se poate forța cu permisiunea nouă `FixedAssets.Count.ForceUnfinished` (rolul `CONTABIL_MF`) și un motiv obligatoriu (cel mult 500 de caractere): motivul și numărul locațiilor neîncheiate se păstrează pe inventar (`fa.AssetCount.UnfinishedLocationsReason`/`UnfinishedLocations`, migrarea `2026.12.257`) și intră în auditul validării; motivul fără permisiune e refuzat cu 403 (`FA_COUNT_FORCE_FORBIDDEN`). În m7-03, la refuz, utilizatorul cu permisiunea vede câmpul motivului și butonul „Validează cu locații neîncheiate”. Fraza de mai sus din M7.7a („nu e condiție pentru închiderea inventarului”) e înlocuită de această precizare.

*Precizare 5.1 (13.12.2026, sesiunea 6, E9a; decizia responsabilului proiectului din 13.12.2026):* pozițiile în folosință au serie (`fa.InUseRecord.SerialNumber`, migrarea `2026.12.253`), completată din „Obiecte în folosință” (coloana „Serie”, cu dreptul de dare în folosință; `POST /api/fixed-assets/in-use/records/{id}/serial-number`, auditat) și preluată de pozițiile noi la transfer și restituire. Seria se caută (prefix, fără majuscule) în lista obiectelor în folosință și, la eticheta deteriorată, în căutarea din pagina de scanare; lista locației o arată și pentru obiectele de inventar.

*Precizare 5.1 (13.12.2026, sesiunea 6, E9b; decizia responsabilului proiectului din 13.12.2026):* etichetele obiectelor de inventar se tipăresc în același format ca la mijloacele fixe (formatul ales, altfel cel implicit; PDF sau ZPL; `POST /api/fixed-assets/in-use/labels`, dreptul `FixedAssets.Label.Print`, auditat), din „Obiecte în folosință” (pozițiile bifate) și din coada etichetelor de reînnoit. Codul etichetei e codul poziției din lista de inventar: numărul individual, altfel codul articolului. Fiecare tipărire intră în `fa.InUseLabelPrint` (migrarea `2026.12.254`). Coada etichetelor de reînnoit cuprinde și obiectele de inventar marcate la scanare (butonul apare pe pozițiile cu un singur exemplar) până la o etichetă tipărită după scanare.

**Precizări M7.7b (11.12.2026):** bunurile terților intră în fișa pe persoană numai la cerere (opțiunea m6-03) și mereu în „Bunurile mele”; în predarea la plecare au rezolvările 1, 2 și 3, fără document generat, iar restituirea rămâne în ecranul Bunurile terților. Formatele de etichetă livrate rămân doar de citit (numai starea); numărul următor al unei serii nu scade. DataMatrix se codează cu ZXing.Net (Apache-2.0).

*Precizare 5.1 (13.12.2026, sesiunea 6, E10; decizia responsabilului proiectului din 13.12.2026):* codul DataMatrix al etichetei cuprinde numărul de inventar și denumirea bunului, despărțite de separatorul `|` (denumirea fără diacritice, numai ASCII tipăribil, cel mult 60 de caractere; un `|` din denumire devine `/`). La scanare se citește numai numărul de inventar, textul până la `|`: pe telefon (terminalul-tastatură și camera) și pe server (scanările și căutarea etichetei deteriorate). Code 128 și QR rămân numai cu numărul de inventar; etichetele locațiilor (E20) au numai codul locației.

## Precizări din 02.13 Raportare și BI (aplicate pe 27.11.2026)

Modulul 02.13 Raportare și BI ([README](../13-raportare-bi/README.md), părțile BI1–BI5) a fost documentat pe 27.11.2026. Precizările de mai jos completează acest document; unde textul de mai sus spune altceva, precizarea are prioritate. Vederile publicate sunt doar citire și sunt contracte versionate: o schimbare incompatibilă cere o versiune nouă a vederii (`_v2`), cu vechea păstrată o versiune de produs.

- **Vederea publicată** `fa.vw_AssetLedgerFact` (v1): mișcarea de valoare pe bun, regimul (contabil, fiscal), tipul de operație, documentul. Sursa setului de date „Mijloace fixe” din 02.13 și a secțiunii „mijloace fixe intrate” din raportul lunar al conducerii. [BI2 §9](../13-raportare-bi/BI2-DEPOZIT-DATE.md)

**Răspunsurile expertului contabil la întrebările 5.2 (12.12.2026).** Răspunsurile vin din fișierul „Raspunsuri expert contabil - intrebari specificatie.md” (expertul contabil al proiectului, 12.12.2026; OMFP 1802/2014, Codul fiscal, HG 2139/2004, Ghidul D406). Sunt opinia profesională a expertului, nu decizii ale responsabilului proiectului; punctele marcate de el „confirmare fiscală” așteaptă avizul unui consultant fiscal (planul, 5.4). Ce schimbă programul a intrat în lista planului (5.1).
- **11 Reluarea pe `7584` (M7.8).** Venitul din `4753`/`4754` = `7584` e impozabil la impozitul pe profit, iar amortizarea fiscală a bunurilor primite prin donație sau găsite plus e deductibilă (valoarea fiscală = valoarea justă). La microîntreprinderi venitul se scade din bază (confirmare fiscală pe regimul în vigoare în 2027, 5.4). Marcajul e al C4 (planul, 5.5).
  - *Precizare 5.1 (13.12.2026, sesiunea 6, E17):* documentul de amortizare (ecranul m3-01) arată reluarea lunii separat de amortizare: indicatorul „Reluare 475x” și tab-ul cu același nume, pe grupă și centru de cost (din liniile `GRANT_RELEASE` ale registrului contabil; câmpurile `GrantRelease` și `GrantReleases` ale `DepreciationRunDto`). Restul de reluat pe fiecare fișă era deja în tab-ul „Subvenții” al fișei bunului.
- **12 Valoarea contabilă din listele de inventariere (M7.1).** Valoarea trebuie să se regăsească în balanță la data inventarului: cu amortizarea lunii inventarului numai dacă data e ultima zi a lunii, altfel valoarea de la sfârșitul lunii anterioare; lista arată data la care e calculată valoarea. Făcut la 12.12.2026: `fa.tvf_AssetCountSnapshot` lasă afară amortizarea lunii inventarului când data nu e ultima zi a lunii (celelalte mișcări ale lunii rămân), iar lista PDF a mijloacelor fixe arată „Valoarea contabilă la” (`AssetCountValuation.ValueDate`); instantaneul luat la pornire nu se recalculează pentru inventarele deja pornite.
- **14 D406 active, `InvestmentSupport` (M7.6, M7.8).** Se raportează: soldul rămas pe fișă, la sfârșitul perioadei, al tuturor conturilor `475x` (`4751`, `4752`, `4753`, `4754`, `4758`) = valoarea inițială − reluările pe `7584`. Registrul ține acum pe fișă numai donațiile și plusurile (`4753`, `4754`); subvențiile `4751`/`4752`/`4758` pe fișă sunt punct nou în 5.1. Făcut la 12.12.2026 pentru `4753`/`4754`: `fa.tvf_AssetGrantAt(@CompanyId, @AtDate)` dă restul la data sfârșitului perioadei (jurnalul intrării până la luna datei; restructurările, ieșirile și AML validate până la ea; un document stornat după dată nu mai intră, aproximare acceptată), iar `SaftAssetDto.InvestmentSupport` îl duce în fișier. *Precizare 5.1 (12.12.2026):* subvențiile `4751`/`4752`/`4758` se țin pe fișă în `fa.AssetSubsidy` (migrarea `2026.12.243`; tab-ul „Subvenții” al fișei, cu dreptul `FixedAssets.Intake.Validate` pentru adăugare și ștergere și `FixedAssets.Asset.ViewValues` pentru vedere): contul, suma, data acordării și documentul. Încasarea și înregistrarea `5121`/`445` = `475x` le face contabilul în Finanțe; modulul le urmărește și le reia: `fa.tvf_AssetGrant` și `fa.tvf_AssetGrantAt` le adună cu operația `SUBSIDY_<cont>`, deci rularea de amortizare le reia pe `7584` în aceeași proporție cu amortizarea (`475x` = `7584`, cheile `GovernmentSubsidy`, `SubsidyLoan`, `OtherSubsidy`), ieșirea le închide pe restul rămas, iar `InvestmentSupport` le include. Subvenția se adaugă numai pe fișele în folosință, conservare sau amortizate integral, cel mult până la valoarea netă `BOOK` minus subvențiile rămase deja (`65870`), și nu se adaugă sau șterge dacă există o rulare de amortizare validată pentru luna acordării sau una ulterioară (`65871`); o corecție după reluare se face în Finanțe.

## Decizii

| # | Întrebare | Decizia | Stare |
| --- | --- | --- | --- |
| 1 | Ce se inventariază | Mijloace fixe, obiecte în folosință și bunuri ale terților, în același document, cu liste separate | ✓ Aprobat autonom (27.11.2026) |
| 2 | Instantaneul | La pornire, cu reîmprospătarea liniilor nescanate la cerere | ✓ Aprobat autonom |
| 3 | Scanarea | În browser cu ZXing (open source) și cu terminale-tastatură; offline cu deduplicare | ✓ Aprobat autonom |
| 4 | Mișcările în timpul inventarului | Permise cu avertisment, nu blocate | ✓ Aprobat autonom |
| 5 | Diferențele | Rezolvare obligatorie; documentele celorlalte părți generate ca ciorne legate | ✓ Aprobat autonom |
| 6 | Plusul de obiecte de inventar | Intrare în stoc prin S2 și dare în folosință, nu direct în evidență | ✓ Aprobat autonom |
| 7 | Formularele tipizate | Registrul numerelor de inventar, fișa MF, listele, PV, cu QuestPDF | ✓ Aprobat autonom |
| 8 | Situația activelor imobilizate | Calculată din jurnal și dată C5 prin contract | ✓ Aprobat autonom |
| 9 | D406 active | Secțiunea dată C4 prin contract, din jurnal | ✓ Aprobat autonom |
| 10 | Tabloul de bord | În modul, pentru contabil și administrator; analizele avansate în 02.13 | ✓ Aprobat autonom |

*Precizare 5.1 (13.12.2026, sesiunea 6, E4):* banda filelor din „Mijloace fixe › Rapoarte” e așezată pe secțiuni, ca meniul din m7-05: Registru (fișele fără PIF, garanțiile, intrările, registrul numerelor, balanța pe grupe), Amortizare, Operații, Ieșiri, Obiecte în folosință; secțiunile fără rapoarte vizibile (drepturi) nu apar, iar săgețile trec de la o secțiune la următoarea.

*Precizare 5.1 (13.12.2026, sesiunea 6, E5):* ciorna inventarului are selectorul grupelor de perimetru (numai cu mijloacele fixe bifate; grupele de obiecte de inventar nu apar), iar salvarea din ecran păstrează grupele (înainte le trimitea goale). La pornire, mijloacele fixe a două inventare se suprapun (`65851`) numai dacă și grupele au ceva comun (fără grupe = toate); obiectele în folosință și bunurile terților se compară ca înainte, pe locații.

*Precizare 5.1 (13.12.2026, sesiunea 6, E7):* situația amortizării din ecran are selectorul regimului (BOOK, TAX, IFRS), care trece și în export (`bookCode`). Registrul numerelor arată data alocării reale: momentul în care validarea documentului a dat numărul (`fa.Asset.InventoryNumberAllocatedAt`, migrarea `2026.12.250`, ziua în Europe/Bucharest); fișele numerotate înainte de migrare și cele preluate inițial, cu numărul scris, păstrează data intrării. Data intrării rămâne în indicația celulei și în export, care are și codul de clasificare și locul. Butonul „Registrul (formular tipizat)” tipărește formularul Cod 14-2-1 din anexele OMFP 2634/2015 (`/reports/number-register/print`, cu filtrele ecranului, toate numerele): entitatea și numărul paginii, coloanele 1 numărul de inventar, 2 codul de clasificare, 3 denumirea cu seria, 4 locul curent, 5 alte mențiuni (data alocării, documentul de intrare, componenta, situația cu data ieșirii).

*Precizare 5.1 (13.12.2026, sesiunea 6, E8):* balanța pe grupe (m7-05) are comutatoarele „Pe conturi” (aceleași sume adunate pe server pe contul de imobilizare, de amortizare și de depreciere, cu grupele lor), „Cu deprecieri” (coloanele deprecierii, inclusiv deprecierea finală, și în total) și „Lunile nevalidate estimate din plan” (`estimateFromPlan`): lunile perioadei de după ultima fișă AML validată a anului primesc amortizarea planurilor curente (`IDepreciationForecast`, fără investițiile în curs), numai în afișare, cu nota lunilor estimate; concordanța se face pe valorile înregistrate. Pe regimul contabil, pe lângă concordanța C3 pe conturile grupelor, apar două concordanțe informative, care nu schimbă „registrul se potrivește”: `8035` = obiectele în folosință la sfârșitul lunii față de soldul rolului `InventoryObjectInUse`, și `231.PRL` = rămasul de preluat al cozii (mijloacele fixe din facturi și NIR-uri contate până la sfârșitul lunii, partea pe bucăți rotunjită prin `IPrecisionService`) față de soldul rolului `AssetPendingIntake`. Coada e starea de azi, deci `231.PRL` apare numai când perioada se termină în luna curentă sau după; ciornele MFI-FF nevalidate au rezervat deja bucățile și apar ca diferență până la validare. Etichetele `8035`/`231.PRL` sunt conturile implicite ale rolurilor; sumele vin din conturile rolurilor, oricare ar fi.

*Precizare 5.1 (13.12.2026, sesiunea 6, E9):* rândurile „De făcut” ale tabloului de bord deschid ecranul filtrat exact pe ce numără: fișele fără PIF de peste 30 de zile (`vechime=30`), bonurile de mișcare neconfirmate (`neconfirmate=1`), persoanele fără confirmarea primirii, puse deasupra fișei de folosință (`neconfirmate=1`), predările la plecare deschise (`deschise=1`, cu comutatorul „Numai deschise”), garanțiile care expiră în 90 de zile (`zile=90`) și contractele bunurilor terților care expiră (`expira=1`). Pe telefon, căutarea etichetei deteriorate are și „Caută în tot inventarul” (online, cel puțin 2 caractere; `fa.usp_AssetCount_ScanSearch`, `/asset-counts/{id}/scan-search`): prefixul etichetei, al denumirii (fără diacritice, `fa.AssetCountLine.NameSearch`, migrarea `2026.12.251`) sau al seriei mijlocului fix, pentru toate felurile de linii și toate locațiile, cel mult 20, cu locația așteptată; „Găsit aici, etichetă de reînnoit” face scanarea cu marcaj în locația deschisă (bunul apare găsit în alt loc). Seria la obiectele de inventar și coada etichetelor lor rămân deschise (planul, 5.1): pozițiile nu au serie, iar etichetele se tipăresc numai pentru mijloacele fixe.

*Precizare 5.1 (13.12.2026, sesiunea 7, E19a):* sumele tabloului de bord (valoarea brută și netă, amortizarea lunii, investițiile în curs, obiectele în folosință, valorile pe grupe și pe luni) circulă ca text cu două zecimale (`FaAmounts.Money`, UI-05); gradul de uzură rămâne procent numeric. Ecranul afișează textul fără calcule; graficul și barele pe grupe îl transformă în număr numai pentru desen.

*Precizare 5.1 (13.12.2026, sesiunea 7, E19b):* inventarul, liniile (cu componentele), diferențele și rezultatul pe conturi pleacă spre ecran cu sumele ca text cu două zecimale și cantitățile ca text fără zerourile de la coadă (`AssetCountDto`, `AssetCountLineDto`, `AssetCountDifferenceDto`, `AssetCountResultRowDto`). Valoarea de inventar, deprecierea, generarea documentelor și listele tipărite lucrează pe tipurile interne cu `decimal` (`AssetCountData`, `AssetCountLineData`, `AssetCountDifferenceData`); `AssetCountAccountRowDto` din Contracts rămâne cu `decimal` pentru Finanțe. Valoarea lipsurilor din rezumatul diferențelor se adună exact din texte (în bani), nu cu `number`. Cererile de rezolvare (suma imputată, valoarea justă) și scanările rămân deocamdată cu numere.

*Precizare 5.1 (13.12.2026, sesiunea 6, E10):* cu „Include bunurile terților”, fișa pe persoană sau pe locație (m6-03, ecran și PDF) are și mișcările bunurilor terților din perioada fișei: primirea (data primirii) și restituirea proprietarului (data restituirii), cu proprietarul și valoarea declarată; înregistrările anulate nu apar. Persoana și locul sunt cele curente ale bunului (mutarea între persoane nu are istoric). Formularul formatului de etichetă (Configurare › Nomenclatoare › Mijloace fixe › Etichete) are „Previzualizare”: o etichetă de probă (MF 000001, denumirea și locul de exemplu, firma curentă, PIF azi) cu simbologia, dimensiunile și câmpurile din formular, și nesalvate (`/label-formats/preview`, dreptul `FixedAssets.Nomenclature.Manage`, fără jurnalul tipăririlor). DataMatrix cu mai multe câmpuri rămâne deschis (planul, 5.1).

*Precizare 5.4 (13.12.2026, DUKIntegrator):* fișierul D406 active trece D406Validator J2.2.18. Secțiunile fără date ale declarației anuale (`GeneralLedgerEntries`, `SalesInvoices`, `PurchaseInvoices`, `Payments`, `MovementOfGoods`) se scriu goale, fiindcă validatorul refuză numărul de înregistrări în ele; `SupplierID` din `AssetSupplier` e „00” + CUI-ul fără „RO” pentru furnizorul din România, „01” + țara + cod pentru UE și „02” + țara + cod în rest (`SaftAssetSupplierDto.IsEu` din `core.Country`); furnizorul fără cod valid nu se scrie (elementul e opțional).

*Precizare 5.4 (13.12.2026):* codurile tranzacțiilor D406 active: modernizarea trece pe 130 („Alte tranzacții”; nomenclatorul nu are cod de modernizare, iar valorile din afara lui duc la respingere; varianta defensivă, aleasă de responsabilul proiectului); gruparea și divizarea fișelor (`COMPOSE`, `MERGE_OUT`, `MERGE_IN`, `SPLIT_OUT`, `SPLIT_IN`) pe 40 („Transfer intern”), fiindcă valoarea trece între fișe fără să iasă din registru, și se numără la transferurile fișei; predarea în OB rămâne pe 130. Validarea fișierului cu DUKIntegrator și spațiul de nume (`d406` față de `d406t` din schema publicată) rămân verificare externă (planul, 5.4).
