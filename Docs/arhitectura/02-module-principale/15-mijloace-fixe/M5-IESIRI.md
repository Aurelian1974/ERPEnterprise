# ERP · 02.15 Mijloace fixe și obiecte de inventar · M5 Ieșiri: vânzare, casare, lipsă, donație, aport, transfer în grup, trecere în obiecte de inventar

27 noiembrie 2026 · Aurelian · **✓ Aprobat autonom (27.11.2026)** (lucru autonom cerut de Aurelian; deciziile 1–10 adoptate pe recomandare). A cincea din cele 7 părți ale modulului 02.15.

Schema `fa`, prefix `Erp.FixedAssets`, erorile M5 în plaja `65600–65749`. Această parte acoperă **scoaterea bunurilor din evidență**: vânzarea (pornită din Vânzări cu factura `FV-MF`), casarea cu valorificarea materialelor recuperate, lipsa la inventar (imputată sau nu), donația și sponsorizarea, aportul la capitalul altei societăți, transferul către altă firmă a grupului și trecerea în obiecte de inventar. Documente părinte: [M1](M1-CONFIGURARE.md) §3.2 (tranzacțiile `IMF-*`), §3.3 (grupul `DISPOSE`), §3.9 (modelele de contare); [M2](M2-REGISTRU-INTRARI.md) (fișa, componentele, jurnalul valorilor); [M3](M3-AMORTIZARE.md) (amortizarea lunii ieșirii); [Vânzări V1 și V5](../03-vanzari/V5-FACTURARE.md) (factura); [Stocuri S2](../05-stocuri/README.md) (intrarea materialelor recuperate). Reguli de cod: [Bune practici](../../bune-practici/BUNE_PRACTICI.md).

**Ce trebuie știut înainte de citire (context autonom):**

- Produs ERP on-premise, SQL Server case sensitive (`SQL-21`), .NET 10 + MediatR, Dapper și proceduri stocate, **fără ORM**, fără componente plătite. O bază de date pentru un grup de firme: transferul în grup se face în aceeași bază, între firme diferite.
- Ieșirea e un document `IMF` (`fa.AssetDisposal`) cu tranzacție (Nucleu §3.6). Validarea scrie rândul `DISPOSAL` în jurnalul valorilor pe fiecare regim (M2), trece fișa în starea 8 „Ieșită” și publică `MijlocFixIesit` v1 cu blocul `Accounting` (C2).
- **Amortizarea lunii ieșirii se calculează integral** (convenția livrată, M1 §3.6 `StopConvention = 1`): dacă `AML` pentru luna ieșirii nu e încă validat, ieșirea calculează și scrie ea cota lunii pentru fișă (linie `DEPRECIATION` cu sursa ieșirea), iar documentul lunar o exclude. Așa valoarea netă la ieșire e corectă oricând se validează documentele.
- **Vânzarea pornește din Vânzări**, nu de aici: factura `FV-MF` are pe linie fișa (`AssetId`), venitul pe cheia `AssetSaleIncome` (`7583`), iar la validarea facturii Vânzările apelează `IAssetDisposalPort` în aceeași tranzacție SQL, care generează ieșirea `IMF-VZ`. Factura nu există fără ieșire (concordanța `ASSET_SALES` din C3 e mereu 0).
- **Ce NU face M5:** nu facturează (V5), nu face intrarea în stoc a materialelor recuperate (S2, la cererea M5), nu face inventarierea (M7, care generează lipsa), nu ține obiectele de inventar în folosință (M6).

## 1. Scop și perimetru

| Zonă | Ce face M5 | Ce NU face (și cine face) |
| --- | --- | --- |
| Vânzare | Verifică fișa la emiterea facturii, generează ieșirea la validare, calculează câștigul sau pierderea | Factura, TVA-ul, încasarea (V5, F2) |
| Casare | Procesul-verbal de casare cu comisia, valoarea rămasă pe cheltuială, materialele recuperate trimise la stoc | Intrarea și vânzarea deșeurilor (S2, V5) |
| Lipsă | Ieșirea din inventariere, cu imputarea către persoana răspunzătoare (debit `4282`) sau pe cheltuială | Lista de inventar și diferențele (M7); reținerea pe salariu (02.11) |
| Donație, aport | Ieșirea cu valoarea, beneficiarul și contractul; aportul cu titlurile primite | TVA-ul de colectat (A5/C4 pe baza evenimentului), limita sponsorizării (C4, D101) |
| Transfer în grup | Factura `FV-MF` către firma din grup și ciorna de intrare `MFI-GRP` în firma primitoare, cu datele tehnice și atașamentele | Validarea intrării la primitor (M2) |
| Trecere în OB | Ieșirea din mijloace fixe și deschiderea evidenței în folosință (M6) | Evidența ulterioară (M6) |
| Componente | Ieșirea unei componente (înlocuire), cu părintele rămas | — |

## 2. Model de domeniu

```
 fa.AssetDisposal (IMF) ─── fa.AssetDisposalLine × N     (fișă: valorile pe regim la ieșire, venitul, cheltuiala, rezerva)
                        ├── fa.AssetDisposalRecovery × N (materiale recuperate la casare: articol, cantitate, valoare → S2)
                        └── fa.AssetDisposalCharge × 0..N (imputare la lipsă: persoana, suma, TVA)
 la validare → fa.AssetLedger (DEPRECIATION a lunii, DISPOSAL) · fa.Asset.Status = 8 · MijlocFixIesit (Accounting)
```

Reguli de business:

1. **Doar fișele în stările 1–4 pot ieși** (`65601`): cele în conservare ies cu valoarea rămasă (conservarea se închide automat la ieșire); cele „în curs de PIF” ies fără amortizare. O fișă ieșită nu mai poate fi modificată, doar consultată, iar numărul de inventar nu se refolosește.
2. **Părintele iese cu componentele** (`65110`, M2): ieșirea părintelui adaugă automat liniile componentelor active, cu același motiv. O componentă poate ieși singură (înlocuire).
3. **Ieșirea folosește valorile la data ieșirii, pe fiecare regim**: valoarea brută, amortizarea cumulată (inclusiv luna ieșirii), deprecierea, rezerva din reevaluare. Rezerva rămasă se transferă integral în `1175` la ieșire.
4. **Ieșirea parțială nu există.** O parte dintr-un bun iese după descompunere (M4), apoi ieșirea fișei rezultate.
5. **Data ieșirii nu poate fi într-o lună închisă** (C3) și nici înaintea ultimei operații validate pe fișă (`65602`).
6. **Stornarea** ieșirii e posibilă doar cât luna e deschisă și nu există amortizare validată după ea (`65690`); la vânzare, stornarea se face doar prin stornarea facturii în Vânzări (V6), care stornează ieșirea prin același port.

## 3. Entități și documente

### 3.1 Documentul de ieșire (`fa.AssetDisposal`)

**Antet**: tranzacția (`IMF-VZ`, `IMF-CAS`, `IMF-LIP`, `IMF-DON`, `IMF-APT`, `IMF-GRP`, `IMF-OB`), numărul (`IMF 000031`), data, motivul, comisia (pentru casare și trecerea în OB: membri cu rolul „Membru comisie”, aprobare de la Șeful administrativ), partenerul (cumpărător, beneficiarul donației, societatea la care se face aportul, firma din grup), documentul sursă (factura, lista de inventar, contractul), atașamentele.

**Linia**: fișa, valorile la ieșire pe regim (citite din jurnal, nu editate), suma venitului (din factură sau valoarea de aport) și rezultatul (câștig sau pierdere, calculat), cota de amortizare a lunii ieșirii scrisă de document, rezerva transferată.

### 3.2 Vânzarea (`IMF-VZ`, din factura `FV-MF`)

1. Operatorul de facturare (sau contabilul) emite în Vânzări o factură cu tranzacția `FV-MF`. Pe linie alege fișa (căutare după număr de inventar, doar fișele firmei în stările 1–4 și neincluse în altă factură în ciornă, grupul `DISPOSE`). Articolul liniei e articolul tehnic `MF-VANZARE` (nestocabil), cu denumirea fișei; prețul e introdus.
2. Panoul fișei din factură (prin `IAssetDisposalPort.PreviewAsync`) arată valoarea netă contabilă estimată la data facturii și rezultatul estimat; TVA-ul se calculează normal de V5 (inclusiv taxarea inversă pentru bunurile din art. 331, de exemplu deșeurile și unele echipamente, după codul din nomenclator).
3. La validarea facturii, Vânzările apelează `IAssetDisposalPort.DisposeAsync` în aceeași tranzacție SQL; M5 creează și validează `IMF-VZ` cu legătura pe linie (`DISPOSE`). Dacă fișa nu mai poate ieși (de exemplu a fost casată între timp), validarea facturii eșuează cu eroarea M5 și nu se consumă număr fiscal.
4. Nota: factura contează `4111` = `7583` + `4427` (cheia `AssetSaleIncome`); ieșirea contează `28xx` = `21x` (amortizarea), `6583` = `21x` (valoarea netă), `29xx` = `21x` (deprecierea, dacă există), `105` = `1175` (rezerva rămasă).

### 3.3 Casarea (`IMF-CAS`)

Pe baza propunerii de casare (din inventariere, M7, sau manuală) și a deciziei administratorului. Procesul-verbal de scoatere din funcțiune (formularul 14-2-3/aA, OMFP 2634) se tipărește din document, cu comisia, starea bunului și materialele recuperate. Valoarea rămasă merge pe `6583`.

**Materialele recuperate** (`fa.AssetDisposalRecovery`): articol (de exemplu `FIER-VECHI`), cantitate, valoarea estimată (prețul de valorificare). La validare, M5 cere Stocurilor o intrare cu tranzacția S2 nouă `NIR-REC` „Intrare din recuperări”, prin `IRecoveredMaterialIntakePort` (portul S2), în gestiunea aleasă: `3028` (sau contul articolului) = `7588`. Materialele se vând apoi prin facturare normală (V5).

### 3.4 Lipsa la inventar (`IMF-LIP`)

Generată din lista de inventar validată (M7, grupul `COUNT_DIFF`, liniile cu minus). Contabilul completează pentru fiecare linie:

- **Imputată**: persoana (angajat sau terț), valoarea imputată (implicit valoarea de înlocuire din lista de inventar, cel puțin valoarea netă), scadența, actul de imputare. Nota: ieșirea ca la casare (`6583` = `21x`), plus `4282` = `7581` pentru angajat sau `461` = `7581` pentru terț (cheile noi `ChargeReceivableEmployee`, `ChargeReceivableThirdParty`, `ChargeIncome`), **fără TVA colectat** (propunere M5.6, de confirmat: normele Codului fiscal, pct. 7 alin. (5) la art. 270 și pct. 79 alin. (10) la art. 305, spun că bunurile constatate lipsă nu sunt livrări, iar sumele imputate nu sunt contravaloarea unor operațiuni în sfera TVA; pentru bunul de capital se ajustează TVA-ul dedus, art. 305 alin. (4) lit. d). Varianta inițială „`4282` = `7581` + `4427`, livrare taxabilă” contrazice acest text. Reținerea pe statul de plată o face 02.11 (viitor) din evenimentul `ImputareInregistrata`.
  *Precizare 5.1 (13.12.2026):* valoarea de înlocuire din lista de inventar este suma pe care comisia o scrie la rezolvarea lipsei din inventariere (M7.3) și care trece pe `IMF-LIP` generată din inventar. Lipsa creată manual din ecranul „Ieșiri” nu are o listă de inventar: suma o scrie utilizatorul, cel puțin valoarea netă (`65631`).
- **Neimputabilă**: ieșirea pe cheltuială, cu marcarea fiscală „nedeductibilă” (lipsă neimputabilă neacoperită de asigurare) pentru D101 și semnalul de ajustare a TVA-ului dedus pentru bunurile de capital (eveniment către C4, care propune ajustarea în decontul de TVA).

### 3.5 Donația și aportul (`IMF-DON`, `IMF-APT`)

- **Donație sau sponsorizare**: beneficiarul, contractul, valoarea; ieșirea pe `6582` (cheia nouă `DonationExpense`) în loc de `6583`. Evenimentul marchează suma pentru calculul limitei de sponsorizare (C4, D101) și semnalul de TVA (livrare fără plată: colectare, cu excepțiile din Codul fiscal) către C4.
- **Aport la capitalul altei societăți**: societatea, valoarea de aport din raportul de evaluare, titlurile primite (`261` / `263` / `265`, cheia nouă `ContributedInvestment`). Ieșirea: `28xx` = `21x`, titlurile la valoarea de aport, diferența față de valoarea netă pe venit sau cheltuială (cheile `AssetContributionGain` / `AssetContributionLoss`, cu modelul livrat după OMFP 1802).

### 3.6 Transferul în grup (`IMF-GRP`)

Firmele din aceeași bază sunt entități juridice diferite, deci transferul e o vânzare: `IMF-GRP` se creează din factura `FV-MF` emisă către partenerul care e o firmă a grupului (`core.Partner.GroupCompanyId`). La validare, M5 creează în firma primitoare o **ciornă de intrare `MFI-GRP`** (M2) cu: denumirea, grupa și clasa propuse (după codul grupei, dacă există și acolo), valoarea de intrare = prețul facturii, seria, anul de fabricație, garanția, datele tehnice, atașamentele copiate (prin referință la același fișier), legătura spre fișa vânzătorului. Primitorul o verifică și o validează (cu PIF). Dacă primitorul folosește aceeași politică, durata propusă e durata rămasă la vânzător (opțiune pe document).

### 3.7 Trecerea în obiecte de inventar (`IMF-OB`)

Pentru bunurile care nu mai îndeplinesc condițiile de mijloc fix (de exemplu fișe vechi cu valoare de intrare sub pragul curent, amortizate complet, pe care firma decide să le țină ca obiecte de inventar). Doar fișele amortizate complet pe ambele regimuri sau cu decizie motivată (`65640`). Ieșirea din mijloace fixe (`28xx` = `21x`) și deschiderea evidenței în folosință în M6 (`ObiectInventarDatInFolosinta`, extrabilanțier `8035`, cu persoana și locul de pe fișă).

*Precizare 5.1 (12.12.2026):* valoarea netă nu trece pe `6583` (bunul nu iese din entitate): `303` = `21x`, apoi `603` = `303` sau, când motivul ales pe document e corecția unei erori din exercițiile anterioare, `1174` = `303` (răspunsul 2 al expertului contabil, detaliat în [M6](M6-OBIECTE-FOLOSINTA.md), secțiunea răspunsurilor).

## 4. Fluxuri principale

### 4.1 Vânzarea autoturismului Dacia Logan

1. Pe 10.12.2026, Elena Dima emite `FV EXD 10302` (`FV-MF`) către Auto Second SRL: linia „Autoturism Dacia Logan CJ-08-EXD” legată de MF 000203, 18.000,00 lei + TVA 21 % 3.780,00 = 21.780,00 lei.
2. Panoul arată: brut 52.000,00, amortizat la 30.11 47.666,67, cota din decembrie 866,67, valoare netă la ieșire 3.466,66, câștig estimat 14.533,34.
3. La validare se creează `IMF 000031` (`IMF-VZ`). Note: `4111` = `7583` 18.000,00 + `4427` 3.780,00 (factura); `2813` = `2133` 48.533,34; `6583` = `2133` 3.466,66 (ieșirea).
4. Fiscal: valoarea fiscală rămasă e 0 (amortizat complet pe `TAX`); D101 primește venitul și cheltuiala cu valoarea fiscală rămasă (0, deductibilă).
5. Documentul lunar `AML 2026-12` nu mai include MF 000203 (cota lunii a scris-o ieșirea).

### 4.2 Casarea stivuitorului Balkancar

MF 000118 (stivuitor diesel Balkancar, 2009), 64.300,00 lei, amortizat complet. Comisia (Adrian Barbu, Gheorghe Ilie, Mihai Stan) propune casarea pe 15.12.2026, aprobată de administrator. `IMF 000032` (`IMF-CAS`):

- valoarea rămasă 0,00 (fără `6583`); nota `2813` = `2131` 64.300,00;
- recuperări: 1.700 kg fier vechi × 0,50 lei = 850,00 lei, intrare în gestiunea `DEP-CJ` prin `NIR-REC 000004`: `3028` = `7588` 850,00;
- procesul-verbal de scoatere din funcțiune tipărit și semnat, atașat.

### 4.3 Lipsa videoproiectorului

La inventarul din 31.12.2026 (M7, `INV 000012`), MF 000402 Videoproiector Epson EB-L630U (brut 7.200,00, amortizat 5.400,00, net 1.800,00), în responsabilitatea lui Mihnea Pavel, lipsește. `IMF 000034` (`IMF-LIP`) generată din inventar: imputat lui Mihnea Pavel la valoarea de înlocuire 2.100,00, fără TVA (precizarea M5.6). Note: `2814` = `214` 5.400,00; `6583` = `214` 1.800,00; `4282` = `7581` 2.100,00; ajustarea TVA dedus pentru videoproiector o propune C4 (fracțiunea rămasă din perioada de ajustare). Evenimentul `ImputareInregistrata` ajunge la lista de lichidare a angajatului (M6 §4.4).

### 4.4 Laptop transferat la Exemplu Producție

MF 000433 (laptop, 5.890,00, amortizat 163,61 după decembrie) se vinde la Exemplu Producție SRL (firmă a grupului) pe 05.01.2027 cu `FV EXD 10351` (`FV-MF`), la valoarea netă 5.726,39 + TVA. Se creează `IMF 000035` (`IMF-GRP`) fără rezultat, iar în Exemplu Producție apare ciorna `MFI-GRP` cu laptopul, seria 7XK2Q94, garanția până la 10.11.2029 și durata rămasă propusă 35 de luni.

### 4.5 Cazuri limită

| Caz | Comportament |
| --- | --- |
| Factura `FV-MF` cu o fișă deja ieșită | Validarea facturii eșuează (`65601`), fără număr fiscal consumat |
| Două facturi în ciornă pe aceeași fișă | A doua nu poate alege fișa (grupul `DISPOSE` o arată ca rezervată); `65603` la validare |
| Vânzarea unei fișe cu rezervă din reevaluare | Rezerva rămasă se transferă în `1175` în aceeași notă |
| Ieșirea părintelui cu două componente active | Liniile componentelor se adaugă automat; documentul nu se poate valida fără ele (`65110`) |
| Casare fără materiale recuperate | Permisă; secțiunea de recuperări goală |
| Lipsă găsită ulterior (bunul reapare) | Intrare `MFI-PLS` (M2) la valoarea justă, nu stornarea lipsei dintr-o lună închisă |
| Stornarea facturii `FV-MF` în luna următoare, cu luna ieșirii închisă | Stornarea facturii în V6 reface fișa printr-o intrare de corecție în luna deschisă (`MFI-ADJ` cu valorile de la ieșire), cu avertisment |
| Ieșire din conservare | Conservarea se închide automat la data ieșirii |

*Precizare 5.1 (13.12.2026), stornarea `FV-MF` cu luna ieșirii închisă:* intrarea de corecție este chiar stornarea `IMF-VZ` / `IMF-GRP`, fără un document `MFI-ADJ` separat (tranzacția `MFI-ADJ` rămâne ajustarea de preț NIR → factură, M2 3.4). Când luna ieșirii e închisă sau amortizarea lunii ei s-a validat după ieșire, rândurile `DISPOSAL` se inversează cu data lunii stornării, iar cota lunii ieșirii rămâne: fișa revine cu valoarea brută și amortizarea de la ieșire, nota de stornare nu mai conține `6811 = 28xx`, iar lunile dintre ieșire și stornare le recuperează amortizarea lunii stornării (`CATCH_UP`). Nota de credit întoarce avertismentul în răspunsul validării. Stornarea în aceeași lună cu ieșirea rămâne cea obișnuită (`65406` dacă se cere refacerea în luna ieșirii). Celelalte ieșiri (casarea, donația, lipsa) păstrează `65690`.

*Precizare D4 (13.12.2026; decizia responsabilului proiectului, plan 5.3, punctul 4), creditarea `FV-MF`:* numai stornarea integrală reface fișa (ca până acum). Stornarea parțială a liniei fișei e refuzată în Vânzări (`SALES_CREDIT_ASSET_PARTIAL`), la fel reducerea pe valoare pe factură (`SALES_CREDIT_ASSET_VALUE`): reducerea de preț se face cu nota de credit pentru diferența de preț pe linia fișei. Linia notei păstrează fișa, se contează pe `7583` cu minus (cheia `AssetSaleIncome`, centrul de cost al fișei), nu pe `709`, iar la validarea notei, în aceeași tranzacție, portul `IAssetDisposalPort.AdjustSaleIncomeAsync` ajustează venitul ieșirii `IMF-VZ` (`fa.AssetDisposalIncomeAdjustment`, migrarea `2026.12.258`, un rând pe linia notei, suma în lei). Fișa rămâne ieșită și ieșirea validată; registrul ieșirilor, rezultatul din cedări și suma tranzacției de vânzare din D406 active (până la sfârșitul perioadei) iau venitul ajustat. Refuzat cu `65660` `FA_SALE_CREDIT_INVALID`: factura fără vânzare validată, transferul în grup (intrarea primitorului are prețul facturii; se stornează integral și se emite altă factură), venitul care ar deveni negativ. Stornarea integrală a unei facturi `FV-MF` după o diferență de preț nu e încă posibilă (Vânzările refuză stornarea integrală a unei facturi deja creditate): punct în plan, 5.1.

*Precizare D3 (13.12.2026; decizia responsabilului proiectului, plan 5.3, punctul 3), emiterea `FV-MF` de Contabil MF:* dreptul îngust `Sales.Invoice.AssetSale` (rolul Contabil mijloace fixe, cu `Sales.Invoice.AssetLine` și `Core.Partner.View` pentru client) emite numai factura `FV-MF`, fără drepturile facturilor Vânzărilor (`Sales.Invoice.View/Edit/Validate`). Cum o comandă cere o singură permisiune, Vânzările au comenzi proprii pentru `FV-MF` (`SaveAssetSaleInvoice`, `ValidateAssetSaleInvoice`, `DeleteAssetSaleInvoice`, lista, fișa și PDF-ul, adresele `/api/sales/asset-sale-invoices`), care verifică tranzacția (comportamentul `Invoice.AssetSale`; alta: `SALES_INV_ASSET_SALE_ONLY`, 403; factura altei tranzacții: 404) și refolosesc salvarea, validarea și ștergerea facturii, cu aceleași reguli, aceeași numerotare fiscală, e-Factura și același audit. Ecranul: Mijloace fixe › Ieșiri › Facturi de vânzare MF (lista, factura nouă cu fișele, fișa cu validarea, ștergerea ciornei și PDF-ul). Trimiterea pe e-mail, nota de credit și încasarea rămân ale Vânzărilor.

## 5. Evenimente

| Eveniment | Direcție | Conținut | Consumatori |
| --- | --- | --- | --- |
| `MijlocFixIesit` v1 | Publicat | Tranzacția, fișele, valorile pe regim, rezultatul, `Accounting` (`DisposalGross`, `DisposalDepreciation`, `DisposalNetValue`, `DisposalImpairment`, `RevaluationSurplus`), marcajele fiscale (nedeductibil, ajustare TVA) | C2, C4 (D101, TVA), M3, M7, 02.13 |
| `ImputareInregistrata` v1 | Publicat | Persoana, suma, TVA-ul, documentul | F (creanța `4282`), 02.11 HR (reținerea, viitor), M6 (lichidarea) |
| `MaterialeRecuperateDeIntrat` v1 | Publicat (prin port, sincron) | Articole, cantități, valori, gestiune | S2 (`NIR-REC`) |
| `FacturaVanzareValidata` (linii `FV-MF`) | Consumat, sincron prin port | — | Generează `IMF-VZ` / `IMF-GRP` |
| `FacturaVanzareStornata` (linii `FV-MF`) | Consumat, sincron prin port | — | Stornează ieșirea |

## 6. Contracte publice (`Erp.FixedAssets.Contracts`, partea M5)

```csharp
public interface IAssetDisposalPort
{
    /// Apelat de Vânzări la editarea liniei FV-MF: valorile estimate la data facturii.
    Task<AssetDisposalPreviewDto> PreviewAsync(int companyId, long assetId, DateOnly invoiceDate, decimal salePrice, CancellationToken ct);
    /// Apelat de Vânzări în tranzacția SQL de validare a facturii; aruncă BusinessRuleException (65601, 65603...) dacă fișa nu poate ieși.
    Task<long> DisposeAsync(AssetSaleDisposalRequest request, IDbTransaction tx, CancellationToken ct);
    /// Apelat de Vânzări (V6) la stornarea facturii.
    Task ReverseAsync(long salesInvoiceId, IDbTransaction tx, CancellationToken ct);
}
public sealed record AssetDisposalPreviewDto(long AssetId, string InventoryNumber, decimal GrossBook, decimal AccumulatedBook,
    decimal ExitMonthDepreciation, decimal NetBook, decimal NetTax, decimal RevaluationReserve, decimal EstimatedGainLoss);
public sealed record AssetSaleDisposalRequest(int CompanyId, long SalesInvoiceId, DateOnly InvoiceDate, int PartnerId,
    IReadOnlyList<AssetSaleLine> Lines);
public sealed record AssetSaleLine(long SalesInvoiceLineId, long AssetId, decimal NetSaleAmount);
```

Portul S2 folosit de casare: `IRecoveredMaterialIntakePort.CreateAsync(RecoveredMaterialIntakeRequest, IDbTransaction, CancellationToken)` (definit în `Erp.Stocks.Contracts`, precizare la S2).

## 7. Schema SQL `fa` (partea M5)

| Tabel | Cheie primară | Chei unice / străine | Indecși |
| --- | --- | --- | --- |
| `fa.AssetDisposal` | `Id bigint` | UX `(CompanyId, NumberKey)`; FK `TransactionTypeId`, `PartnerId NULL`, `SourceDocumentId NULL` | `(CompanyId, DocumentDate)` |
| `fa.AssetDisposalLine` | `Id bigint` | FK `AssetDisposalId`, `AssetId`; UX `(AssetId) WHERE Status = 3` (o fișă iese o singură dată) | — |
| `fa.AssetDisposalLineBook` | `Id bigint` | FK `AssetDisposalLineId`, `BookCode`; valorile pe regim | — |
| `fa.AssetDisposalRecovery` | `Id bigint` | FK `AssetDisposalId`, `ItemId`, `StockIssueId NULL` (NIR-ul creat) | — |
| `fa.AssetDisposalCharge` | `Id bigint` | FK `AssetDisposalLineId`, `EmployeeId NULL`, `PartnerId NULL` | — |

Procedurile: `fa.usp_AssetDisposal_Validate` (în tranzacția apelantului când vine din Vânzări; `SET XACT_ABORT ON`, verificarea stării cu `UPDLOCK` pe fișă), `fa.usp_AssetDisposal_Reverse`.

**Erorile M5** (`65600–65749`):

| Cod | Nume | HTTP | Când |
| --- | --- | --- | --- |
| 65601 | `FA_ASSET_CANNOT_EXIT` | 409 | Fișa nu e în stările 1–4 (deja ieșită, compusă, anulată) |
| 65602 | `FA_EXIT_BEFORE_LAST_OPERATION` | 409 | Data ieșirii e înaintea ultimei operații validate sau într-o lună închisă |
| 65603 | `FA_ASSET_RESERVED_BY_INVOICE` | 409 | Fișa e pe altă factură `FV-MF` în ciornă sau validată |
| 65610 | `FA_SALE_ONLY_FROM_SALES` | 400 | Încercare de `IMF-VZ` manual (vânzarea pornește doar din factură) |
| 65620 | `FA_COMMITTEE_REQUIRED` | 400 | Casare sau trecere în OB fără comisie și aprobare |
| 65630 | `FA_CHARGE_PERSON_REQUIRED` | 400 | Lipsă imputată fără persoană sau sumă; la validare, fișă lipsă fără tratament |
| 65631 | `FA_CHARGE_BELOW_NET` | 400 | Suma imputată sub valoarea netă a fișei cu componentele ei (adăugat la M5.6) |
| 65640 | `FA_TO_OB_NOT_ALLOWED` | 409 | Trecere în OB a unei fișe neamortizate complet, fără decizie motivată |
| 65650 | `FA_GROUP_PARTNER_NOT_COMPANY` | 400 | `IMF-GRP` către un partener care nu e firmă a grupului |
| 65651 | `FA_GROUP_TARGET_NOT_READY` | 409 | Firma primitoare a transferului e inactivă sau nu are tranzacția `MFI-GRP`, modul de obținere ori grupe active (adăugat la M5.4) |
| 65660 | `FA_SALE_CREDIT_INVALID` | 409 | Diferența de preț pe o factură fără vânzare validată, pe un transfer în grup sau cu venitul devenit negativ (Precizare D4) |
| 65690 | `FA_EXIT_REVERSE_BLOCKED` | 409 | Stornare în lună închisă sau după amortizare validată |

**Precizări M5.1 (11.12.2026):** eroarea nouă `65604` `FA_ASSET_ON_OTHER_DISPOSAL` (409, fișa e pe altă ieșire în ciornă); comisia e în `fa.AssetDisposalMember` (angajații firmei, un președinte), iar aprobarea e o acțiune separată pe ciornă (`ApprovedAt`, `ApprovedBy`), anulată de orice salvare; unicitatea ieșirii e pe linia validată (`IsPosted`), nu pe starea documentului. Cota lunii ieșirii cuprinde și lunile planului rămase neînregistrate înainte de ea; fișele ieșite se scot din ciornele `AML`, iar un `AML` validat nu se mai stornează dacă o fișă a lui a ieșit după el (`65253`). Nota folosește componenta `AssetDisposal` cu operația (`EXIT_DEPRECIATION`, `DISPOSAL_DEPRECIATION`, `DISPOSAL_IMPAIRMENT`, `DISPOSAL_NET`, `DISPOSAL_RESERVE`).

**Precizări M5.2 (11.12.2026):** portul e `IRecoveredMaterialIntakePort.CreateAsync(RecoveredMaterialIntakeRequest, CancellationToken)` și `ReverseAsync(companyId, stockDocumentId, reversalDate, CancellationToken)`, în `Erp.Inventory.Contracts` (proiectul real al Stocurilor), fără `IDbTransaction`: rulează în tranzacția sesiunii comune. Intrarea e documentul de stoc `RC` (mișcarea `RECOVERY_IN`), validat odată cu casarea; materialele țin varianta articolului (`ItemVariantId`), nu articolul, iar gestiunea și intrarea creată stau pe document (`RecoveryWarehouseId`, `RecoveryStockDocumentId`), fără cheie străină între module. Stornarea casării stornează intrarea întâi și e refuzată dacă materialele au ieșit din gestiune (`INV_RECOVERY_ALREADY_ISSUED`, 409); fără Stocuri materialele nu se pot valida (`FA_RECOVERY_NEEDS_STOCK`, 400). Starea bunului se scrie în constatările comisiei (motivul și observațiile documentului). *Precizare 5.1 (12.12.2026):* fiecare fișă a casării și a trecerii în obiecte de inventar are și starea ei (`fa.AssetDisposalLine.ConditionNote`, cel mult 500 de caractere, migrarea `2026.12.237`), tipărită în constatările procesului-verbal, sub motiv și observații. Mișcarea `RECOVERY_IN` poartă centrul de cost al primului bun casat care are unul, pentru că venitul `7588` (clasa 7) cere centrul de cost; fără el nota ajunge în coada „De contat” (motivul 3), ca orice notă cu dimensiune lipsă.

*Precizare D2 (13.12.2026; decizia responsabilului proiectului, plan 5.3, punctul 2), casarea antedatată:* dreptul `Inv.Movement.Backdate` rămâne la gestionar. Când data casării (sau a scoaterii din folosință a obiectelor de inventar cu materiale recuperate) e în afara limitei de antedatare a utilizatorului care validează (`BackdatingDays` din setările Stocurilor, fără dreptul de antedatare), portul creează intrarea `RC` ca ciornă în așteptare, la data documentului, cu centrul de cost, fără număr și fără mișcări; casarea se validează, iar documentul arată „așteaptă validarea gestionarului”. Gestionarul o validează din Stocuri › Încărcări și descărcări (dreptul `Inv.LoadUnload.Validate` și, pentru dată, cel de antedatare): materialele intră în stoc la data casării, iar `IRecoveredMaterialConfirmationPort` (în `Erp.Inventory.Contracts`, implementat de Mijloace fixe, `fa.usp_Recovery_Confirm`) trece numărul `NIR-REC` pe casare, în aceeași tranzacție. Ciorna nu se modifică, nu se anulează și nu se stornează din Stocuri; stornarea casării o anulează cât e ciornă. În limită, intrarea se validează imediat, ca înainte.

**Precizări M5.3 (11.12.2026):** portul `IAssetDisposalPort` (în `Erp.FixedAssets.Contracts`) are, pe lângă `PreviewAsync`, `DisposeAsync` și `ReverseAsync`, și `SearchAsync`, `GetAsync` și `ReserveAsync`, folosite de factură la alegerea și rezervarea fișei; ca la M5.2, fără parametrul `IDbTransaction`: rulează în tranzacția sesiunii comune. Rezervarea fișei de o factură în ciornă e în `fa.AssetSaleReservation` (migrarea `2026.12.216`, o fișă pe cel mult o factură); orice altă ieșire sau altă factură primește `65603`, iar ștergerea ciornei o eliberează. `IMF-VZ` se creează după ce factura e validată, în aceeași tranzacție (legătura `DISPOSE` cere linia facturii validată): un eșec anulează și validarea, deci numărul fiscal nu se consumă. Linia facturii are `AssetId` și `AssetInventoryNumber` (migrarea `2026.12.217`, o fișă o dată pe factură); articolul tehnic `MF-VANZARE` e în seed-ul Nucleului (`51_TechnicalItems`, nestocabil, cota standard). Nota facturii folosește componenta nouă `AssetSale` (cheia `AssetSaleIncome`, rolul livrat `7583`, centrul de cost al fișei la data facturii), inclusă în baza registrului de TVA. Concordanța `ASSET_SALES` e interogarea Vânzărilor peste legăturile `DISPOSE` (linii de factură validate fără ieșire). Fără licența Mijloacelor fixe căutarea întoarce lista goală, iar restul operațiilor sunt refuzate (`FA_MODULE_INACTIVE`).

*Precizare 5.1 (13.12.2026, sesiunea 6, E14):* panoul fișei din `FV-MF` arată valoarea rămasă și rezultatul estimat și cu discountul liniei, înainte de salvare: interogarea `GET /api/sales/invoices/assets/{assetId}/preview` primește opțional `discountPct` (cel puțin 0 și sub 100), iar serverul calculează prețul net cu aceeași funcție ca salvarea liniei (`AssetSaleInvoicing.NetPrice`, rotunjirea valorii liniei). Mesajul „calculat la salvare” a dispărut.

**Precizări M5.4 (11.12.2026):** `IMF-GRP` se alege la validarea facturii `FV-MF` după partener: cu `core.Partner.IntraGroupCompanyId` ieșirea e transfer în grup, altfel vânzare; tranzacția `IMF-GRP` consumă ca `IMF-VZ` liniile facturii (grupul `DISPOSE`), iar contarea e cea a vânzării (rezultatul e zero când prețul e valoarea netă, ca în exemplul 4.4). `65650` apare când partenerul de grup este chiar firma vânzătoare (o ieșire `IMF-GRP` manuală e refuzată cu `65610`), iar `65651` când firma primitoare nu e pregătită. Ciorna `MFI-GRP` se creează în aceeași tranzacție, cu linia sursă = linia ieșirii (legătura spre fișa vânzătorului), fără legătură de consum între firme; partenerul ei e partenerul firmei primitoare care indică firma vânzătoare, dacă există. Grupa propusă: același cod, altfel grupa cu aceeași clasă implicită, altfel prima grupă activă. Durata rămasă e propusă automat pe regimurile cu același profil de amortizare („aceeași politică”), nu printr-o opțiune pe document; primitorul o poate schimba pe ciornă. Datele tehnice se copiază după codul proprietății (și al opțiunii); atașamentele fișei (`FixedAssets.Asset`) se copiază ca rânduri noi cu același conținut, nu printr-o referință comună. La validare, `MFI-GRP` se contează cu contrapartida `231.PRL`, ca intrarea din factura de furnizor. Stornarea facturii anulează ciorna; dacă primitorul a validat intrarea, stornarea e refuzată (`FA_GROUP_INTAKE_VALIDATED`) până o stornează el. *Precizare 5.1 (13.12.2026):* ciorna `MFI-GRP` se completează pe loc, ca celelalte ciorne generate (`SaveAssetIntakeDetails`: denumirea, grupa, clasa, locul, responsabilul, centrul de cost, seria, observațiile și regimurile); până acum serverul o refuza, deși textul de mai sus spunea că primitorul schimbă durata. Opțiunea pe document din 3.6 e pe ciorna primitorului, nu pe factura `FV-MF`: la creare durata propusă rămâne cea de la vânzător pe regimurile cu același profil, iar primitorul alege în formular „Durata rămasă de la vânzător” sau „Durata întreagă a grupei” (`GET /intakes/{id}/group-transfer-lives`, `fa.usp_GroupTransfer_Lives`: pe linie și regim durata propusă de grupa lui și lunile rămase la vânzător), apoi salvează ciorna.

**Decizie (12.12.2026, responsabilul proiectului):** factura de furnizor a primitorului, venită din SPV pentru o `FV-MF` de transfer în grup, nu se preia separat din coada „Imobilizări de preluat”. La validarea ei, dacă furnizorul e firma vânzătoare din grup și factura corespunde unei `FV-MF` cu `IMF-GRP` (firma, seria și numărul), liniile de imobilizare se leagă automat de `MFI-GRP` și ies din coadă (pasul M5.8). Varianta respinsă: eliberarea manuală din coadă.

**Decizie (12.12.2026, responsabilul proiectului):** `MFI-GRP` păstrează varianta din 3.6: valoarea de intrare = prețul facturii `FV-MF`, fără amortizare preluată, cu durata rămasă de la vânzător; rândul din M2 §3 („Intrare în altă firmă a grupului”), care cerea valorile și amortizarea vânzătorului, a fost corectat.

**Precizări M5.8 (12.12.2026):** factura corespunde când furnizorul ei e partenerul `MFI-GRP` (firma vânzătoare) și numărul furnizorului e numărul `FV-MF` din `MFI-GRP`, comparate numai pe litere și cifre, fără majuscule. Legarea se face la validarea facturii (înaintea generării automate a intrărilor din factură) și la validarea `MFI-GRP`, dacă factura a venit înainte; liniile de imobilizare ale facturii se închid pe grupul lor de consum, cu motivul „Preluată prin transferul în grup …”. Anularea sau stornarea `MFI-GRP` de către primitor le readuce în coadă; anularea ciornei la stornarea `FV-MF` nu, pentru că se stornează și factura primitorului. O factură fără corespondență rămâne în coadă, ca orice factură. Cât `MFI-GRP` e în ciornă sau validată, linia ei din factură nu primește notă de credit și nu trece pe cheltuială (`50046`, R214, A5 §4.11); după anularea ciornei la stornarea `FV-MF`, nota pe factura primitorului trece.

*Precizare 5.1 (13.12.2026, sesiunea 6, E13):* intrarea `MFI-GRP` are secțiunea „Proveniența (transfer în grup)”: pe fiecare linie, fișa vânzătorului (numărul de inventar și denumirea), firma vânzătoare și ieșirea `IMF-GRP` (`fa.usp_GroupTransfer_Origin`, `GET /intakes/{id}/group-transfer-origin`). Fișa e în altă firmă, deci apare numai ca text, fără legătură. Coada „Imobilizări de preluat” și factura de furnizor validată din Achiziții (cu modulul Mijloace fixe licențiat și dreptul `FixedAssets.Asset.View`) arată liniile facturilor de grup legate de `MFI-GRP` (`GET /group-invoice-matches`, cu `invoiceId` la factură): linia, cantitatea, intrarea `MFI-GRP` (cu legătură), cantitatea închisă și, cu avertisment, partea preluată deja într-o intrare înaintea legării (de verificat să nu fie dublă). Jurnalul păstrează și el avertismentul.

**Precizări M5.5 (11.12.2026):** donația și aportul se creează manual, fără comisie și fără aprobare; partenerul și contractul (`ContractRef`, cel mult 100 de caractere) sunt obligatorii, marcajul de sponsorizare există numai la donație, iar contul titlurilor numai la aport (`261`, `262`, `263`, `265` sau un analitic al lor, ales pe document; implicit rolul `ContributedInvestment` pe `265`; din 12.12.2026, plan 5.1, contul se verifică și în planul de conturi al Finanțelor la data documentului, cu `IGlAccountValidator`: există, e activ și primește înregistrări). Datele lipsă dau `FA_DISPOSAL_DETAILS_REQUIRED` (400, regulă de handler, fără cod SQL). Valoarea de aport se trece pe fiecare fișă aleasă și acoperă și componentele ei: diferența față de valoarea netă BOOK a fișei cu componentele trece pe `768` (favorabilă, OMFP 1802 pct. 264 și funcțiunea conturilor 261–265) sau pe `668` (nefavorabilă; contul nu e numit de reglementări, ales de proiect, de confirmat). Titlurile se contează pe componenta `AssetContribution` (operațiile `CONTRIBUTION_NET`, `CONTRIBUTION_GAIN`, `CONTRIBUTION_LOSS`), cu contul ales ca override. `MijlocFixIesit` poartă `IsSponsorship` și `IsFreeSupply` (donația), citite de C4; TVA-ul și plafonul sponsorizării nu se calculează în FA. Regula pentru C4, textul oficial verificat la 12.12.2026 (ANAF, Codul fiscal cu normele, actualizat prin Legea 204/2026 și HG 602/2025): donația de bunuri e livrare asimilată celei cu plată dacă TVA-ul a fost dedus total sau parțial (art. 270 alin. (4) lit. b)), colectată prin autofactură (art. 319 alin. (8)); bunurile date prin sponsorizare sau mecenat nu sunt livrări cât timp totalul anului calendaristic rămâne în 3‰ din cifra de afaceri din deconturi (art. 270 alin. (8) lit. c), normele pct. 7 alin. (12) lit. b); fără sponsorizările în numerar și fără bunurile cu TVA nedeductibil), iar depășirea se colectează în decontul ultimei perioade fiscale a anului; baza pentru mijlocul fix = valoarea contabilă minus amortizarea contabilă, zero dacă e amortizat complet (art. 286 alin. (1) lit. c), normele pct. 18 alin. (3)); la donația colectată sau aflată în excepție nu se ajustează deducerea bunului de capital (art. 305 alin. (4) lit. d) pct. 1 și 3).


**Precizări M5.6 (11.12.2026):** `IMF-LIP` se creează manual din ecranul „Ieșiri” până la M7 (lista de inventar) și M6.6 (predarea la plecare), care vor completa sursa. Fiecare fișă aleasă are tratamentul ei (`fa.AssetDisposalCharge`, migrarea `2026.12.219`, legată de document și fișă, nu de linie): 1 imputată (exact o persoană: angajatul firmei sau un terț; suma fără TVA, pozitivă; scadența și actul de imputare, opționale), 2 neimputabilă, 3 acoperită de asigurare; componentele adăugate automat urmează fișa. Suma imputată se compară la validare cu valoarea netă BOOK a fișei cu componentele ei (`65631`). Nota adaugă componenta `AssetCharge` (`CHARGE_EMPLOYEE` „4282 = 7581”, cu analiticul angajatului când toate imputările documentului sunt către același angajat; `CHARGE_THIRD_PARTY` „461 = 7581”, cu partenerul; venitul cu centrul de cost), fără TVA (vezi 3.4). `MijlocFixIesit` marchează pe fiecare fișă `IsNonDeductible` (neimputabilă, Codul fiscal art. 25 alin. (4) lit. c) și `RequiresVatAdjustment` (imputată sau neimputabilă; la „acoperită de asigurare” nu se marchează nimic, iar C4 decide pe baza dovezilor, art. 305 alin. (4) lit. d) pct. 2). `ImputareInregistrata` v1 (fără notă; persoana, suma, scadența, actul) se publică la validare și, cu semn opus, la stornare.

*Precizare 5.1 (13.12.2026, sesiunea 6, E15):* decizia de imputare (macheta m5-04) se tipărește din ieșirea `IMF-LIP` (butonul „Decizie de imputare”, cu dreptul de valori; `GET /api/fixed-assets/disposals/{id}/charge-decision`), din ciornă sau după validare: o pagină pe persoana imputată (angajat sau terț), cu fișele imputate, valoarea netă, suma imputată (fără TVA), scadența și semnăturile. Fără nicio fișă imputată cu sumă, cererea e respinsă cu eroarea de validare a operațiilor.

*Precizare 5.1 (13.12.2026, sesiunea 7, E19e):* documentul de ieșire (venitul și valoarea din contract pe linie, valorile la ieșire pe regim, materialele recuperate, sumele imputate, valoarea netă BOOK a documentului) și lista ieșirilor pleacă spre ecran ca text (UI-05). Validarea, notele, evenimentele `MijlocFixIesit`/`ImputareInregistrata` și formularele tipărite lucrează pe tipurile interne cu `decimal`; previzualizarea vânzării din Contracts (`AssetDisposalPreviewDto`, folosită de Vânzări) rămâne cu `decimal`. Cererile rămân deocamdată cu numere.


## 8. Permisiuni și roluri

| Permisiune | Contabil mijloace fixe | Administrator patrimoniu | Șef administrativ | Membru comisie | Operator facturare |
| --- | --- | --- | --- | --- | --- |
| `FixedAssets.Disposal.Create` (casare, donație, aport, OB) | ✓ | ✓ (ciornă) | — | — | — |
| `FixedAssets.Disposal.Approve` | — | — | ✓ | — | — |
| `FixedAssets.Disposal.Validate` | ✓ | — | — | — | — |
| `Sales.Invoice.AssetLine` (linia `FV-MF`) | ✓ | — | — | — | ✓ |
| `Sales.Invoice.AssetSale` (emiterea `FV-MF` fără drepturile facturilor, Precizare D3) | ✓ | — | — | — | — |
| `FixedAssets.Disposal.Reverse` | ✓ (și Contabilul șef) | — | — | — | — |

**Decizie (12.12.2026, responsabilul proiectului):** semnarea comisiei se face strict pe hârtie, pe procesul-verbal tipărit, nu în aplicație. Permisiunea `FixedAssets.Disposal.SignCommittee` nu există; comisia se trece pe document, iar numele și semnăturile se scriu pe procesul-verbal. Aceeași regulă pentru procesele-verbale din M4 (conservare, deprecieri, mișcări).

## 9. Cerințe legale și integrări

| Cerință | Ce înseamnă pentru M5 |
| --- | --- |
| OMFP 1802 | Scoaterea din evidență la cedare sau când nu se mai așteaptă beneficii; venitul din cedare pe `7583`, valoarea neamortizată pe `6583`; rezerva din reevaluare transferată în `1175` |
| OMFP 2634/2015 | Procesul-verbal de scoatere din funcțiune a mijloacelor fixe, de declasare a bunurilor materiale (14-2-3/aA) |
| Codul fiscal | Valoarea fiscală rămasă deductibilă la vânzare și casare; lipsurile neimputabile nedeductibile (cu excepțiile legale); limitele sponsorizării; TVA la vânzare, la lipsa imputată, la donație și ajustarea pentru bunurile de capital |
| SAF-T D406 | Tranzacțiile de ieșire pe activ (`AssetTransactions` de tip cedare / casare), cu valorile la ieșire |

**Precizări aplicate (27.11.2026):** Vânzări V1 (tranzacția `FV-MF`, articolul tehnic `MF-VANZARE`) și V5 (linia cu `AssetId`, panoul fișei, apelul `IAssetDisposalPort` în tranzacția de validare), V6 (stornarea prin port); Stocuri S2 (tranzacția `NIR-REC` și `IRecoveredMaterialIntakePort`); C2 (cheile `DonationExpense`, `ContributedInvestment`, `AssetContributionGain` / `AssetContributionLoss`, `ChargeReceivableEmployee`, `ChargeIncome`, `RecoveredMaterialIncome` (`7588`) și componentele de ieșire); C3 (concordanța `ASSET_SALES`); C4 (D101: valoarea fiscală rămasă, lipsurile nedeductibile, sponsorizarea; ajustările de TVA).

## 10. Rapoarte

| Raport | Conținut |
| --- | --- |
| Registrul ieșirilor | Pe perioadă, tranzacție, grupă: valorile la ieșire, venitul, rezultatul |
| Rezultatul din cedări | Pe an: venituri `7583`, cheltuieli `6583`, câștig net, pe fișă |
| Imputări | Pe persoană: sume, TVA, încasate sau reținute |
| Materiale recuperate | Din casări: cantități, valori, valorificare |

**Precizări M5.7 (11.12.2026):** rapoartele sunt în „Mijloace fixe › Rapoarte”, cu exportul comun, și cer dreptul de valori; cuprind numai ieșirile validate și nestornate. Registrul ieșirilor (`disposals`) are o linie pe fișă (componentele marcate), valorile BOOK la ieșire, valoarea fiscală rămasă, venitul liniei (prețul facturii, valoarea de aport) și rezultatul = venitul − valoarea netă, cu totaluri pe tranzacție; filtrele sunt perioada (implicit anul până azi), grupa și tranzacția (*Precizare 5.1 (13.12.2026, sesiunea 6, E3):* filtrul pe tranzacție e și în ecran și trece în export; datele filtrelor rapoartelor folosesc selectorul comun `DateInput`, `zz.ll.aaaa`; fișa mijlocului fix rămâne în lățimea paginii, cu tabelele late derulate în fișă). Rezultatul din cedări (`disposal-results`) cuprinde vânzarea și transferul în grup. Imputările (`charges`) se filtrează pe angajat și arată suma fără TVA (vezi 3.4); încasarea sau reținerea nu se urmăresc în FA. Materialele recuperate (`recovered-materials`) arată și intrarea `NIR-REC`. Ieșirea apare în „Istoric” pe fișă. `IFiscalDepreciationQuery` (rezumatul anului) adaugă pentru D101: `DisposedTaxNetValue` (valoarea fiscală rămasă a fișelor vândute, transferate sau casate), `ShortageNonDeductible` (valoarea fiscală rămasă a lipsurilor neimputabile) și `SponsorshipValue` (valoarea netă contabilă a donațiilor marcate sponsorizare).

## 11. Ecrane principale

Machetele sunt în [ecrane/m5-iesiri/](ecrane/m5-iesiri/).

| Ecran | Conținut principal | Machetă |
| --- | --- | --- |
| Factura de vânzare a mijlocului fix | Ecranul de factură din Vânzări cu tranzacția `FV-MF`: linia legată de MF 000203 și panoul fișei | `m5-01-factura-fv-mf` |
| Ieșire prin vânzare | Formularul `IMF 000031` generat din factură: valorile la ieșire pe regim, rezultatul, notele | `m5-02-iesire-vanzare` |
| Casare | `IMF 000032`: comisia, aprobarea, recuperările trimise în stoc, procesul-verbal | `m5-03-casare` |
| Lipsă imputată | `IMF 000034` din inventar: imputarea, TVA-ul, legătura cu lichidarea angajatului | `m5-04-lipsa-imputata` |
| Registrul ieșirilor | Ieșirile anului 2026 pe tranzacții, cu rezultatul | `m5-05-registru-iesiri` |

## 12. Criterii de acceptare și teste cheie

| # | Criteriu | Test |
| --- | --- | --- |
| M5-A1 | Validarea `FV EXD 10302` creează `IMF 000031` în aceeași tranzacție; dacă ieșirea eșuează, factura rămâne ciornă și numărul fiscal nu se consumă | Test de integrare (cu V5) |
| M5-A2 | Valorile din 4.1 la ban, cu cota din decembrie scrisă de ieșire și excluderea din `AML 2026-12` | Test de integrare (cu M3) |
| M5-A3 | O fișă pe o factură în ciornă nu poate fi aleasă pe a doua (`65603`) | Test de integrare |
| M5-A4 | Casarea MF 000118 creează `NIR-REC` în S2 cu 850,00 și nota `3028` = `7588` | Test de integrare (cu S2) |
| M5-A5 | Lipsa imputată din 4.3 dă cele trei note și evenimentul `ImputareInregistrata` | Test de integrare |
| M5-A6 | Ieșirea părintelui fără componente pe document e refuzată (`65110`) | Test de integrare |
| M5-A7 | `IMF-GRP` creează ciorna `MFI-GRP` în firma primitoare cu datele și atașamentele | Test de integrare |
| M5-A8 | Stornarea facturii în aceeași lună readuce fișa în starea anterioară, cu jurnalul inversat | Test de integrare (cu V6) |
| M5-A9 | Concordanța `ASSET_SALES` e 0 după 1.000 de facturi `FV-MF` validate concurent | Test de concurență |

**Răspunsurile expertului contabil la întrebările 5.2 (12.12.2026).** Răspunsurile vin din fișierul „Raspunsuri expert contabil - intrebari specificatie.md” (expertul contabil al proiectului, 12.12.2026; OMFP 1802/2014, Codul fiscal, HG 2139/2004, Ghidul D406). Sunt opinia profesională a expertului, nu decizii ale responsabilului proiectului; punctele marcate de el „confirmare fiscală” așteaptă avizul unui consultant fiscal (planul, 5.4). Ce schimbă programul a intrat în lista planului (5.1).
- **1 Aportul în natură, diferența nefavorabilă (M5.5).** `668` e corect (operație financiară, simetric cu `768` pe diferența favorabilă); `6583` nu. Comportamentul rămâne; diferența favorabilă merge deja pe `768`, nu pe `7583`. Indicatorul de regim fiscal al aportului („transfer de active”, art. 32–33, sau aport simplu) și valoarea fiscală a titlurilor așteaptă confirmarea fiscală (5.4).
- **3 Deșeurile din casare (M5.2).** Contul implicit al tranzacției de casare: `3028` pentru deșeuri, `3024` pentru piesele de schimb recuperate; ordinea devine contul articolului → contul implicit al casării (după felul articolului) → contul gestiunii, iar `371` nu mai e rezervă (deșeurile nu sunt mărfuri). Contrapartida rămâne `7588`, impozabil. Punct nou în 5.1 (determinarea contului e în Stocuri, prin portul de recuperare).
  - *Precizare 5.1 (12.12.2026):* contul se alege la contare, în Finanțe, nu în Stocuri: articolele nu au un fel „deșeu / piesă de schimb” (tipurile de articol ale Nucleului), iar Stocurile trimit mișcarea `RECOVERY_IN` ca pe orice intrare. Pentru cheia `Stock` a intrării `RECOVERY_IN` lanțul este: override → gestiunea de consignație → contul grupei de articole (piesele de schimb recuperate stau într-o grupă cu contul `3024`) → rolul nou `RecoveredMaterialStock` (livrat pe `3028`) → contul gestiunii; fără contul implicit al modelului (`371`): dacă niciun nivel nu dă un cont, nota ajunge în coada „De contat”. Rolul se schimbă, ca rolurile celorlalte chei ale Mijloacelor fixe, din seed sau din atribuirile firmei.
- **4 Sponsorizarea cu un mijloc fix (M5.7a).** Baza creditului fiscal (art. 25 alin. (4) lit. i)) e cheltuiala înregistrată: valoarea netă contabilă, plus TVA-ul colectat prin autofactură când plafonul de 3‰ (cumulat pe an, pe toate sponsorizările în natură) e depășit; nu valoarea din contract. `SponsorshipValue` rămâne valoarea netă; TVA-ul autofacturii și plafonul anual sunt ale C4 (planul, 5.5). Punct nou în 5.1: valoarea din contract pe donație și avertismentul când diferă de valoarea netă.
  - *Precizare 5.1 (12.12.2026):* fiecare fișă a donației are `ContractValue` (opțional, numai la donație), informativ: nota, `SponsorshipValue` și registrul ieșirilor rămân pe valoarea netă. Ecranul arată fișele la care valoarea din contract diferă de valoarea netă contabilă.
- **7 Rezerva la ieșire.** Vezi M4: lipsa imputată și cea din calamitate sau asigurată devin impozabile (rândul 8 din D101). *Precizare 5.1 (12.12.2026):* făcut, cu indicatorul „calamitate sau forță majoră” pe lipsa neimputabilă (detaliul în M4).
- **13 Taxarea inversă la vânzarea mijloacelor fixe (M5.3).** Necesară: clădiri și terenuri cu taxare prin opțiune sau prin efectul legii (art. 331 alin. (2) lit. g)), deșeurile din casare (lit. a)) și, până la 31.12.2026, telefoanele, laptopurile și tabletele peste 22.500 lei (lit. i)–k), parametrizate cu dată de valabilitate, nu în cod). `FV-MF` alege regimul TVA (normal, scutit art. 292, taxare inversă, scutit cu opțiune), cu mențiunea pe factură și codul de TVA valabil al clientului la data livrării; imobilele au clasificarea (construcție nouă, teren construibil, veche, teren neconstruibil) și opțiunea de taxare. Factura e a Vânzărilor (planul, 5.5); clasificarea imobilelor pe fișă e punct nou în 5.1. *Precizare 5.1 (12.12.2026):* făcut pentru partea Mijloacelor fixe: fișele de terenuri și clădiri (grupa cu contul `211x` sau `212x`) au în tab-ul General secțiunea „Regimul TVA la vânzare”, cu felul imobilului (`fa.Asset.PropertyVatClass`: 1 construcție nouă, 2 teren construibil, 3 construcție veche, 4 teren neconstruibil; migrarea `2026.12.244`) și opțiunea de taxare (`PropertyVatOption`, numai pentru 3 și 4), salvate cu `PUT /assets/{id}/property-vat` (dreptul `FixedAssets.Asset.EditDescriptive`, audit, `65123`). Panoul fișei din `FV-MF` (`AssetDisposalPreviewDto.PropertyVatRegime`, `PropertyVatRegimes` în contractele modulului) arată regimul propus: 1 și 2 taxabile prin efectul legii, 3 și 4 scutite (art. 292 alin. (2) lit. f)) sau, cu opțiunea, taxabile; între persoane înregistrate, taxare inversă (art. 331 alin. (2) lit. g)). Alegerea regimului pe factură, mențiunea și verificarea codului de TVA al clientului rămân ale Vânzărilor (5.5).

## Decizii

| # | Întrebare | Decizia | Stare |
| --- | --- | --- | --- |
| 1 | De unde pornește vânzarea | Din Vânzări (`FV-MF`), cu ieșirea generată în aceeași tranzacție prin port | ✓ Aprobat autonom (27.11.2026) |
| 2 | Amortizarea lunii ieșirii | Inclusă, scrisă de documentul de ieșire dacă `AML` nu e încă validat | ✓ Aprobat autonom |
| 3 | Rezerva din reevaluare la ieșire | Transferată integral în `1175` în nota ieșirii | ✓ Aprobat autonom |
| 4 | Materialele recuperate la casare | Intrare în stoc prin portul S2 (`NIR-REC`), contul `7588` | ✓ Aprobat autonom |
| 5 | Lipsa la inventar | Generată din M7; imputată (`4282` + TVA) sau neimputabilă (marcată nedeductibilă) | ✓ Aprobat autonom |
| 6 | Transferul în grup | Vânzare cu factură + ciornă de intrare automată la primitor, cu datele tehnice și atașamentele | ✓ Aprobat autonom |
| 7 | Ieșirea parțială | Nu; întâi descompunere (M4), apoi ieșirea fișei rezultate | ✓ Aprobat autonom |
| 8 | Ieșirea părintelui | Cu toate componentele active, adăugate automat | ✓ Aprobat autonom |
| 9 | Trecerea în OB | Doar fișe amortizate complet sau cu decizie motivată; deschide evidența M6 | ✓ Aprobat autonom |
| 10 | Stornarea | Doar în luna deschisă, fără amortizare ulterioară; la vânzare doar prin stornarea facturii | ✓ Aprobat autonom |

*Precizare 5.4 (13.12.2026):* regimul fiscal al aportului (răspunsurile 1 și 7). `IMF-APT` e aport simplu: fișele alese sunt elemente izolate, iar transferul de active (art. 32) cere o ramură de activitate, cu activele și pasivele ei, operație care nu e a modulului. Valoarea fiscală a titlurilor primite este valoarea de aport (art. 7 pct. 44 lit. b)), deci o singură valoare pe titlu; diferența nefavorabilă rămâne pe `668`, iar venitul din `768` e impozabil în perioada aportului, pe regula generală (C4). Rezerva din reevaluare rămasă pe regimul TAX la aport intră în `RevaluationReserveTaxable` (D101 rd. 8) cât timp setarea firmei `ContributionReserveTaxable` (migrarea `2026.12.255`, „Rezerva din reevaluare impozabilă la aport”, ecranul m1-05) e bifată, cum e implicit (citirea A); debifată, nu se impozitează la aport (citirea B). Poziția aleasă se notează în politica fiscală a firmei; certitudine dă numai o soluție fiscală individuală anticipată. Sursa: [Puncte fiscale deschise](Puncte-fiscale-deschise-D406-aport-reevaluare-micro.md).
