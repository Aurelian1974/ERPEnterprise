# Bune practici · Măsurarea regulilor ESLint cu informații de tip (pasul T11)

Parte din [planul restructurării](PLAN-STANDARDE.md), pasul T11, 15.12.2026; răspunde la punctul B4 din [raportul bibliografiei React](RAPORT-BIBLIOGRAFIE-REACT.md) (decizia DS24). Măsurătoarea e făcută înaintea oricărei schimbări. Aurelian a ales varianta V2 și hook-ul fără tipuri (decizia DS27, aplicată: [jurnal](CHANGELOG.md#regulile-eslint-cu-informații-de-tip-din-15122026)). Nu e o parte cu reguli.

## 1. Cum s-a măsurat

- `typescript-eslint` 8.74.0, ESLint 10.16.0, cu o configurare temporară (ștearsă după rulare) care adaugă peste cea de azi `parserOptions.projectService` și seturile măsurate. `src/api/schema.d.ts` a rămas exclus.
- 589 de fișiere `.ts`/`.tsx` (aplicația, testele Vitest, `e2e`, configurările); nicio eroare de analiză, deci toate fișierele sunt acoperite de `tsconfig`.
- Două rulări: (a) `strict-type-checked` + `stylistic-type-checked`; (b) configurarea de azi (`strict`) + `recommended-type-checked`, punctul de pornire recomandat de `TSESLINT-CONFIGS`.
- Azi lint-ul trece fără nicio abatere, deci toate cifrele de mai jos sunt abateri noi.

## 2. Totaluri

| Set adăugat peste `strict` de azi | Reguli noi | Reguli cu abateri | Abateri | Reparabile cu `--fix` | Fișiere cu abateri |
| --- | --- | --- | --- | --- | --- |
| (b) `recommended-type-checked` | 23 | 9 | 151 | 48 | 80 |
| (a) `strict-type-checked` + `stylistic-type-checked` | 64 | 22 | 4.655 | 3.200 | 404 |

Din cele 4.655: 4.422 în aplicație, 158 în teste, 75 în `e2e`. 42 de reguli noi din (a) nu au nicio abatere (între ele `no-floating-promises`), deci s-ar putea activa fără nicio corectură.

| Durată (o singură rulare, pe mașina de dezvoltare) | Azi | Cu (b) | Cu (a) |
| --- | --- | --- | --- |
| `npm run lint`, tot proiectul | 30 s | 1 min 49 s | 4 min 18 s |
| Un fișier (`AgentsPage.tsx`), ca în hook-ul de după editare | 2,4 s | 6,5 s | nemăsurat |

## 3. Abaterile pe reguli, rularea (a)

| Set | Regulă (`@typescript-eslint/…`) | Abateri | `--fix` | Fișiere |
| --- | --- | --- | --- | --- |
| `recommended-type-checked` | `restrict-template-expressions` (cu opțiunile din `strict`: numerele în șabloane sunt refuzate) | 1.012 | 0 | 234 |
| | `no-unnecessary-type-assertion` | 66 | 48 | 39 |
| | `no-unsafe-return` | 50 | 0 | 27 |
| | `unbound-method` | 12 | 0 | 7 |
| | `no-unsafe-assignment` | 8 | 0 | 5 |
| | `await-thenable` | 4 | 0 | 2 |
| | `no-misused-promises` | 4 | 0 | 1 |
| | `no-redundant-type-constituents` | 3 | 0 | 3 |
| | `restrict-plus-operands` (cu opțiunile din `strict`) | 2 | 0 | 1 |
| | `no-base-to-string` | 2 | 0 | 2 |
| | `no-unsafe-member-access` | 2 | 0 | 1 |
| `strict-type-checked` | `no-confusing-void-expression` | 3.136 | 3.102 | 287 |
| | `no-unnecessary-condition` | 186 | 0 | 71 |
| | `no-unnecessary-type-conversion` | 46 | 0 | 20 |
| | `no-unnecessary-boolean-literal-compare` | 15 | 15 | 11 |
| | `no-deprecated` | 4 | 0 | 3 |
| | `no-unnecessary-template-expression` | 2 | 2 | 2 |
| `stylistic` | `consistent-type-definitions` | 11 | 11 | 9 |
| | `consistent-indexed-object-style` | 10 | 9 | 6 |
| `stylistic-type-checked` | `prefer-optional-chain` | 59 | 0 | 51 |
| | `non-nullable-type-assertion-style` | 13 | 13 | 7 |
| | `prefer-nullish-coalescing` | 8 | 0 | 7 |

Cu opțiunile implicite din `recommended-type-checked` (rularea b), `restrict-template-expressions` și `restrict-plus-operands` nu au nicio abatere; celelalte nouă reguli ale setului au aceleași cifre ca mai sus.

## 4. Ce arată cifrele

- 89% din abaterile rulării (a) vin din două reguli de formă: `no-confusing-void-expression` (3.136, aproape toate reparabile automat, dar în 287 de fișiere) și numerele în șabloane de text (1.012, manual).
- Regulile care pot ascunde defecte reale au puține abateri: `await-thenable` 4, `no-misused-promises` 4, `no-base-to-string` 2, `no-unsafe-*` 60, `unbound-method` 12, `no-deprecated` 4. Abaterile nu au fost citite una câte una; nu se știe câte sunt defecte și câte alarme false.
- `no-unnecessary-condition` (186, manual, 71 de fișiere) e singura regulă mare a cărei corectare cere judecată la fiecare loc.
- Costul permanent e timpul: lint-ul cu tipuri e de 3,5–8,5 ori mai lent pe tot proiectul și de aproape 3 ori pe un fișier; îl plătesc hook-ul de după fiecare editare, `pre-commit` și `ci-web.yml`. Duratele sunt dintr-o singură rulare fiecare.

## 5. Variantele (aleasă: V2, decizia DS27)

| Variantă | Ce se activează | Corecturi | Observații |
| --- | --- | --- | --- |
| V1 | Nimic; rămâne `strict` fără tipuri | 0 | Timpul de azi; regulile cu tipuri rămân nefolosite |
| V2 (recomandarea lui Claude) | `recommended-type-checked` peste `strict` de azi, plus din `strict-type-checked` regulile cu puține abateri: `no-deprecated`, `no-unnecessary-boolean-literal-compare`, `no-unnecessary-template-expression`, `no-unnecessary-type-conversion` | 218 (65 automat) | Prinde promisiunile și valorile `any` scăpate; lint-ul ajunge la circa 2 minute |
| V3 | V2 plus `no-unnecessary-condition` și `stylistic-type-checked` | 505 (98 automat) | 287 de corecturi în plus, din care 254 manuale |
| V4 | `strict-type-checked` + `stylistic-type-checked` întregi | 4.655 (3.200 automat) | Un diff de formă în 404 fișiere; lint-ul la peste 4 minute |

La orice variantă cu tipuri: regula `UI-01` (`04_TypeScript/Types.md`) își schimbă câmpul Verificare, deci activarea e o revizuire a regulii; corecturile sunt un pas cu cod, cu revizuirea agentului; de hotărât dacă hook-ul de după editare rămâne cu lint complet sau trece pe configurarea fără tipuri.

## 6. Măsurătoarea din 17.12.2026 (R11)

Refăcută pe 595 de fișiere, cu aceleași versiuni, peste V2. Aurelian a ales varianta B: numai regulile fără abateri și fără cost.

| Durata lint-ului cu V2 | Măsurat |
| --- | --- |
| Pre-commit, 1–5 fișiere (mediana commiturilor de interfață) | 7–9 s |
| Pre-commit, 20 de fișiere / 40 de fișiere | 12 s / 22 s |
| Tot proiectul, mașina de dezvoltare | 141–145 s |
| Tot proiectul, GitHub (4 rulări din 16–17.12.2026) | 160–256 s, din 4 min 32 s – 7 min ale întregului `ci-web.yml` |

| Grup de reguli neactivate la V2 | Abateri | Lint complet | Hotărâre |
| --- | --- | --- | --- |
| 28 de reguli (17 cu tipuri, 11 fără) | 0 | 144 s | Activate |
| `no-unsafe-enum-assignment`, `no-unsafe-class-instance-assignment` | 0 | circa 110 s în plus | Oprite, pentru durată |
| `no-unnecessary-condition` | 185, niciuna reparabilă automat | | Oprită: cere și ștergerea unor protecții necesare (exemplu: mesajul „nicio rulare” de la concordanța stocurilor, unde serverul poate răspunde gol, dar tipul generat nu o spune) |
| `prefer-optional-chain` 58, `prefer-nullish-coalescing` 17, `non-nullable-type-assertion-style` 13, `consistent-type-definitions` 11, `consistent-indexed-object-style` 8 | 107 | | Oprite: țin de formă |
| `no-confusing-void-expression` 3.160, `restrict-template-expressions` 1.023 și `restrict-plus-operands` 2, cu opțiunile din `strict` | 4.185 | 264 s, cu toate grupurile | Oprite: țin de formă |

Abaterile au fost citite numai în parte; printre cele citite nu era nicio greșeală reală.
