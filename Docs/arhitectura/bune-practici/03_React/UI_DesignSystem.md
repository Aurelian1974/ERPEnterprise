# Bune practici · Frontend React: temă vizuală (`UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: culori, suprafețe, contrast și temizarea componentelor, în `*.tsx`, foi de stil și paginile Razor `/account/*`.
- Versiune țintă: React 19, TypeScript 5.9, Syncfusion pentru React
- Reguli legate: documentul 10 (tokenii, harta zonelor, combinațiile permise), lucrul din tastatură (`UI-09`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „10” = [Interfață și temă vizuală](../../10-interfata-tema/INTERFATA_TEMA.md). Regulile au fost mutate pe 15.12.2026 din `FRONTEND_REACT.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie se adaugă la a doua parte a pasului T6 din [plan](../PLAN-STANDARDE.md).

## UI-13 — Orice culoare vine din tokenii temei, folosiți ca `var(--…)`
- Nivel: O
- Detalii: Orice culoare vine din tokenii definiți în 10, folosiți ca `var(--…)`. Hex, `rgb()`, `hsl()` sau nume de culoare scrise direct în `*.tsx`, în paginile Razor sau în foile de stil ale ecranelor sunt interzise; tokeni noi se adaugă numai în documentul 10 și în `theme/tokens.css`.
- Motiv: O culoare scrisă direct scapă de verificarea de contrast și de orice schimbare a temei.
- Sursă: DECIZIE-PROPRIE: tema vizuală, validată de Aurelian pe 20.11.2026
- Corect: `background: var(--navy-600)`
- Greșit: `background: #1b2a4a`, `color: rgb(20, 30, 60)`
- Verificare: manual la revizuire

## UI-14 — Fără fundal alb pe nicio suprafață
- Nivel: O
- Detalii: **Fără fundal alb** (decizia lui Aurelian, 20.11.2026): nicio suprafață — pagină, card, fișă, câmp, grilă, meniu, popup, fereastră de dialog, toast — nu folosește `#fff`, `#ffffff`, `white`, `#fefefe` sau `rgb(255,255,255)`. Albul rămâne permis numai ca text sau iconiță pe zonele închise (`--navy-600`…`--navy-900`). Regula e verificată automat de testul care citește foile de stil. Excepție aprobată de Aurelian (20.11.2026): fereastra installer-ului (`ErpSetup.exe`), care nu face parte din interfața ERP (10, secțiunea 9).
- Motiv: Hotărârea de temă din 20.11.2026: zonele se disting prin trepte de culoare din tokeni (`UI-15`), nu prin alb.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 20.11.2026
- Greșit: `background: #fff`, `background: white`, `rgb(255,255,255)` pe o suprafață
- Verificare: testul Vitest care citește foile de stil (`TST-10`)

## UI-15 — Zonele aplicației se diferențiază vizual după harta din documentul 10
- Nivel: O
- Detalii: Zonele aplicației se diferențiază vizual după harta din 10, secțiunea 4: antet și meniu lateral pale, cu o treaptă sub canvas și linie de separare (10, `T-05`), canvas pal, fișă mai deschisă decât canvasul, câmp mai deschis decât fișa, bară de filtre și antet de grilă mai închise. Fiecare modul își poartă accentul (10, secțiunea 5); două suprafețe vecine nu au niciodată aceeași treaptă fără o linie între ele.
- Motiv: Utilizatorul trebuie să vadă dintr-o privire unde sunt meniul, fișa, câmpul și grila.
- Sursă: DECIZIE-PROPRIE: tema vizuală, validată de Aurelian pe 20.11.2026
- Verificare: manual la revizuire

## UI-16 — Contrast WCAG 2.1 AA, verificat prin calcul, nu din ochi
- Nivel: O
- Detalii: Contrast WCAG 2.1 AA, verificat prin calcul, nu din ochi: text ≥4,5:1, conturul controalelor și limitele componentelor ≥3:1. Se folosesc numai combinațiile permise din 10, secțiunile 5 și 6. O stare (succes, avertizare, eroare) nu se transmite niciodată numai prin fundal: are obligatoriu bandă colorată și text sau iconiță în culoarea stării (WCAG 1.4.1).
- Motiv: Textul și controalele trebuie să se poată citi și cu vedere slabă sau pe un ecran prost.
- Sursă: DECIZIE-PROPRIE: tema vizuală, validată de Aurelian pe 20.11.2026
- Verificare: manual la revizuire

## UI-17 — Componentele Syncfusion se temizează într-un singur fișier, `theme/syncfusion.css`
- Nivel: O
- Detalii: Componentele Syncfusion se temizează într-un singur fișier, `theme/syncfusion.css`, prin variabilele temei. În ecrane nu se suprascriu clase `.e-*` și nu se folosește `!important`.
- Motiv: Suprascrierile împrăștiate prin ecrane se bat între ele și se rup la actualizarea bibliotecii.
- Sursă: DECIZIE-PROPRIE: tema vizuală, validată de Aurelian pe 20.11.2026
- Greșit: `.e-grid .e-headercell { … !important }` în foaia de stil a unui ecran
- Verificare: manual la revizuire
