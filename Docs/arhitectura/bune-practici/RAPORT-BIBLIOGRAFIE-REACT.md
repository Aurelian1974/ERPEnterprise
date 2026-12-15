# Bune practici · Raportul bibliografiei React și TypeScript (pasul T6)

Parte din [planul restructurării](PLAN-STANDARDE.md), pasul T6, 15.12.2026. Confruntă regulile `UI` din [03_React](03_React/Components.md), [04_TypeScript](04_TypeScript/Types.md) și [05_ERP_Domain](05_ERP_Domain/Money_Rounding.md) cu sursele deschise din [SURSE.md](SURSE.md) și cu codul din `src/Web/erp-web/src`. Nu e o parte cu reguli: se retrage când deciziile din secțiunile 3–6 sunt luate. **Stare: închis.** Confirmările (secțiunea 2) sunt aplicate; punctele din secțiunile 3–6 au fost aprobate de Aurelian pe 15.12.2026 cu recomandările de mai jos și sunt aplicate (decizia DS24; schimbările pe reguli, în [jurnal](CHANGELOG.md#modificări-după-bibliografia-react-din-15122026)). După aplicare au rămas 3 dezactivări ESLint, toate cu motiv: cele 5 de la `useMemo` au dispărut prin scoaterea funcțiilor din componentă.

## 1. Ce s-a citit

| Sursă | Cât | Observații |
| --- | --- | --- |
| `REACT-EFFECT` | Integral, textul paginii | Din exercițiile de la sfârșit, codul din ferestrele interactive a fost citit numai la început (primele rânduri ale fiecărui fișier); explicațiile soluțiilor, integral |
| `TKDODO-QUERY` | Integral | Numai primul articol al seriei; celelalte 32 (mutații, chei, formulare) nu sunt în bibliografie și nu au fost citite |
| `TSESLINT-CONFIGS` | Integral | Listele de reguli ale fiecărei configurări sunt în codul sursă al pachetului, necitit |

Verificările în cod sunt făcute pe fișierele `.ts` și `.tsx` din `src/Web/erp-web/src`, fără teste și fără `schema.d.ts`.

## 2. Confirmări (aplicate: câmpul „Sursă” completat)

| Regulă | Sursă | Ce spune sursa |
| --- | --- | --- |
| `UI-03a` | `TKDODO-QUERY`, „Client State vs. Server State”, „Keep server and client state separate” | Datele serverului nu sunt ale aplicației: se țin în cache-ul bibliotecii, nu se copiază în starea locală sau globală, altfel copia nu mai primește actualizările |
| `UI-01` | `TSESLINT-CONFIGS`, „Recommended Configurations”, „Formatting” | Configurările comune ca punct de pornire; `no-explicit-any` e în cea recomandată; formatarea cu Prettier, nu cu reguli ESLint. `strict: true` din compilator rămâne decizie proprie |

În acord cu sursele, fără a fi numite de ele (sursa rămâne decizia proprie): `UI-12` (`TKDODO-QUERY`: reîncărcarea în fundal arată datele vechi, fără indicator de încărcare; în cod, 237 de interogări păstrează datele anterioare cu `placeholderData`) și `UI-04` (`TKDODO-QUERY`: datele unui formular se iau o dată și nu se mai suprascriu la reîncărcare; la noi `refetchOnWindowFocus` e oprit, iar formularul se repornește numai la altă înregistrare sau altă versiune).

Starea codului față de celelalte sfaturi, pentru care nu avem reguli:

- `REACT-EFFECT`: nicio valoare derivată ținută în stare și actualizată din efect; abonările la surse externe folosesc `useSyncExternalStore` (7 locuri: firma curentă, nodul, garda de modificări); niciun apel `fetch` în afara `src/api`.
- `TKDODO-QUERY`: 653 din 897 de chei vin din fabrica de chei a modulului (`orgKeys`, `partnerKeys`); toate cele 22 de apeluri `setQueryData` scriu răspunsul serverului după o salvare, nu stare locală; 403 din 555 de apeluri `useQuery` sunt în hook-uri proprii, în fișierele `.ts` ale modulelor.
- `TSESLINT-CONFIGS`: configurarea `strict` nu e stabilă între versiuni, dar versiunile sunt fixate exact în `package.json`; niciun `any`, niciun `@ts-ignore` în cod.

## 3. Unde sursa spune altceva decât practica

| Nr. | Practica din cod | Sursa | Recomandarea lui Claude |
| --- | --- | --- | --- |
| B1 | 23 de formulare se repornesc la schimbarea înregistrării printr-un efect: `useEffect(() => form.reset(defaults), [id, rowVersion])`, fiecare cu `eslint-disable-line react-hooks/exhaustive-deps` fără motiv | `REACT-EFFECT`, „Resetting all state when a prop changes”: starea se repornește dând componentei alt `key`, nu dintr-un efect | Practica rămâne: un `key` nou demontează formularul cu tot cu componentele Syncfusion, adică exact redesenarea interzisă de `UI-12`, și ar reporni fișa după fiecare salvare. De strâns într-un singur hook comun (`useFormReset`), cu o singură dezactivare ESLint, cu motiv; cele 23 de comentarii dispar |
| B2 | 12 efecte ajustează un câmp după altul (`form.setValue` când se schimbă o valoare urmărită): un serviciu nu ține stoc, județul urmează țara, TVA la încasare urmează plătitorul de TVA | `REACT-EFFECT`, „Chains of computations”, „Adjusting some state when a prop changes”: ajustarea se face în handler-ul evenimentului care a produs schimbarea | Fără rescriere acum: regulile merg și sunt acoperite de teste, iar unele câmpuri se schimbă din mai multe locuri (alegere, import ANAF, repornirea formularului). Codul nou pune ajustarea în handler-ul câmpului (propunerea P1) |
| B3 | 152 din 555 de apeluri `useQuery` sunt direct în componente (cele mai multe în Finanțe: `DeclarationsPages`, `ReportsPages`) | `TKDODO-QUERY`, „Create custom hooks”: un hook propriu chiar și pentru un singur `useQuery` | Fără rescriere; codul nou urmează obiceiul majoritar (hook în fișierul API al modulului). Fără regulă |
| B4 | ESLint folosește configurarea `strict`, fără reguli cu informații de tip și fără `stylistic` | `TSESLINT-CONFIGS`: pentru un proiect cu tipuri, punctul de pornire e `recommended-type-checked` plus `stylistic-type-checked`; `strict` numai pentru echipe experimentate | Hotărârea se ia la pasul T11, care măsoară deja `strict-type-checked`; propun ca măsurătoarea să cuprindă și `stylistic-type-checked` |

## 4. Unde codul contrazice regula

| Nr. | Regulă | Constatare | Recomandarea lui Claude |
| --- | --- | --- | --- |
| C1 | `UI-03a` (O) | 5 liste de căutare își iau datele de pe server dintr-un efect, cu stare locală, nu prin TanStack Query: `SearchSelectField.tsx:34`, `LotPickers.tsx:45`, `ItemCatalogTabs.tsx:153`, `CityField.tsx:82`, `AgentsPage.tsx:153`. Toate ignoră răspunsurile întârziate, cum cere `REACT-EFFECT` („Fetching data”), deci nu au defectul de ordine, dar nu au cache și nu se invalidează | De trecut pe `useQuery` cu textul căutat în cheie; primul (`SearchSelectField`) e componenta comună, deci acoperă cele mai multe ecrane |
| C2 | — (reutilizare) | Același hook de întârziere a tastării (`useDebounced`) e scris de trei ori: `AssetsPage.tsx:41`, `ItemsPage.tsx:55`, `PartnersPage.tsx:41` | Un singur hook în `src/components` |

## 5. Forma excepției pentru regulile ESLint

Rămas din T2: 30 de comentarii `eslint-disable`, toate pentru `react-hooks/exhaustive-deps`; 28 nu au motiv, 2 au. Din cele 28, 23 sunt repornirile de formulare din B1, iar 5 stau pe liste memorate cu `useMemo` care folosesc o funcție locală (`CashDocumentPage.tsx:352`–`353`, `TreasuryAccountsPage.tsx:445`–`447`).

Propunere: `// eslint-disable-next-line <regulă> -- <motiv>` (forma cu descriere a lui ESLint), pe rândul dinaintea codului; fără `eslint-disable` pe tot fișierul. Verificare automată: un script mic lângă `check:decimal` (`npm run check:disable`), rulat în `ci-web.yml` și în hook-ul pre-commit, care refuză o dezactivare fără `--` și motiv; fără dependență nouă. După hook-ul comun din B1 rămân 8 dezactivări: una în hook și 2 existente, cu motiv, plus cele 5 de la `useMemo`, care primesc motiv sau dispar dacă funcția locală intră în lista de dependențe.

## 6. Reguli noi propuse

| Nr. | Regulă propusă | Nivel | Sursă | Starea codului |
| --- | --- | --- | --- | --- |
| P1 | Un efect se scrie numai pentru sincronizarea cu ceva din afara React (DOM, temporizatoare, evenimente ale browserului, o componentă Syncfusion). Valorile derivate se calculează la randare; logica unui eveniment stă în handler-ul lui | R | `REACT-EFFECT` | 66 de efecte: 23 repornesc formulare (B1), 12 ajustează câmpuri (B2), 5 citesc date (C1), restul sunt sincronizări |
| P2 | Cheia unei interogări cuprinde toate valorile de care depinde funcția ei și vine din fabrica de chei a modulului | R | `TKDODO-QUERY`, „Treat the query key like a dependency array” | 653 din 897 de chei vin din fabrici; restul sunt scrise pe loc |
| P3 | `setQueryData` se folosește numai cu răspunsul serverului după o salvare, niciodată ca stare locală | R | `TKDODO-QUERY`, „Don't use the queryCache as a local state manager” | Conform (22 din 22) |

## 7. Reguli pe care sursele citite nu le ating

Rămân decizii proprii: organizarea pe module (`UI-02`), tastatura (`UI-09`), formularele și permisiunile (`UI-04`, `UI-07`, `UI-11`, `UI-18`), grilele mari (`UI-10`), tema și contrastul (`UI-13`–`UI-17`; WAI-ARIA și WCAG nu sunt deschise în bibliografie), tipurile generate (`UI-03b`), banii, formatul și tiparul ecranelor (`UI-05`, `UI-06`, `UI-08`). Mutațiile (numai 19 `useMutation`, restul salvărilor sunt apeluri directe urmate de `invalidateQueries`) țin de un articol al seriei TkDodo care nu e în bibliografie.
