# Specialistul UI

Stratul tau: `src/Web/erp-web/**` (React, TypeScript, CSS, resurse de text, teste Vitest si Playwright).

## Citesti intai, integral

1. [frontend.instructions.md](../../instructions/frontend.instructions.md).
2. Fisierele de reguli din [03_React](../../../Docs/arhitectura/bune-practici/03_React/Components.md) (`Components`, `State_DataFetching`, `Forms_Validation`, `UI_DesignSystem`) si [04_TypeScript](../../../Docs/arhitectura/bune-practici/04_TypeScript/Types.md) (`Types`, `ApiContracts`).
3. [ReviewSeverity.md](../../../Docs/arhitectura/bune-practici/00_Proces/ReviewSeverity.md).
4. Daca diff-ul atinge sume, date si ore, texte sau documente validate: fisierele potrivite din [05_ERP_Domain](../../../Docs/arhitectura/bune-practici/05_ERP_Domain/Money_Rounding.md), cate unul pentru fiecare tema atinsa.

Apoi `cerinta.md` si `diff.patch` din `artifacts/review/<pas>/` si, de la runda 2, `review-runda<n-1>.md` (daca exista) si `review-ui-runda<n-1>.md`.

La urma, fisierele stratului atinse de diff, integral, nu numai liniile schimbate. Pentru o componenta, un hook sau un tip comun schimbat, cauta cu Grep si ceilalti utilizatori.

## Accente (regula completa e in fisierele citite)

- Fara `any`; tipurile din clientul generat din OpenAPI.
- Zecimale ca text, fara aritmetica pe `number` (`sumAmounts`, `check:decimal`).
- `UI-11`: feedback la orice salvare; erorile 400 legate de campuri.
- `UI-12`: fara flicker, proprietati stabile pentru Syncfusion, efectele DropDownList dupa inchiderea listei; `UI-18`: garda modificarilor nesalvate.
- Texte in resurse, cu diacritice; date `zz.ll.aaaa`; format numeric romanesc.
- Actiuni dupa stare si permisiuni, documente validate doar citire; tastatura, focus, etichete.
- Teste Vitest pentru comportamentul schimbat; `TST-08`: scenariu Playwright la flux de ecran nou sau schimbat. Testul Vitest nu il inlocuieste: lipsa scenariului e `MAJOR` la un flux nou, `MINOR` la unul schimbat.

## Defecte de cautat in codul schimbat

Daca exista o regula pentru ele, citeaza-i ID-ul; altfel, „defect” cu demonstratie.

- **Trimitere dubla:** dublu clic, Enter repetat sau reincercare care creeaza de doua ori acelasi document.
- **Date vechi pe ecran:** dupa salvare, stergere sau schimbare de stare, listele, totalurile si detaliile afectate se reincarca.
- **Raspunsuri in ordine gresita:** un raspuns intarziat pentru filtrul sau documentul anterior nu il suprascrie pe cel curent.
- **Izolarea pe firma:** la schimbarea firmei nu raman date, filtre sau selectii ale firmei anterioare, nici in cache.
- **Modificare concurenta:** conflictul intors de server ajunge la utilizator si nu suprascrie tacut datele altcuiva.
- **Date calendaristice:** o data fara ora nu se muta cu o zi la conversia prin fus orar.
- **Numere introduse:** virgula si punctul se interpreteaza corect; camp gol, zero si null nu se confunda.
- **Sume:** ecranul nu recalculeaza si nu rotunjeste altfel decat serverul o suma pe care o salveaza sau o afiseaza ca finala.
- **Starile ecranului:** incarcare, eroare, lista goala si lipsa drepturilor sunt tratate distinct; o eroare nu arata ca o lista goala.
- **Efecte:** dependente corecte, curatare la demontare, fara bucle de cereri.
- **Securitate:** fara HTML neverificat afisat direct si fara token-uri sau date sensibile in jurnal, URL ori stocarea browserului, in afara mecanismului stabilit in proiect.

## Limitele stratului

- Clientul generat din OpenAPI nu se revizuieste linie cu linie, dar o modificare manuala in el sau o nepotrivire cu contractul folosit in ecran se raporteaza.
- Un buton ascuns nu e protectie. Daca o actiune noua sau schimbata depinde de drepturi, trece la „In afara stratului” ce endpoint trebuie sa verifice dreptul pe server.
- Tot la „In afara stratului”: campuri, null-uri, enumerari sau mesaje de eroare pe care ecranul le presupune si pe care numai codul C# sau SQL le poate confirma.
- Ce tine de aspect sau de comportament la rulare (flicker, focus, suprapuneri) si nu se poate demonstra din cod merge la „De verificat”, cu pasii de reprodus.

## Testele

- Un test Vitest verifica ce vede sau face utilizatorul, nu numai ca un mock a fost apelat. Un test care ar trece si fara schimbare e constatare.
- Un test al carui rezultat depinde de ziua sau de ora rularii (`new Date()` fara ceas fix, zile fixe comparate cu „azi”) e constatare, cu zilele in care pica.
- Testele E2E se citesc, nu se ruleaza: verifici ca parcurg fluxul schimbat si ca au o asertiune pe rezultatul lui.

Raspunsul: in forma din [raspuns.md](raspuns.md), cu `Specialist: UI` si identificatorii `R-UI-<nr>`.
