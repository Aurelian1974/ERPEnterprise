# Bune practici · Frontend React și TypeScript (`UI-`)

Parte din [Bune practici](BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo. Se citește la cod TypeScript/React, CSS și pagini Razor din `src/Web/erp-web` și `/account/*`. Reguli legate: backend (`NET-10` în [endpoint-uri](02_CSharp/Api_Endpoints.md), `NET-11` în [erori](02_CSharp/ErrorHandling_Logging.md)), [securitate](02_CSharp/Security.md) (`SEC-01`).

Trimiteri scurte: „02.01” = [Nucleu](../02-module-principale/01-nucleu/NUCLEU.md); „10” = [Interfață și temă vizuală](../10-interfata-tema/INTERFATA_TEMA.md).

## 1. Structură, date și formulare

| ID | Nivel | Regulă |
| --- | --- | --- |
| `UI-01` | O | TypeScript cu `strict: true`; fără `any` (în loc: `unknown` și verificare). ESLint și Prettier cu configurare comună (`eslint.config.js`, `.prettierrc.json`), rulate în CI și în hook-ul pre-commit; formatarea se face cu `npm run format`, nu de mână. |
| `UI-02` | O | Organizare pe module și funcționalități, oglindă a backend-ului: un folder per modul sau zonă în `src/` (`src/purchasing`, `src/partners`, `src/items`); componentele comune (câmpuri, notificări, gardă de modificări) în `src/components`, clientul API în `src/api`, formatarea în `src/format`. Un modul nelicențiat nu apare în meniu și nu se încarcă (lazy loading pe modul). |
| `UI-03` | O | Datele de pe server prin TanStack Query (cache, reîncărcare, invalidare după comenzi); fără copii ale datelor de server în stare globală. Tipurile API se generează din contractul OpenAPI (`src/api/schema.d.ts`), nu se scriu de mână; după o schimbare de contract se regenerează. |
| `UI-04` | O | Formulare cu React Hook Form și Zod. Validarea din interfață e doar pentru confort; regula adevărată e pe server (`NET-11`), iar erorile 400 de la server se afișează pe câmpul corespunzător. |
| `UI-05` | O | Sume, prețuri, cantități: nu se calculează în JavaScript cu `number`. Totalurile afișate în timpul editării vin de la server (endpoint de calcul) sau dintr-o bibliotecă zecimală (`decimal.js`) cu aceleași reguli de rotunjire; valoarea salvată e mereu cea calculată de server. Valorile circulă în JSON ca string. |
| `UI-06` | O | Format românesc la afișare: `1.234,567890` (zecimale după politica de precizie), date `zz.ll.aaaa`, fus orar Europe/Bucharest. Toate textele prin fișierul de traduceri (`src/i18n/ro.ts`, română implicit), nu scrise direct în componente. |
| `UI-07` | O | Fiecare buton de acțiune se ascunde sau se dezactivează după permisiunile utilizatorului (din `/api/me/permissions`), dar serverul verifică oricum (02.01, pipeline). |
| `UI-10` | R | Grilele mari folosesc paginare pe server sau virtualizare; nicio listă nu încarcă toate înregistrările în browser. |

## 2. Comportamentul ecranelor

| ID | Nivel | Regulă |
| --- | --- | --- |
| `UI-08` | O | Ecranele urmează același tipar (P10): listă cu filtre → fișă cu tab-uri → istoric. Documentele validate se deschid doar în citire; acțiunile disponibile depind de stare. |
| `UI-09` | R | Utilizabil complet din tastatură pe ecranele de introducere masivă (facturi, recepții, note contabile): Enter/Tab între câmpuri, scurtături pentru salvare și linie nouă; etichete asociate fiecărui câmp. Contrastul: `UI-16`. |
| `UI-11` | O | Fiecare salvare, în orice ecran, dă feedback vizibil: notificare de succes după reușită (componenta comună `Notifier`, Toast Syncfusion, anunțată și prin `role="status"`); la eșec, notificare de eroare plus erorile pe câmp (`UI-04`). Nicio salvare nu se termină „în tăcere” (decizia lui Aurelian, 15.11.2026). |
| `UI-12` | O | Fără flicker la reîncărcarea datelor (interzis, decizia lui Aurelian, 15.11.2026): după o salvare sau o reîncărcare, ecranul nu se golește, nu trece prin „Se încarcă…” și nu redesenează componentele ale căror date nu s-au schimbat. Componentele Syncfusion primesc proprietăți stabile (date memorate, șabloane și handler-e create o singură dată); selecția, nodurile strânse și poziția rămân după reîncărcare. Efectele unei alegeri dintr-un DropDownList care re-randează componenta se aplică după ce lista a fost scoasă din pagină, nu în `select`/`close`, altfel lista rămâne blocată deschisă (precizare, 15.12.2026). |
| `UI-18` | O | Modificările nesalvate dintr-o fișă nu se pierd fără confirmare (decizia lui Aurelian, 20.11.2026): nici la schimbarea tab-ului, a înregistrării alese, a ecranului sau a firmei curente, nici la reîmprospătarea sau închiderea paginii. Tab-urile unei fișe nu se demontează la schimbare, iar orice altă ieșire trece prin garda comună `UnsavedChanges` („Rămân” e alegerea implicită). După o salvare reușită formularul nu mai are modificări, deci garda nu se declanșează. |

## 3. Temă vizuală (detalii în 10)

| ID | Nivel | Regulă |
| --- | --- | --- |
| `UI-13` | O | Orice culoare vine din tokenii definiți în 10, folosiți ca `var(--…)`. Hex, `rgb()`, `hsl()` sau nume de culoare scrise direct în `*.tsx`, în paginile Razor sau în foile de stil ale ecranelor sunt interzise; tokeni noi se adaugă numai în documentul 10 și în `theme/tokens.css`. |
| `UI-14` | O | **Fără fundal alb** (decizia lui Aurelian, 20.11.2026): nicio suprafață — pagină, card, fișă, câmp, grilă, meniu, popup, fereastră de dialog, toast — nu folosește `#fff`, `#ffffff`, `white`, `#fefefe` sau `rgb(255,255,255)`. Albul rămâne permis numai ca text sau iconiță pe zonele închise (`--navy-600`…`--navy-900`). Regula e verificată automat de testul care citește foile de stil. Excepție aprobată de Aurelian (20.11.2026): fereastra installer-ului (`ErpSetup.exe`), care nu face parte din interfața ERP (10, secțiunea 9). |
| `UI-15` | O | Zonele aplicației se diferențiază vizual după harta din 10, secțiunea 4: antet și meniu lateral pale, cu o treaptă sub canvas și linie de separare (10, `T-05`), canvas pal, fișă mai deschisă decât canvasul, câmp mai deschis decât fișa, bară de filtre și antet de grilă mai închise. Fiecare modul își poartă accentul (10, secțiunea 5); două suprafețe vecine nu au niciodată aceeași treaptă fără o linie între ele. |
| `UI-16` | O | Contrast WCAG 2.1 AA, verificat prin calcul, nu din ochi: text ≥4,5:1, conturul controalelor și limitele componentelor ≥3:1. Se folosesc numai combinațiile permise din 10, secțiunile 5 și 6. O stare (succes, avertizare, eroare) nu se transmite niciodată numai prin fundal: are obligatoriu bandă colorată și text sau iconiță în culoarea stării (WCAG 1.4.1). |
| `UI-17` | O | Componentele Syncfusion se temizează într-un singur fișier, `theme/syncfusion.css`, prin variabilele temei. În ecrane nu se suprascriu clase `.e-*` și nu se folosește `!important`. |
