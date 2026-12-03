# CFG-02 — Licență (`/admin/config/licenta`)

Fișiere FE: [LicenseTab.tsx](../../../src/Web/erp-web/src/config/LicenseTab.tsx), [licenseApi.ts](../../../src/Web/erp-web/src/config/licenseApi.ts).
BE: [LicenseFeature.cs](../../../src/Modules/Core/Erp.Core.Application/Licensing/LicenseFeature.cs), [LicenseStore.cs](../../../src/Modules/Core/Erp.Core.Infrastructure/Licensing/LicenseStore.cs), [LicenseInfo.cs](../../../src/Modules/Core/Erp.Core.Infrastructure/Licensing/LicenseInfo.cs), [LicenseRefresher.cs](../../../src/Modules/Core/Erp.Core.Infrastructure/Licensing/LicenseRefresher.cs).
SQL: `core.usp_InstallationLicense_Save`, `core.usp_InstallationLicense_List`, `core.usp_InstallationLicense_Usage` (nouă). Macheta 07j (Nucleu); 08, 4.1–4.4.

## Analiză

- Modulele licențiate, limitele, licența activă (client, CUI-uri, cod, valabilitate, actualizări), încărcarea unui fișier `.lic` și istoricul. Datele sunt la nivelul instalării (fără `CompanyId`); dreptul `Core.License.Manage`; încărcarea e permisă și în doar-citire.
- BE: aceleași verificări ca la instalare (semnătură, produs, expirare) plus refuzul unei licențe mai vechi (409); audit fără fișier; cache-ul se reîncarcă după tranzacție (`RequestRefresh`).
- SQL: aceeași licență salvată de două ori nu dublează rândul (`UPDLOCK, HOLDLOCK`); istoricul fără fișiere.
- **Defect:** răspunsul la încărcare raporta mereu starea „Validă”, și pentru o licență care expiră în mai puțin de 30 de zile.
- Fișierul se decoda înainte de verificarea dimensiunii (o cerere mare se aloca de două ori), iar un `fileBase64` lipsă ajungea la eroare 500.
- Macheta arată consumul („Utilizatori activi 86 din 100”, „Firme (CUI) 4 din 5”, avertizare de la 90%); ecranul arăta doar limitele.

## Corecții și îmbunătățiri

- [x] BE: starea din răspunsul la încărcare se calculează pentru licența nouă (`LicenseStates`, mutat din Infrastructure în Application, aceeași regulă 30 / 15 zile).
- [x] BE: textul Base64 gol sau mai lung decât corespunde celor 128 KiB e refuzat pe câmp înainte de decodare.
- [x] SQL + BE: `core.usp_InstallationLicense_Usage` — utilizatorii activi (fără conturile de sistem, ca la limita din `usp_User_Save`) și firmele active; în `LicenseDto` ca `activeUsers` / `activeCompanies` (contract OpenAPI și `schema.d.ts` actualizate).
- [x] FE: limitele ca „X din Y” pentru utilizatori și firme (CUI); avertizare de la 90% din utilizatori. Casele POS și angajații în salarizare rămân ca limită: modulele lor nu sunt implementate.
- [x] FE: eroarea de încărcare cu `LoadError` și „Reîncearcă”; un fișier peste 128 KiB e refuzat în browser, fără trimitere; eroarea neașteptată la încărcare e „nesalvat”, nu „eroare de încărcare”; antetele tabelului cu `scope="col"`.
- [x] Teste: BE — `Uploaded_license_reports_its_own_state_and_the_usage`, `Oversized_file_is_refused_before_decoding`; SQL — consumul în `Same_license_saved_twice_keeps_one_row_and_a_new_one_becomes_current`; FE — „X din Y”, avertizarea de la 90%, „Reîncearcă”, fișierul prea mare.

## Rămas (nemodificat)

- Reîncărcarea cache-ului după încărcare așteaptă 1 s ca tranzacția să se termine; dacă durează mai mult, modulele noi apar la următoarea verificare (5 min). Pipeline-ul nu are un punct „după commit”; de reluat dacă se adaugă.

## Verificare

- SQL + BE (`ERP_TEST_SQL_SERVER=Valeria`): toată suita `Erp.Core.Tests` — 217 teste trec. `Erp.Host` compilează fără erori (copierea în `bin` a fost blocată de Host-ul pornit).
- FE: toată suita — 297 de teste trec; `tsc -b` și `eslint` fără erori.
- Contractul OpenAPI: `LicenseDto` are în plus `activeUsers` și `activeCompanies` (actualizat manual în `openapi/erp-api.json` și `src/api/schema.d.ts`; Host-ul pornit rula versiunea veche).
