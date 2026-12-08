# ERP · 02.14 Integrări ANAF și BNR

Modulul 02.14 are schema SQL `intg`, prefixul de cod `Erp.Integrations`, codul de licență `Integrations` (pachetul de bază) și plaja de erori SQL `55000–55999`. Este singurul modul care vorbește cu sistemele statului: autentificarea OAuth la ANAF, RO e-Factura (emise și primite), validatoarele și conversiile ANAF, RO e-Transport și DUKIntegrator pentru declarații. Celelalte module construiesc datele, iar Integrările le transmit, urmăresc starea și întorc rezultatul prin evenimente.

Stare: **propus (08.12.2026)**, scris pe sursele ANAF verificate la aceeași dată (secțiunea 9.1). Deciziile luate autonom sunt în secțiunea 13 și se confirmă de responsabilul proiectului.

| Parte | Conținut | Plajă de erori |
| --- | --- | --- |
| I1 | Conexiunea ANAF: aplicația OAuth, token-urile, firmele, mediile, limitele de apel, jurnalul apelurilor | `55000–55099` |
| I2 | e-Factura emisă: coada de transmitere, încărcarea, starea, răspunsul semnat | `55100–55199` |
| I3 | e-Factura primită: sincronizarea mesajelor SPV și predarea facturilor către Achiziții | `55200–55299` |
| I4 | Validatoare și conversii: validarea și PDF-ul e-Factura (FACT1, FCN), DUKIntegrator pentru declarații | `55300–55399` |
| I5 | RO e-TVA: decontul precompletat P300 și facturile din SPV care explică diferențele | `55400–55499` |
| I6 | e-Transport: declararea, codul UIT, corecția, ștergerea, confirmarea, schimbarea vehiculului | `55500–55599` |
| I7 | Cursul BNR (rămâne în Nucleu, 3.5 și 4.3) | — |

## 1. Scop și perimetru

**Face:**

- ține conexiunea cu ANAF a instalării: aplicația înregistrată de client în portalul ANAF (client id și secret), autorizarea cu certificatul SPV al unui reprezentant, token-urile de acces și reîmprospătarea lor, firmele (CIF-urile) deservite;
- transmite în RO e-Factura facturile și notele de credit pe care Vânzările le pun în coadă prin portul `IEInvoiceGateway`, urmărește starea și descarcă răspunsul (factura semnată de MF sau erorile);
- descarcă din SPV facturile primite de firmă și le predă Achizițiilor (inboxul A5), fără dubluri;
- validează și transformă în PDF XML-urile e-Factura prin serviciile publice ANAF, la cerere (Vânzări V6 pentru nota de credit UBL 381, Achiziții pentru vizualizarea facturii primite);
- rulează DUKIntegrator pe serverul aplicației pentru declarațiile generate de Finanțe (validare, PDF cu XML-ul atașat);
- declară transporturile în RO e-Transport prin portul `IETransportGateway` și întoarce codul UIT;
- arată un jurnal al mesajelor SPV și al apelurilor, cu alerte pentru token-uri care expiră, mesaje nedescărcate și transmiteri eșuate.

**Nu face:**

- nu construiește datele fiscale: XML-ul UBL CIUS-RO al facturii îl scrie Vânzările (V5.3, `UblInvoiceWriter`), XML-ul declarațiilor îl scrie Finanțele (C4, F-uri), datele e-Transport le dau Vânzările (V4 3.7), Stocurile (S2) și Achizițiile (A4);
- nu decide starea documentelor de business: o actualizează modulul proprietar, din evenimentele Integrărilor;
- nu depune declarații în SPV: depunerea declarațiilor cu semnătură electronică rămâne în afara produsului (secțiunea 13, decizia 7);
- nu folosește autentificarea cu certificat la fiecare apel (`webserviceapl.anaf.ro`): serverul de aplicație nu are tokenul fizic al certificatului (decizia 1);
- nu preia cursul BNR: jobul `core-bnr-rates` rămâne în Nucleu (I7, decizia 9);
- conectarea la băncile prin PSD2 (`Fin` 2.10) este o integrare ulterioară, fără specificație.

## 2. Model de domeniu

```
 AnafConnection (aplicația OAuth + token-uri, mediu test/producție)
        │ 1
        │ n
 AnafCompany (firma, CIF-ul, ce servicii sunt pornite, ultima sincronizare)
        │ 1
        ├──────────── n  AnafRequest   (coada trimiterilor: e-Factura, e-Transport; încercări, index de încărcare, stare)
        │                     │
        │                     └── răspunsul: AnafMessage (descărcat) + atașamentul ZIP
        └──────────── n  AnafMessage   (jurnalul mesajelor SPV: T trimise, E erori, P primite, R mesaje cumpărător; id ANAF unic)

 AnafCallLog (fiecare apel HTTP: serviciu, metodă, cod, durată, corelare; fără token-uri și fără conținut)
```

**Reguli de domeniu:**

1. **O conexiune servește mai multe firme.** Token-ul OAuth aparține reprezentantului care a autorizat aplicația cu certificatul lui SPV și acoperă CIF-urile pe care le reprezintă. O firmă folosește o singură conexiune; un grup poate avea mai multe.
2. **Secretele sunt protejate în bază.** Secretul clientului, token-ul de acces și token-ul de reîmprospătare se salvează criptate cu Data Protection (cheile în bază, protejate cu certificatul instalării, Instalare 5.12). Ele nu apar în jurnale, în API, în audit sau în erori.
3. **Nicio comunicare cu ANAF în tranzacția de business** (`NET` și Nucleu 4.1). Porturile pun cererea în coadă (`AnafRequest`) în aceeași tranzacție cu documentul. Joburile Hangfire din `Erp.Worker` trimit cererea, urmăresc starea și publică rezultatul prin outbox.
4. **Idempotență pe identificatorii ANAF.** Un mesaj SPV (`id`) se descarcă o singură dată; o cerere are `RequestId` unic și nu se încarcă de două ori după ce a primit index de încărcare. O cerere fără răspuns la încărcare (timeout) se verifică prin listarea mesajelor înainte de a fi reîncărcată (I2 4.3).
5. **Mesajele SPV stau 60 de zile.** Fișierele și erorile se pot descărca 60 de zile de la publicare (ghidul RO e-Factura, 9.1); sincronizarea trebuie să ruleze mult mai des, iar un mesaj nedescărcat după 50 de zile dă alertă.
6. **Mediul e al conexiunii.** Test (`/test/`) sau producție (`/prod/`); adresele de bază sunt configurabile și validate la pornire, ca testele să folosească simulatorul (`build/e2e-sim/anaf`).

## 3. Documente și ciclul lor de viață

### 3.1 Conexiunea ANAF (`AnafConnection`, I1)

| Câmp | Tip | Regulă |
| --- | --- | --- |
| `Name` | `nvarchar(100)` | Unic în instalare |
| `Environment` | `tinyint` | 1 test · 2 producție |
| `ClientId` | `nvarchar(200)` | Din înregistrarea aplicației în portalul ANAF |
| `ClientSecretProtected` | `varbinary(max)` | Criptat (regula 2); nu se citește înapoi prin API |
| `RedirectUri` | `nvarchar(400)` | Adresa de callback a Host-ului, exact cea declarată la ANAF (`https://<server>/api/integrations/anaf/callback`) |
| `AccessTokenProtected`, `AccessTokenExpiresAt` | `varbinary(max)`, `datetime2(3)` | JWT, 90 de zile (9.1) |
| `RefreshTokenProtected`, `RefreshTokenExpiresAt` | `varbinary(max)`, `datetime2(3)` | 365 de zile (9.1) |
| `AuthorizedByName`, `AuthorizedAt` | | Cine a autorizat (din token, dacă e prezent, altfel utilizatorul ERP) |
| `Status` | `tinyint` | 1 Neautorizată · 2 Activă · 3 Expiră curând · 4 Expirată · 5 Dezactivată |

**Ciclu:** Neautorizată → (autorizarea: „Conectează la ANAF”, redirect la `logincert.anaf.ro`, alegerea certificatului, callback cu codul, schimbul pe token-uri) → Activă → (token-ul de acces sub `AccessRefreshDays`, implicit 14 zile, până la expirare: reîmprospătare automată cu token-ul de refresh) → Activă. Când token-ul de refresh mai are sub `ReauthorizeAlertDays` (30 de zile), conexiunea trece în „Expiră curând” și administratorii primesc notificare; după expirare, „Expirată”: trimiterile rămân în coadă, iar documentele arată „Conexiunea ANAF a expirat” (`55004`).

### 3.2 Firma deservită (`AnafCompany`, I1)

`CompanyId` (unic), `ConnectionId`, `Cif` (numeric, fără `RO`, din Nucleu, verificat la salvare), `EInvoiceSendEnabled`, `EInvoiceInboxEnabled`, `ETransportEnabled`, `InboxSyncedUntil` (momentul până la care lista mesajelor a fost citită complet). Fără rând sau cu serviciul oprit, portul firmei se comportă ca acum (Vânzări: încărcare manuală în SPV; e-Transport: UIT introdus manual).

### 3.3 Cererea către ANAF (`AnafRequest`, I2 și I6)

| Câmp | Regulă |
| --- | --- |
| `RequestId` (`uniqueidentifier`) | Identificatorul cererii, întors portului; unic |
| `Kind` | 1 e-Factura (`UBL`) · 2 notă de credit e-Factura (`CN`) · 3 e-Transport notificare · 4 corecție · 5 ștergere · 6 confirmare · 7 schimbare de vehicul |
| `SourceModule`, `SourceDocumentType`, `SourceDocumentId`, `SourceAttempt` | Documentul care a cerut trimiterea (factura și încercarea V5, avizul V4) |
| `Endpoint` | `upload` sau `uploadb2c` (e-Factura), cu `extern=DA` / `autofactura=DA` după document (I2 3.4) |
| `PayloadAttachmentId` | XML-ul trimis, ca atașament al documentului (retenția documentelor contabile) |
| `Status` | 1 În coadă · 2 Încărcată (are index) · 3 Prelucrată OK · 4 Respinsă (NOK sau XML cu erori nepreluat) · 5 Eroare de transmitere (se reîncearcă) · 6 Abandonată (după `MaxAttempts`) |
| `UploadIndex` | `index_incarcare` / `id_incarcare` primit la încărcare |
| `Attempts`, `NextAttemptAt`, `LastError` | Reîncercări cu pauză crescătoare (1, 5, 15, 60 de minute, apoi din oră în oră) până la `MaxAttempts` (implicit 24) |
| `ResponseMessageId` | Mesajul SPV cu răspunsul (factura semnată sau erorile) |

**Ciclu:** În coadă → Încărcată → Prelucrată OK | Respinsă; Eroare de transmitere → În coadă (reîncercare) → … → Abandonată. Starea finală nu se mai schimbă; o nouă trimitere a documentului (corecție după respingere, V5 3.7) e o cerere nouă.

### 3.4 Mesajul SPV (`AnafMessage`, I2, I3 și I6)

`AnafId` (`id`-ul din lista de mesaje, unic pe conexiune), `CompanyId`, `Cif`, `Kind` (`T` factură trimisă · `E` erori · `P` factură primită · `R` mesaj cumpărător; e-Transport: rezultatul `stareMesaj`), `UploadIndex` (`id_solicitare`), `IssuerCif`, `BuyerCif`, `CreatedAtAnaf` (`data_creare`), `Details`, `DownloadedAt`, `ZipAttachmentId`, `HandedOverAt` (predat modulului destinatar), `Status` (1 Listat · 2 Descărcat · 3 Predat · 4 Eroare la descărcare).

## 4. Fluxuri principale și cazuri limită

### 4.1 Autorizarea (I1)

1. Administratorul înregistrează aplicația în portalul ANAF (în afara ERP-ului, ghidul OAuth, 9.1), cu adresa de callback afișată de ERP, apoi completează în „Configurare › Integrări ANAF” client id-ul, secretul și mediul.
2. „Conectează la ANAF” deschide `https://logincert.anaf.ro/anaf-oauth2/v1/authorize?response_type=code&client_id=…&redirect_uri=…&token_content_type=jwt&state=<nonce>`. Reprezentantul alege certificatul SPV.
3. Callback-ul (`GET /api/integrations/anaf/callback`, cu cookie-ul utilizatorului și verificarea `state`) schimbă codul pe token-uri: `POST https://logincert.anaf.ro/anaf-oauth2/v1/token`, autentificare Basic cu client id și secret, corp `x-www-form-urlencoded` cu `grant_type=authorization_code`, `code`, `redirect_uri`, `token_content_type=jwt`. Codul trebuie schimbat în 60 de secunde (9.1).
4. Reîmprospătarea (jobul zilnic `intg-token-refresh`): același endpoint, `grant_type=refresh_token`, `refresh_token=…`; răspunsul aduce token-uri noi, care le înlocuiesc pe cele vechi în aceeași tranzacție.

Cazuri: `state` greșit sau expirat (10 minute) → `55002`; ANAF refuză codul → `55003` cu mesajul ANAF; token-ul refuzat la un apel (403) → o singură reîmprospătare și reluarea apelului, apoi `55004`.

### 4.2 Limitele și reziliența apelurilor (I1)

- Limita ANAF pe `api.anaf.ro` este de 1.000 de apeluri pe minut (9.1), cu răspunsul `429 Too Many Requests` la depășire. Clientul ERP folosește o găleată de jetoane comună instalării, cu `CallsPerMinute` = 500 implicit, și respectă `Retry-After` la 429.
- Fiecare apel are timeout (30 s; descărcările 120 s), reîncercare doar pentru erorile tranzitorii (rețea, 5xx, 429) și jurnal în `AnafCallLog` (serviciu, metodă, cale fără parametri sensibili, cod, durată, `CorrelationId`). Corpurile și token-urile nu se scriu în jurnal.

### 4.3 e-Factura emisă (I2)

1. Vânzările validează factura și apelează `IEInvoiceGateway.SubmitAsync(document, xml)` (V5 3.7). Integrările scriu `AnafRequest` (În coadă) și XML-ul ca atașament, în tranzacția Vânzărilor, și întorc `EInvoiceUploadResult(UploadIndex: null, RequestId)`. Factura rămâne „De trimis”.
2. Jobul `intg-efactura-send` (la fiecare minut) încarcă cererile scadente: `POST {api}/FCTEL/rest/upload?standard=UBL|CN&cif=<CIF>`, cu `extern=DA` când cumpărătorul nu are CUI sau NIF român și `autofactura=DA` la autofacturare; corpul este XML-ul. Pentru facturile către persoane fizice (B2C) se folosește `uploadb2c` cu aceiași parametri (I2 3.4).
3. Răspunsul cu `index_incarcare` → cererea trece în „Încărcată” și se publică `EFacturaTrimisa` (Vânzările trec factura în „Trimisă” cu indexul). Răspunsul cu erori (XML nepreluat) → „Respinsă” și `EFacturaRespinsa`, cu mesajele ANAF.
4. Jobul `intg-efactura-status` (la 2 minute) întreabă `GET {api}/FCTEL/rest/stareMesaj?id_incarcare=<index>` pentru cererile încărcate: `in prelucrare` → rămâne; `ok` → descarcă răspunsul (`descarcare?id=<id_descarcare>`), salvează ZIP-ul (factura originală și semnătura MF) și publică `EFacturaValidata`; `nok` → descarcă ZIP-ul cu erorile și publică `EFacturaRespinsa` cu erorile.
5. Eroare de rețea, 5xx sau token expirat → „Eroare de transmitere”, reîncercare; Vânzările primesc `EFacturaEroareTransmitere` o singură dată pe cerere (starea 5 a facturii), apoi `EFacturaTrimisa` când reușește.

Cazuri limită:

- **Timeout după trimiterea corpului** (timeout sau 5xx la `upload`, care nu se reia orb: `55104`, `UploadOutcomeUnknown`): nu se știe dacă ANAF a primit fișierul. Înainte de reîncărcare, jobul citește `listaMesajePaginatieFactura` de la prima încărcare (minus 10 minute) cu filtrele `T` și `E` și caută mesajele nelegate de altă cerere cu același cumpărător (`cif_beneficiar`, din câmp sau din `detalii`; lista nu are numărul facturii). Unul → leagă indexul, nu reîncarcă (regula 4); niciunul → reîncarcă; mai multe → cererea se abandonează cu `EFacturaEroareTransmitere` (`Abandoned`), iar utilizatorul verifică în SPV și înregistrează răspunsul pe factură (decizia 14).
- **Factura respinsă**: corecția și retrimiterea sunt ale Vânzărilor (V5 3.7: aceeași serie și număr pentru datele nefiscale, altfel storno și factură nouă); fiecare retrimitere e o cerere nouă.
- **Termenul legal**: termenul de 5 zile lucrătoare de la emitere (9.1) e urmărit de Vânzări (`EInvoiceSendDeadlineDays`, `EInvoiceDeadlineKind`, jobul de întârziere); Integrările nu-l recalculează.

### 4.4 e-Factura primită (I3)

1. Jobul `intg-efactura-inbox` (la fiecare oră, plus „Sincronizează acum”) citește pentru fiecare firmă cu `EInvoiceInboxEnabled`: `GET {api}/FCTEL/rest/listaMesajePaginatieFactura?startTime=<ms>&endTime=<ms>&cif=<CIF>&pagina=<n>&filtru=P`, de la `InboxSyncedUntil` minus o zi de suprapunere, cel mult 60 de zile în urmă, pagină cu pagină.
2. Fiecare mesaj nou (`id` necunoscut) se scrie în `AnafMessage` (Listat), apoi se descarcă (`descarcare?id=`) și ZIP-ul se salvează ca atașament (Descărcat).
3. Se publică `FacturaDescarcataSPV` (I3 5); Achizițiile o consumă și pun factura în inbox prin aceeași prelucrare ca la încărcarea manuală (A5 `ImportEInvoices`, potrivirea furnizorului și a liniilor). Mesajul trece în „Predat”.
4. `InboxSyncedUntil` avansează doar după ce toate paginile intervalului au fost citite; o eroare la mijloc reia intervalul data viitoare (idempotent prin `AnafId`).

Mesajele `R` (mesaje ale cumpărătorului) se listează și se descarcă la fel, dar se predau doar ca notificare către emitent (Vânzări), fără prelucrare automată.

### 4.5 Validatoare și conversii (I4)

- **e-Factura**: `POST https://webservicesp.anaf.ro/prod/FCTEL/rest/validare/FACT1|FCN` (fără autentificare) sau `{api}/FCTEL/rest/validare/...` (OAuth), `Content-Type: text/plain`; `transformare/FACT1|FCN` întoarce PDF-ul (cu `/DA` fără validare, folosit doar pentru afișare, cu avertismentul ANAF). Apelurile sunt sincrone, doar în query-uri sau în acțiuni fără tranzacție de scriere (previzualizare, „Validează la ANAF”), niciodată în validarea documentului.
- **Declarații (DUKIntegrator)**: Finanțele cer `IDeclarationValidator.ValidateAsync(formCode, xml, period)`; Integrările rulează `java -jar <DUKIntegrator>.jar -v <formular> <xml> …` cu timeout (implicit 120 s) în folderul de lucru al instalării, citesc fișierul de rezultat și întorc erorile pe rânduri. `-p` produce PDF-ul cu XML-ul atașat. Calea Java, folderul DUKIntegrator și validatoarele pe formular sunt setări ale instalării; lipsa lor → `51953` la Finanțe (`55301` intern). Linia de comandă (verificată la 08.12.2026 în `dist/doc/Instructiuni.txt` din kitul ANAF): `java -jar DUKIntegrator.jar -v <tipDeclaratie> <fisierXML> [fisierRezultat] [optiuneValidare]` și `-p <tipDeclaratie> <fisierXML> [fisierRezultat] [optiuneValidare] [fisierZIP] [fisierPDF]` (`0` = fără ZIP atașat, `$` = valoarea implicită); fișierul rezultat conține `ok` sau erorile și atenționările pe rânduri, iar prefixul `!` al lui păstrează atenționările în fișierul `.wrn.` când PDF-ul se creează.

### 4.6 RO e-TVA (I5)

ANAF nu publică un API pentru decontul precompletat (verificat 08.12.2026, 9.1): P300 se descarcă din SPV ca PDF, iar rapoartele „P300 ETVA – detalii” ca arhivă ZIP. De aceea:

1. Contabilul încarcă valorile P300 pe rândurile formularului (Finanțe `ImportPrecompletedVat`, existent) și, opțional, ZIP-ul de detalii, păstrat ca atașament al decontului.
2. Integrările dau Finanțelor lista facturilor e-Factura din SPV ale perioadei (`IEInvoiceSpvQueries`, decizia 18): primite (`P`) și trimise validate (`T`), cu CIF-ul partenerului, numărul, data și valorile din XML. Finanțele le pun lângă diferențele P300 (C4 3.4): factura primită în SPV și neînregistrată în Achiziții, factura emisă fără răspuns valid.
3. Citirea automată a CSV-urilor din ZIP rămâne de făcut după ce există un fișier real (formatul nu e publicat ca specificație, doar ca extras în broșură).

### 4.7 e-Transport (I6)

1. Vânzările (V4), Stocurile (S2) sau Achizițiile (A4) apelează `IETransportGateway.SubmitAsync(declarație)`; Integrările scriu `AnafRequest` (notificare) și întorc `RequestId`.
2. Integrările verifică fereastra legală: data transportului cel mult 3 zile calendaristice în viitor (9.1) → altfel `55501`, cu publicarea unui `ETransportRaspuns` cu eroarea.
3. Jobul `intg-etransport-send` construiește XML-ul după schema v2 (`mfp:anaf:dgti:eTransport:declaratie:v2`, elementul `eTransport` cu `notificare`) și îl încarcă: `POST {api}/ETRANSPORT/ws/v1/upload/ETRANSP/<CIF>/2`, `Content-Type: application/xml`.
4. Jobul de stare întreabă `GET {api}/ETRANSPORT/ws/v1/stareMesaj/<index_incarcare>`; la succes publică `ETransportRaspuns(RequestId, Uit, UitValidUntil, null)`, la erori `ETransportRaspuns(RequestId, null, null, erori)`.
5. Valabilitatea UIT: data declarată a transportului plus 5 zile calendaristice, 15 pentru achizițiile intracomunitare (tip operațiune `10`) și pentru operațiunile de la art. 2 pct. 9 lit. g) și j) din OUG 41/2022 (9.1); valoarea `data_exp_uit` întoarsă de ANAF (serviciul `info`, `lista`) are prioritate când există.
6. Corecția (`CorrectAsync`: vehicul, remorci, dată), ștergerea (`CancelAsync`), confirmarea sosirii (`ConfirmArrivalAsync`, la achiziții intracomunitare și importuri) și schimbarea vehiculului pe drum (`ChangeVehicleAsync`, `modifVehicul`) sunt cereri de tip 4–7, cu același flux.
7. Structura XML-ului e verificată pe `schema_ETR_v2_20230126.xsd` și pe exemplele ANAF (notificare, corecție, confirmare, `modifVehicul`, ștergere); răspunsurile REST sunt JSON: `upload` întoarce `ExecutionStatus`, `index_incarcare` și `UIT` (valid după `stareMesaj` cu `stare` = `ok`), erorile în `Errors[].errorMessage` (decizia 19).

### 4.8 Alerte

| Alertă | Cine o primește | Când |
| --- | --- | --- |
| Conexiunea ANAF expiră | `Intg.Connection.Manage` | Token-ul de refresh sub 30 de zile; apoi zilnic |
| Trimitere abandonată | Emitentul documentului și `Intg.Connection.Manage` | Cererea trece în „Abandonată” |
| Mesaje SPV nedescărcate | `Intg.Connection.Manage` | Mesaj listat și nedescărcat de peste 24 de ore; critic după 50 de zile |
| Sincronizarea inboxului eșuează | `Intg.Connection.Manage` | Trei rulări la rând cu eroare |

Alertele folosesc Notificările Nucleului (tipuri noi în catalog, 12.2).

## 5. Evenimente

**Publicate:**

| Eveniment | Conținut | Consumatori |
| --- | --- | --- |
| `EFacturaTrimisa` v1 | `RequestId`, `SourceModule`, `SourceDocumentId`, `SourceAttempt`, `UploadIndex` | Vânzări (starea 2 pe factură) |
| `EFacturaValidata` v1 | ca mai sus + `DownloadId`, `SignedZipAttachmentId` | Vânzări (starea 3, atașează fișierele), F3, Notificări |
| `EFacturaRespinsa` v1 | ca mai sus + `Messages` | Vânzări (starea 4), Notificări |
| `EFacturaEroareTransmitere` v1 | `RequestId`, sursa, `Error`, `Attempts`, `Abandoned` | Vânzări (starea 5), Notificări |
| `FacturaDescarcataSPV` v1 | `CompanyId`, `AnafId`, `UploadIndex`, `IssuerCif`, `ZipAttachmentId`, `CreatedAtAnaf` | Achiziții (inboxul A5) |
| `MesajCumparatorSPV` v1 | `CompanyId`, `AnafId`, `UploadIndex`, `ZipAttachmentId` | Vânzări (notificare) |
| `ETransportRaspuns` v1 (definit în `Erp.Sales.Contracts`) | `RequestId`, `Uit`, `UitValidUntil`, `Errors` | Vânzări (V4), Stocuri, Achiziții |
| `ConexiuneAnafExpira` v1 | `ConnectionId`, `RefreshTokenExpiresAt` | Notificări |

Evenimentele de răspuns e-Factura stau în `Erp.Sales.Contracts`, lângă portul `IEInvoiceGateway`, ca `ETransportRaspuns` lângă `IETransportGateway`: portul și răspunsul lui sunt un singur contract, iar Integrările depind de `Erp.Sales.Contracts`, nu invers. `FacturaDescarcataSPV`, `MesajCumparatorSPV` și `ConexiuneAnafExpira` stau în `Erp.Integrations.Contracts`. Numele `FacturaPrimitaSPV` rămâne evenimentul Achizițiilor (A5, legarea unui element din inbox de o factură).

**Consumate:** niciunul pentru fluxurile de bază; porturile sunt apelate sincron (doar scriu în coadă). `PerioadaContabilaInchisa` nu blochează nimic aici.

Toate evenimentele trec prin outbox-ul Nucleului; consumatorii sunt idempotenți pe `RequestId` / `AnafId`.

## 6. Contracte

```csharp
// Erp.Sales.Contracts (modificare a portului V5 3.7; decizia 3)
public sealed record EInvoiceUploadResult(long? UploadIndex, Guid? RequestId = null);   // cu Integrările: UploadIndex null, RequestId dat
public interface IEInvoiceGateway
{
    Task<bool> IsEnabledAsync(int companyId, CancellationToken ct);
    Task<EInvoiceUploadResult> SubmitAsync(EInvoiceDocumentDto document, string xml, short attempt, CancellationToken ct);
}
public sealed record EFacturaTrimisa(Guid RequestId, string SourceModule, long SourceDocumentId, short SourceAttempt, long UploadIndex) : IntegrationEvent;
public sealed record EFacturaValidata(Guid RequestId, string SourceModule, long SourceDocumentId, short SourceAttempt, long UploadIndex, long DownloadId,
    int SignedZipAttachmentId) : IntegrationEvent;
public sealed record EFacturaRespinsa(Guid RequestId, string SourceModule, long SourceDocumentId, short SourceAttempt, long? UploadIndex,
    IReadOnlyList<string> Messages, int? ErrorZipAttachmentId) : IntegrationEvent;
public sealed record EFacturaEroareTransmitere(Guid RequestId, string SourceModule, long SourceDocumentId, short SourceAttempt, string Error, int Attempts,
    bool Abandoned) : IntegrationEvent;

// Erp.Integrations.Contracts
public interface IEInvoiceXmlTools                                   // I4: serviciile publice ANAF, sincron, fără tranzacție
{
    Task<EInvoiceValidation> ValidateAsync(EInvoiceStandard standard, string xml, CancellationToken ct);   // FACT1 | FCN
    Task<byte[]> ToPdfAsync(EInvoiceStandard standard, string xml, bool validate, CancellationToken ct);
}
public interface IDeclarationValidator                               // I4: DUKIntegrator
{
    Task<bool> IsConfiguredAsync(CancellationToken ct);                // setările Java/DUKIntegrator sunt în bază (decizia 17)
    Task<DeclarationValidation> ValidateAsync(string formCode, byte[] xml, DateOnly periodEnd, CancellationToken ct);
    Task<byte[]> CreatePdfAsync(string formCode, byte[] xml, DateOnly periodEnd, CancellationToken ct);      // PDF cu XML-ul atașat
}
public interface IEInvoiceSpvQueries                                 // I5: facturile din SPV ale perioadei, pentru explicarea P300
{
    Task<IReadOnlyList<SpvInvoiceDto>> ListAsync(int companyId, DateOnly from, DateOnly to, SpvDirection direction, CancellationToken ct);
}
public sealed record FacturaDescarcataSPV(int CompanyId, long AnafId, long? UploadIndex, string IssuerCif, int ZipAttachmentId, DateTime CreatedAtAnaf)
    : IntegrationEvent;
```

Portul e-Factura devine `Task<bool> IsEnabledAsync(int companyId, CancellationToken ct)` și `SubmitAsync(document, xml, short attempt, ct)` (decizia 15). Implementările porturilor din Vânzări (`AnafEInvoiceGateway`, `AnafETransportGateway`) se înregistrează în `Erp.Integrations.Infrastructure` cu `IsEnabledAsync` calculat pe firmă (decizia 19 pentru e-Transport) (`AnafCompany` cu serviciul pornit și conexiune activă sau „Expiră curând”) și înlocuiesc implementările fără transmitere (`TryAddSingleton` din Vânzări rămâne pentru instalările fără modul). Interfețele sunt pe firmă: o firmă fără serviciu pornit continuă fluxul manual.

## 7. Schema SQL (`intg`)

| Tabel | Chei și indecși | Note |
| --- | --- | --- |
| `intg.AnafConnection` | PK `Id int`; `UX_AnafConnection_Name` | Audit, `RowVersion`; câmpurile protejate `varbinary(max)` |
| `intg.AnafCompany` | PK `Id int`; `UX_AnafCompany_CompanyId`; FK `ConnectionId` | `Cif varchar(13)` numeric, `CK_AnafCompany_Cif` |
| `intg.AnafRequest` | PK `Id bigint`; `UX_AnafRequest_RequestId`; `IX_AnafRequest_Due (Status, NextAttemptAt)`; `IX_AnafRequest_Source (SourceModule, SourceDocumentType, SourceDocumentId)` | `CompanyId` cu FK; fără cascadă |
| `intg.AnafMessage` | PK `Id bigint`; `UX_AnafMessage_AnafId (ConnectionId, AnafId)`; `IX_AnafMessage_Company (CompanyId, Kind, CreatedAtAnaf)` | `UploadIndex bigint NULL` |
| `intg.AnafCallLog` | PK `Id bigint`; `IX_AnafCallLog_At` | Păstrat 90 de zile (jobul de curățare) |
| `intg.IntegrationSettings` | PK `Id int`, un rând | `CallsPerMinute`, `AccessRefreshDays`, `ReauthorizeAlertDays`, `MaxAttempts`, `JavaPath`, `DukIntegratorFolder`, `DukTimeoutSeconds` |

Proceduri (`SP-*`): `intg.usp_AnafConnection_Save`, `_SetTokens`, `_SetStatus`; `intg.usp_AnafCompany_Save`; `intg.usp_AnafRequest_Enqueue` (apelată în tranzacția modulului sursă), `_Due` (cu `UPDLOCK, READPAST` pentru joburi concurente), `_SetUploaded`, `_SetResult`, `_SetFailed`; `intg.usp_AnafMessage_Upsert` (idempotent pe `AnafId`), `_SetDownloaded`, `_SetHandedOver`; `intg.usp_AnafCallLog_Add`, `_Purge`. Erorile `THROW` din sub-plaja părții. Momentele sunt `datetime2(3)` UTC; CIF-ul se compară exact (cod tehnic).

## 8. Permisiuni

| Permisiune | Ce permite |
| --- | --- |
| `Intg.Connection.View` | Vede conexiunile (fără secrete), firmele deservite, starea token-urilor |
| `Intg.Connection.Manage` | Creează și modifică conexiunea, autorizează la ANAF, pornește serviciile pe firmă, modifică setările |
| `Intg.Message.View` | Jurnalul mesajelor SPV și al cererilor, descărcarea ZIP-urilor |
| `Intg.Message.Retry` | Reîncearcă o cerere abandonată, sincronizează inboxul acum, redescarcă un mesaj |
| `Intg.Validator.Use` | „Validează la ANAF” și „PDF ANAF” pe un XML încărcat de utilizator |

Rolurile livrate: Administrator (toate), Auditor (`*.View`), Contabil-șef (`Connection.View`, `Message.View`, `Message.Retry`, `Validator.Use`), Operator facturare (`Message.View`, `Validator.Use`). Seed-ul `intg` rulează înaintea Finanțelor și Vânzărilor (ordinea modulelor), deci dă drepturi doar rolurilor Nucleului (Administrator, Auditor); Contabilul-șef și Operatorul de facturare le primesc din seed-ul rolurilor modulelor lor, ca drepturile `Fin.*` date de Vânzări. Trimiterile automate rulează în contextul de sistem al joburilor.

## 9. Cerințe legale și integrări

### 9.1 Surse verificate (08.12.2026)

| Sursă oficială | Ce confirmă |
| --- | --- |
| „OAuth – Procedura de înregistrare aplicații portal ANAF” (`static.anaf.ro/static/10/Anaf/Informatii_R/API/Oauth_procedura_inregistrare_aplicatii_portal_ANAF.pdf`) | Endpoint-urile `https://logincert.anaf.ro/anaf-oauth2/v1/authorize` și `/token`; grant `authorization_code`, client autentificat Basic, `token_content_type=jwt`; token de acces 90 de zile, de refresh 365 de zile; codul se schimbă în 60 de secunde; limita `api.anaf.ro` 1.000 de apeluri pe minut, cu 429; căile e-Transport de test |
| „Prezentare servicii web pentru Sistemul național privind factura electronică RO e-Factura” (`mfinante.gov.ro/static/10/eFactura/prezentare api efactura.pdf`) | `upload` și `uploadb2c` (`standard` = `UBL`, `CN`, `CII`, `RASP`; `cif`; `extern`, `autofactura`, `executare` = `DA`), `stareMesaj` (`ok`, `nok`, `XML cu erori nepreluat de sistem`, `in prelucrare`), `listaMesajeFactura` (1–60 de zile, filtrele `E`, `T`, `P`, `R`), `listaMesajePaginatieFactura` (milisecunde, pagină), `descarcare` (ZIP cu XML-ul și semnătura MF), `validare/FACT1|FCN` și `transformare/FACT1|FCN[/DA]` publice pe `webservicesp.anaf.ro`; gazdele `api.anaf.ro` (OAuth) și `webserviceapl.anaf.ro` (certificat), `/test/` și `/prod/` |
| „Ghid privind utilizarea sistemului național de facturare electronică RO e-Factura” (`static.anaf.ro/.../Ghid_RO_eFactura.pdf`) | Termenul de transmitere: 5 zile lucrătoare de la emitere, dar nu mai târziu de 5 zile lucrătoare de la termenul de emitere din Codul fiscal art. 319 alin. (16); fișierele stau în SPV 60 de zile, apoi se cer prin repostare |
| „Serviciile Etransport” (`mfinante.gov.ro/static/10/eTransport/etransport_29072024.pdf`) și pagina „Informații tehnice” e-Transport | `upload/ETRANSP/{cif}` și `upload/ETRANSP/{cif}/{versiune}` (1 sau 2), `stareMesaj/{id_incarcare}`, `lista/{zile}/{cif}`, `info?cui_op=…`; tipurile de mesaj `NOT`, `COR`, `DEL`, `CON`, `MVH`; tipurile de operațiune `10` AIC, `12` LHI, `14` SCI, `20` LIC, `22` LHE, `24` SCE, `30` TTN, `40` IMP, `50` EXP, `60` DIN, `70` DIE; confirmări `10`, `20`, `30`; schema `schema_ETR_v2_20230126.xsd`, namespace `mfp:anaf:dgti:eTransport:declaratie:v2`; schematron `eTransport-validation_v.2.0.2_12082024.sch` |
| „Ghid privind utilizarea Sistemului RO e-Transport” 2025 (`static.anaf.ro/.../Ghid_RO_e_Transport_2025.pdf`) | Vehicule de cel puțin 2,5 t încărcate cu peste 500 kg sau peste 10.000 lei pe o partidă; declararea cu cel mult 3 zile calendaristice înainte de transport; UIT valabil 5 zile calendaristice, 15 la achizițiile intracomunitare și la art. 2 pct. 9 lit. g) și j) din OUG 41/2022; folosirea UIT după expirare interzisă |
| „Broșură privind decontul precompletat RO e-TVA” 2025 (`static.anaf.ro/.../BrosuraRoeTVA2025.pdf`) | P300 în SPV ca PDF; rapoartele de detaliu (declarații informative, e-Case de marcat, e-Factura, e-Transport, vamă) ca ZIP, la cerere, în PDF sau CSV; niciun API publicat |
| Pagina DUKIntegrator (`static.anaf.ro/static/DUKIntegrator/DUKIntegrator.htm`) și pagina „Descărcare declarații” | DUKIntegrator e aplicația Java a ANAF pentru validarea declarațiilor și crearea PDF-ului; validatoarele se publică pe formular (de exemplu D300, D406), cu opțiunile `-v` (validare), `-p` (PDF), `-s` (semnare) |

### 9.2 De verificat la implementare

- `optiuneValidare` pe formular (documentată doar pentru D112; ERP-ul trimite `0`) și versiunea Java cerută de validatoarele 2026 (kitul ANAF include JRE 1.6 pe 32 de biți; Java se configurează pe server).
- Regula exactă de alegere `upload` / `uploadb2c` (pagina tehnică B2C de pe `mfinante.gov.ro/ro/web/efactura/informatii-tehnice`).
- Structura răspunsurilor JSON/XML pentru `upload` (atributul `index_incarcare`) și `stareMesaj` (`id_descarcare`), pe documentația Swagger a fiecărui serviciu.
- Formatul CSV al rapoartelor P300 (I5 4.6, pasul 3).

### 9.3 Simulatorul

`build/e2e-sim/anaf` (WireMock, folosit de `build/test-e2e.ps1`) primește maparea serviciilor de mai sus pe datele de test: `authorize` (redirect la callback cu un cod) și `token`, `upload`/`uploadb2c` (`index_incarcare`), `stareMesaj` (`ok` cu `id_descarcare`), `descarcare` (ZIP cu factura și semnătura), lista de mesaje (goală), `validare` FACT1/FCN, upload-ul și `stareMesaj` e-Transport (cu UIT). Host-ul și Worker-ul primesc adresele simulatorului prin `Integrations:Anaf` (`OAuthBaseUrl`, `ApiBaseUrl`, `PublicServicesBaseUrl`), iar E2E-ul `integrations-efactura.spec.ts` parcurge conexiunea, autorizarea, serviciul firmei și factura validată până la „Validată”; testele de integrare SQL folosesc un `HttpMessageHandler` de test care răspunde ca ANAF. Mediul de test ANAF (`/test/`) se folosește doar cu o aplicație OAuth reală a clientului, manual.

## 10. Rapoarte

- **Jurnalul e-Factura** (pe firmă, perioadă, sens, stare): mesajele SPV și cererile, cu documentul ERP legat, indexul, starea, erorile; export Excel prin motorul comun (Nucleu A4.2).
- **Facturi primite în SPV și neînregistrate**: mesajele `P` predate, fără factură validată în Achiziții, cu vechimea (pentru P300 și pentru închiderea lunii).
- **Starea conexiunilor**: token-urile, expirarea, ultimul apel reușit, apelurile eșuate pe ultimele 24 de ore.

## 11. Ecrane

| Ecran | Unde | Conținut |
| --- | --- | --- |
| `i1-01` Conexiuni ANAF | Configurare › Integrări ANAF | Lista conexiunilor, fișa (client id, secret mascat, mediu, adresa de callback de copiat), „Conectează la ANAF”, starea token-urilor; firmele deservite cu serviciile pornite; setările (limita de apeluri, DUKIntegrator) |
| `i2-01` Mesaje SPV | Integrări › Mesaje SPV | Filtrele (firmă, perioadă, sens, stare), lista mesajelor și a cererilor, fișa cu documentul legat, încercările, erorile și ZIP-ul; „Reîncearcă”, „Sincronizează acum” |
| `i4-01` Validare ANAF | Integrări › Validare XML | Încărcarea unui XML, standardul (factură, notă de credit), rezultatul validării și PDF-ul |

Pe documentele modulelor nu apar ecrane noi: starea e-Factura (V5), inboxul (A5) și UIT-ul (V4) își păstrează ecranele, care arată în plus „Conexiunea ANAF a expirat” sau „În coadă la ANAF”.

## 12. Criterii de acceptare și teste

| Cod | Criteriu | Test |
| --- | --- | --- |
| 02.14-I1-A1 | Autorizarea schimbă codul pe token-uri; `state` greșit dă `55002`; token-urile se salvează criptate și nu apar în API, jurnal sau audit | Integrare (handler HTTP de test) |
| 02.14-I1-A2 | Jobul de reîmprospătare înlocuiește token-urile cu 14 zile înainte de expirare; sub 30 de zile pentru refresh, conexiunea „Expiră curând” și notificarea | Integrare |
| 02.14-I1-A3 | La 429 clientul respectă `Retry-After`; la 403 o singură reîmprospătare, apoi `55004` | Unitar (handler de test) |
| 02.14-I2-A1 | Validarea facturii pune cererea în coadă în aceeași tranzacție; un rollback nu lasă cerere; niciun apel HTTP în tranzacție | Integrare SQL |
| 02.14-I2-A2 | Jobul încarcă (`standard=CN` la nota de credit, `extern=DA` la client străin), publică `EFacturaTrimisa`; `stareMesaj` `ok` descarcă ZIP-ul și publică `EFacturaValidata`; `nok` → `EFacturaRespinsa` cu erorile | Integrare |
| 02.14-I2-A3 | Timeout la încărcare: înainte de reîncărcare se caută mesajul în listă; găsit, nu se reîncarcă | Integrare |
| 02.14-I2-A4 | Două instanțe ale jobului nu încarcă aceeași cerere (`READPAST`) | Integrare SQL (concurență) |
| 02.14-I3-A1 | Sincronizarea paginată descarcă fiecare mesaj `P` o singură dată, chiar dacă intervalul se suprapune; o eroare pe pagina a doua nu avansează `InboxSyncedUntil` | Integrare |
| 02.14-I3-A2 | `FacturaDescarcataSPV` pune factura în inboxul A5 ca la încărcarea manuală; redescărcarea nu dublează elementul | Integrare (Achiziții) |
| 02.14-I4-A1 | `IDeclarationValidator` fără Java sau fără DUKIntegrator configurat → Finanțe `51953`; cu validatorul de test, erorile se întorc pe rânduri | Integrare |
| 02.14-I4-A2 | Validarea FCN a notei de credit UBL 381 (V6) prin serviciul ANAF | Integrare (simulator) |
| 02.14-I5-A1 | Facturile `P` din SPV neînregistrate apar în comparația P300 a perioadei | Integrare |
| 02.14-I6-A1 | Declarația pe aviz produce XML-ul v2 valid pe `schema_ETR_v2_20230126.xsd`; `stareMesaj` cu succes publică `ETransportRaspuns` cu UIT și valabilitatea de 5 zile (15 la AIC) | Unitar (XSD) și integrare |
| 02.14-I6-A2 | Data transportului peste 3 zile → `55501` fără apel la ANAF | Unitar |
| 02.14-I6-A3 | Corecția, ștergerea și confirmarea trimit tipul de mesaj corect și actualizează declarația | Integrare |

Testele folosesc `Testcontainers` cu SQL Server real (`TST-03`) și handlerul HTTP de test; E2E-ul (`TST-08`) folosește simulatorul WireMock.

## 13. Decizii

| Nr. | Decizie | Motiv | Stare |
| --- | --- | --- | --- |
| 1 | Doar OAuth pe `api.anaf.ro`, nu certificatul la fiecare apel pe `webserviceapl.anaf.ro` | Serviciul Windows de pe server nu are acces la tokenul fizic al certificatului; OAuth e mecanismul ANAF pentru aplicații terțe | Aprobat autonom (08.12.2026) |
| 2 | O conexiune pe reprezentantul care autorizează, folosită de mai multe firme; secretele criptate cu Data Protection | Token-ul acoperă CIF-urile reprezentantului; cheile Data Protection sunt deja în bază, protejate cu certificatul instalării | Aprobat autonom |
| 3 | Porturile pun cererea în coadă și răspund prin evenimente; `EInvoiceUploadResult.UploadIndex` devine opțional și se adaugă `RequestId` | Interdicția HTTP în tranzacție (`NET`, Nucleu 4.1); azi `SubmitEInvoiceHandler` ar apela ANAF în tranzacția validării | Aprobat autonom |
| 4 | Evenimentele de răspuns e-Factura în `Erp.Sales.Contracts`, lângă port | Ca `ETransportRaspuns`; evită dependența circulară între contracte | Aprobat autonom |
| 5 | Facturile primite se predau Achizițiilor prin `FacturaDescarcataSPV`, prelucrate ca la încărcarea manuală | Accesul între module doar prin contracte și evenimente; o singură prelucrare a inboxului | Aprobat autonom |
| 6 | P300 fără API: valorile se încarcă de contabil (existent), Integrările dau facturile SPV ale perioadei; CSV-urile din ZIP mai târziu | ANAF nu publică API pentru e-TVA (9.1); formatul CSV nu e specificat | Aprobat autonom |
| 7 | Depunerea declarațiilor în SPV rămâne în afara produsului; DUKIntegrator doar validează și face PDF-ul | Depunerea cere semnătura electronică a reprezentantului, pe stația lui | Aprobat autonom |
| 8 | DUKIntegrator și Java se instalează de client; ERP-ul doar le rulează, cu calea configurată | Validatoarele se schimbă des și sunt distribuite de ANAF; nu intră în kit | Aprobat autonom |
| 9 | Cursul BNR rămâne în Nucleu (`core-bnr-rates`) | Funcționează din 21.11.2026; mutarea nu aduce nimic utilizatorului | Aprobat autonom |
| 10 | Limita client de 500 de apeluri pe minut, comună instalării | Jumătate din limita ANAF, pentru alte aplicații ale clientului pe același CIF | Aprobat autonom |
| 11 | Callback-ul OAuth (`CompleteAnafAuthorization`) e interogare: schimbă codul la ANAF fără tranzacție și salvează token-urile prin comanda `StoreAnafTokens` (tranzacție și audit proprii); apelurile se distanțează uniform în limita pe minut | Regula 3 (fără HTTP în tranzacție); auditul arată doar expirările | Aprobat autonom (08.12.2026, I1) |
| 12 | `ConexiuneAnafExpira` se publică la trecerea în „Expiră curând” sau „Expirată” (jobul sau reîmprospătarea); notificarea `Intg.ConnectionExpiring` merge zilnic administratorilor primei firme deservite; „Autorizată de” e numele din token sau, lipsă, utilizatorul ERP | Un singur eveniment pe trecere; notificarea are deduplicare pe zi | Aprobat autonom (08.12.2026, I1) |
| 13 | Firma își alege conexiunea și serviciile doar ca firmă curentă (permisiunea se verifică în firma modificată); ecranul `i1-01` este tab-ul „Integrări ANAF” din Administrare › Configurare › Sistem | Drepturile sunt pe firmă; configurarea instalării are un singur loc | Aprobat autonom (08.12.2026, I1) |
| 14 | După un timeout la încărcare, potrivirea în lista SPV e pe cumpărător (`cif_beneficiar`) și fereastra de la prima încărcare; mai multe potriviri nu se ghicesc: cererea se abandonează și utilizatorul decide din SPV | Lista ANAF nu are numărul facturii; o legare greșită ar marca altă factură drept trimisă, iar o reîncărcare ar dubla factura în SPV | Aprobat autonom (08.12.2026, I2) |
| 16 | Mesajele primite: `CompanyId` al evenimentelor `FacturaDescarcataSPV` și `MesajCumparatorSPV` vine din `IntegrationEvent`; mesajul trece în „Predat” când evenimentul intră în outbox (în aceeași tranzacție cu ZIP-ul), iar o eroare de descărcare îl lasă „Eroare la descărcare” până la rularea următoare. Alertele (sincronizare eșuată de 3 ori, mesaje nedescărcate) merg la rolul ADMIN al firmei; o cerere abandonată, și la utilizatorul care a validat documentul. Ecranul `i2-01` arată firma curentă (filtrul de firmă e schimbarea firmei curente) | Predarea e garantată de outbox, iar consumatorii sunt idempotenți; drepturile sunt pe firmă | Aprobat autonom (08.12.2026, I3) |
| 17 | `IDeclarationValidator.IsConfiguredAsync` în locul proprietății `IsConfigured` (setările Java și DUKIntegrator sunt în bază); validarea declarației e acțiunea separată „Validează cu DUKIntegrator” pe declarația generată (interogare: procesul extern rulează fără tranzacție, raportul și PDF-ul se salvează printr-o comandă), nu un pas al generării, iar depunerea nu cere validarea. Fișierele de lucru sunt într-un folder temporar per rulare, șters la sfârșit; codul formularului e doar litere și cifre. „Validează la ANAF” pe factură alege FCN pentru nota de credit UBL 381 și FACT1 altfel | Generarea și depunerea nu se blochează la clienții fără Java/DUKIntegrator; un proces extern nu ține tranzacția deschisă. C4 3.3 („XML-ul nevalidat nu se poate marca depus”) rămâne de confirmat | Aprobat autonom (08.12.2026, I4) |
| 18 | Facturile din SPV (I5) se citesc la cerere din ZIP-urile mesajelor descărcate, fără coloane noi: mesajele cu momentul ANAF de la o zi înainte de perioadă până la un an după ea, iar data emiterii din XML decide perioada; nota de credit are valorile negative. Finanțele potrivesc factura primită cu registrul de TVA (achizițiile cu data documentului cu cel mult un an înainte sau după perioadă) pe CIF-ul furnizorului fără `RO` și pe numărul fără spații, `-`, `/`, `.`, `_` și fără diferențe de majuscule. Factura emisă se potrivește pe număr cu mesajele `T`; se iau în calcul facturile din Vânzări ale perioadei către parteneri din România, neanulate. Fără nicio factură SPV în perioadă, lista emiselor lipsă rămâne goală. Cardul se încarcă la cerere și apare numai cu modulul Integrări | Nu există ZIP-uri vechi fără antet de recitit, iar comparația se face rar. Un furnizor scrie seria altfel decât contabilul. O firmă fără serviciul e-Factura ar vedea altfel toate facturile ca lipsă | Aprobat autonom (08.12.2026, I5) |
| 19 | e-Transport (I6): portul are `IsEnabledAsync(companyId)` în locul `IsConfigured` (serviciul e pe firmă, ca la e-Factura) și `ChangeVehicleAsync` (tipul 7); declarația primește numărul și data avizului (`documenteTransport` tip 30), iar locul din afara țării punctul de frontieră sau biroul vamal. XML-ul se construiește în tranzacția modulului sursă (fără HTTP). O declarație care nu poate pleca (data peste 3 zile, `55501`; date lipsă pentru schemă, `55502`, toate odată) e „Respinsă” pe loc, cu `ETransportRaspuns` cu eroarea, fără apel la ANAF. Fără transportator, organizatorul transportului e firma. Codul județului e codul SIRUTA al județului (Constanța 13, Bihor 5, București 40, Călărași 51, Giurgiu 52), după indicativul din Nucleu. `UitValidUntil` e ultima zi de folosire: data transportului plus 4 zile (14 la AIC, tip `10`); `data_exp_uit` al ANAF e prima zi expirată. Cantitățile, masele și valorile se scriu cu cel mult 2 zecimale, cum cere schema. Corecția pornește de la ultima notificare sau corecție prelucrată a UIT-ului (fișierul ei); corecția, ștergerea, confirmarea (`tipConfirmare` 10) și schimbarea vehiculului cer un UIT obținut prin integrare (`55503` altfel). Regula „o singură trimitere în curs pe document” (`55101`) e pe tipul cererii. O încărcare cu rezultat necunoscut nu se reia: cererea se abandonează cu mesajul de verificare în SPV, iar abandonul publică `ETransportRaspuns` cu eroarea. Operațiunile de la art. 2 pct. 9 lit. g) și j) din OUG 41/2022 (tot 15 zile) nu au încă un marcaj pe declarație | O a doua încărcare ar da un al doilea UIT; Sales are deja starea „Respinsă” pentru eroare; schema și exemplele ANAF sunt sursa structurii. Site-ul mfinante.gov.ro a refuzat conexiunea la 08.12.2026, deci XSD-ul și exemplele s-au luat dintr-o copie publică a fișierelor ANAF, iar formatul JSON din documentația publică a serviciilor: de confirmat pe pagina oficială | Aprobat autonom (08.12.2026, I6) |
| 15 | Portul e-Factura primește firma la `IsEnabledAsync` (serviciul e pe firmă și cere citirea din bază) și încercarea Vânzărilor la `SubmitAsync` (evenimentele de răspuns se aplică încercării care le-a cerut, nu ultimei); validarea facturii și a notei de credit trimite automat doar cu portul pornit, iar un XML cu probleme locale nu oprește validarea (factura rămâne „De trimis” și apare în problemele e-Factura). Cererile se iau cu `UPDATE TOP … READPAST` fără `ORDER BY` (o sortare ține blocate toate rândurile scadente până la commit); ZIP-urile SPV devin atașamente `.zip` ale Nucleului | Contractul din 6 nu avea firma și încercarea; ordinea cererilor nu e o cerință ANAF | Aprobat autonom (08.12.2026, I2) |
