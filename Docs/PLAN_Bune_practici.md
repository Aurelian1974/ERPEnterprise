# Plan de implementare: standarde de bune practici și code review pentru agenți

Document de lucru pentru Claude Code. Pune-l în rădăcina repo-ului ERP și execută-l fază cu fază.

## 1. Scop

Repo-ul acesta este un ERP dezvoltat de un singur om (Aurelian), cu ajutorul agenților AI
(Claude Code, GitHub Copilot). Vrem trei lucruri:

1. Un set de standarde scrise (`Bune_practici/`) pe care agenții le citesc când lucrează.
2. Un flux în care fiecare pas de lucru are o cerință scrisă și este verificat de un agent
   reviewer separat înainte să fie considerat încheiat.
3. Reguli aplicate automat de build și lint oriunde se poate, pentru că un agent poate
   ignora un text, dar nu un build picat.

Standardele trebuie să descrie convențiile reale ale acestui proiect, nu sfaturi generice.
O regulă pe care codul existent o încalcă peste tot, fără plan de corectare, nu ajută.

## 2. Cum lucrezi cu acest plan

- Lucrează pe un branch nou: `standarde-bune-practici`.
- Execută o singură fază, fă commit, apoi oprește-te și raportează. Aurelian aprobă
  înainte de faza următoare.
- Nu modifica cod de aplicație în fazele 0–6. Atingi doar documentație și configurare.
- Când nu știi ceva despre proiect, caută în cod. Când codul nu răspunde, întreabă.
  Nu presupune.
- Scrie în română textul regulilor. Identificatorii, numele de fișiere și exemplele de cod
  rămân cum sunt în proiect.

### Trei interdicții care contează

1. **Nu inventa surse.** În `SURSE.md` intră doar surse din secțiunea 6 sau surse pe care
   le-ai deschis și citit în sesiunea curentă. Un titlu sau un URL scris din memorie este
   interzis. Dacă nu poți deschide o sursă, marcheaz-o `NEVERIFICAT`.
2. **Nu inventa reguli de domeniu.** Pentru `05_ERP_Domain` (rotunjiri, numerotare,
   fiscal, audit) regulile vin din cod, din legislație citită efectiv sau de la Aurelian.
   Ce deduci din cod marchezi `DE CONFIRMAT` și îi pui întrebarea. El are 20+ ani de
   experiență pe SQL Server și fiscalitate românească; pe aceste teme decide el.
3. **Nu umple fișiere.** Un fișier de standarde cu trei reguli reale e mai bun decât unul
   cu douăzeci generice. Dacă pentru un fișier nu există reguli specifice proiectului,
   lasă-l necreat și spune asta în raport.

## 3. Structura finală

```
<repo>/
  AGENTS.md                          ← singurul fișier cu conținut pentru agenți
  CLAUDE.md                          ← o singură linie: @AGENTS.md
  .editorconfig
  Directory.Build.props
  eslint.config.js
  tsconfig.json
  .github/
    instructions/
      sql.instructions.md            ← applyTo: "**/*.sql"
      csharp.instructions.md         ← applyTo: "**/*.cs"
      frontend.instructions.md       ← applyTo: "**/*.ts,**/*.tsx"
  .claude/
    settings.json                    ← hooks + permisiuni
    agents/
      code-reviewer.md               ← tools: Read, Grep, Glob
    rules/
      sql.md, csharp.md, frontend.md ← cu frontmatter `paths`
  tools/
    pregateste-review.ps1            ← scrie diff.patch și verificari.log
  Pasi/
    NNN_nume-pas/
      cerinta.md
      diff.patch
      verificari.log
      review.md
  Bune_practici/
    README.md                        ← index: fișier → când se citește; prefixele de ID
    SURSE.md
    CHANGELOG.md
    _SABLON.md
    00_Proces/
      StepDefinition.md
      DefinitionOfDone.md
      CodeReview.md
      ReviewSeverity.md
      ReviewReport.md
      Exceptii.md
      AgentBoundaries.md
    01_SQLServer/
      DatabaseDesign.md
      IndexingStandard.md
      TSQLCoding.md
      StoredProcedures.md
      Transactions_ErrorHandling.md
      Migrations.md
      Security.md
    02_CSharp/
      Architecture.md
      Async.md
      DataAccess.md
      Api_Endpoints.md
      ErrorHandling_Logging.md
      Security.md
      Testing.md
    03_React/
      Components.md
      State_DataFetching.md
      Forms_Validation.md
      UI_DesignSystem.md
    04_TypeScript/
      Types.md
      ApiContracts.md
    05_ERP_Domain/
      Money_Rounding.md
      Fiscal_eFactura_SAFT.md
      Audit_Trail.md
      Document_Numbering.md
      Posting_Immutability.md
      Concurrency.md
      Localization.md
```

Note despre structură:

- Nu crea `.github/copilot-instructions.md`. Copilot citește `AGENTS.md` direct, iar două
  fișiere la rădăcină înseamnă reguli aplicate de două ori. Dacă fișierul există deja,
  vezi Faza 0.
- Nu pune `AGENTS.md` în subfoldere. Cel mai apropiat de fișierul editat are prioritate
  și l-ar ascunde pe cel din rădăcină.
- `@`-importurile nu funcționează în `*.instructions.md`. Acolo scrii instrucțiunea în
  clar: „Înainte să modifici un index, citește `Bune_practici/01_SQLServer/IndexingStandard.md`".
- `AGENTS.md` conține indexul, nu conținutul standardelor. Dacă imporți toate fișierele,
  fiecare sesiune încarcă tot în context.

## 4. Formate

### 4.1 Fișier de standarde (`_SABLON.md`)

```
# <Titlu>
Se aplică la: <tipuri de fișiere / situații>
Versiune țintă: <ex. SQL Server 2022, .NET 9, React 19>

## SQL-IDX-003 — <enunțul regulii, o propoziție>
Nivel: OBLIGATORIU | RECOMANDAT
Motiv: <o propoziție>
Sursă: <ID din SURSE.md> | DECIZIE-PROPRIE: <motiv>
Corect:   <exemplu scurt, din proiect dacă există>
Greșit:   <exemplu scurt>
Verificare: <analizor / regulă ESLint / query / manual la review>
```

Constrângeri: maximum 150 de linii pe fișier; ID-urile au forma `<ARIE>-<SUBIECT>-<NNN>`
și nu se refolosesc niciodată; prefixele se înregistrează în `README.md`.

### 4.2 Intrare în `SURSE.md`

```
ID:            SOMMARSKOG-ERR
Titlu:         Error and Transaction Handling in SQL Server
Autor:         Erland Sommarskog
URL:           https://sommarskog.se/error_handling/Part1.html
Autoritate:    3
Verificat la:  2026-12-15
```

Niveluri de autoritate: 1 legislație și specificații oficiale; 2 documentația
producătorului; 3 autori recunoscuți; 4 decizie proprie. La conflict câștigă nivelul mai
mic ca număr, cu excepția unei decizii proprii documentate explicit.

### 4.3 Cerința unui pas (`Pasi/NNN_nume/cerinta.md`)

```
# Pas NNN — <titlu>
Ce se face: <2–5 propoziții>
Criterii de acceptare:
  - <verificabil>
În afara scopului:
  - <ce NU se atinge>
Fișiere/zone vizate: <orientativ>
```

### 4.4 Raportul de review (`Pasi/NNN_nume/review.md`)

```
Verdict: APROBAT | RESPINS
Runda: 1 | 2

## Constatări
- [BLOCANT] <fișier>:<linie> — <ID regulă sau „bug"> — <ce e greșit> — <corecție propusă>
- [MAJOR]   ...
- [MINOR]   ...
```

Reguli ale review-ului:

- Nicio constatare fără ID de regulă citat sau fără un bug concret demonstrat.
  „Nicio constatare" este un rezultat valid.
- Verdict RESPINS dacă există cel puțin o constatare BLOCANT sau MAJOR.
- Reviewer-ul nu repară nimic. După două runde RESPINS, pasul se oprește și ajunge la Aurelian.
- Ordinea verificărilor: (1) `verificari.log` arată build, teste și lint trecute, altfel
  stop; (2) s-a făcut ce cerea `cerinta.md`, și nimic în plus; (3) regulile din
  `Bune_practici` pentru tipurile de fișiere atinse; (4) riscuri ERP: tranzacții, sume,
  migrări, securitate.

## 5. Fazele

### Faza 0 — Inventar (nu creezi nimic în afară de raport)

1. Identifică stack-ul real: versiuni .NET, SQL Server, React, TypeScript; biblioteca de
   acces la date; unealta de migrări; bibliotecile de formulare, validare, data fetching;
   framework-ul de teste; comenzile de build, test și lint.
2. Inventariază toate instrucțiunile existente pentru agenți: `.github/copilot-instructions.md`,
   `.github/instructions/`, `.github/agents/`, skills, prompts, `CLAUDE.md`, `AGENTS.md`,
   `.claude/`, `.cursor/`. Pentru fiecare: ce conține și dacă rămâne, se mută în
   `Bune_practici/` sau se șterge.
3. Extrage convențiile deja vizibile în cod: denumiri de tabele, coloane, proceduri;
   tipuri folosite pentru sume; tiparul de tratare a erorilor în proceduri; structura
   proiectelor C#; structura componentelor React.
4. Notează inconsecvențele (aceeași problemă rezolvată în două feluri).

Livrabil: `Pasi/000_inventar/raport.md` cu cele patru secțiuni și o listă de întrebări
pentru Aurelian. **Oprește-te aici.**

### Faza 1 — Fundația

Creează `Bune_practici/_SABLON.md`, `SURSE.md` (cu sursele din secțiunea 6, fiecare
redeschisă și cu data verificării de azi), `CHANGELOG.md`, `README.md` (schelet de index
și tabel de prefixe).

### Faza 2 — `00_Proces`

Scrie cele șapte fișiere. Conținutul esențial e în secțiunile 4.3, 4.4 și mai jos:

- `Exceptii.md`: o derogare se face cu un comentariu în cod de forma
  `EXCEPTIE <ID-regulă>: <motiv>`. Reviewer-ul acceptă excepția dacă motivul e concret
  și o listează în raport ca MINOR informativ.
- `AgentBoundaries.md`: agenții nu modifică `Bune_practici/`, `AGENTS.md`, `.claude/`,
  `tools/`; nu rulează migrări sau SQL distructiv pe altă bază decât cea de dezvoltare;
  nu adaugă pachete NuGet sau npm fără aprobare; nu citesc și nu scriu fișiere cu secrete;
  nu fac `git push` și nu rescriu istoricul.

### Faza 3 — `05_ERP_Domain`

Pentru fiecare fișier: extrage din cod ce se face azi, formulează reguli candidate,
marchează-le `DE CONFIRMAT` și pune întrebările. Nu finaliza niciun fișier din acest
folder fără răspunsurile lui Aurelian. Sursele de nivel 1 se citesc efectiv
(vezi secțiunea 6), cu data verificării.

Un punct tehnic de reținut pentru `Document_Numbering.md`: `SEQUENCE` și `IDENTITY` pot
lăsa goluri (rollback, cache, restart). Dacă numerotarea trebuie să fie fără goluri,
designul e altul și decizia îi aparține lui Aurelian.

### Faza 4 — `01_SQLServer`

Pornește de la convențiile găsite în Faza 0 și de la sursele din secțiunea 6. Aurelian
este expert pe această zonă: propune, nu impune, și semnalează unde codul existent
diferă de recomandarea sursei.

### Faza 5 — `02_CSharp`, `03_React`, `04_TypeScript`

La fel: convențiile existente întâi, sursele apoi. Pentru `UI_DesignSystem.md` documentezi
sistemul de culori și navigarea existente, nu proiectezi altele.

### Faza 6 — Rutare

- `AGENTS.md`: stack, comenzi, structura soluției, limba, indexul din `Bune_practici`
  (fișier → când se citește), limitele agentului pe scurt și regula „un pas nu e încheiat
  până când `review.md` nu are verdict APROBAT". Țintă: sub 150 de linii.
- `CLAUDE.md`: doar `@AGENTS.md`.
- `.github/instructions/*.instructions.md` și `.claude/rules/*.md`: trimiteri explicite
  la fișierele relevante.
- Completează `Bune_practici/README.md`.
- Tratează fișierele vechi conform deciziilor din Faza 0.

Verificare: rulează `/context` și confirmă că `AGENTS.md` apare o singură dată la
Memory files.

### Faza 7 — Aplicare automată

Aceasta este singura fază care poate pica build-ul. Procedează în doi pași:

1. Măsoară, fără să schimbi nimic: câte avertismente ar apărea cu analizoarele .NET la
   nivel recomandat, cu `tsc` strict (plus `noUncheckedIndexedAccess`) și cu
   `typescript-eslint` `strict-type-checked` plus `eslint-plugin-react-hooks`.
   Raportează numerele. **Oprește-te.**
2. După decizia lui Aurelian, activează ce s-a aprobat. Fixează versiunea
   `typescript-eslint`: configurile `strict` nu sunt stabile între versiuni minore.

Apoi:

- `.claude/settings.json`: hook `PostToolUse` pe `Edit|Write` care rulează doar lint pe
  fișierul editat (build-ul complet la fiecare editare e prea lent); permisiuni `deny`
  pentru scriere în `Bune_practici/`, `AGENTS.md`, `.claude/`, `tools/`.
- `tools/pregateste-review.ps1 -Pas NNN_nume`: scrie în folderul pasului `diff.patch`
  (diff-ul commit-urilor pasului) și `verificari.log` (ieșirea de la build, teste, lint,
  cu cod de ieșire pentru fiecare).

### Faza 8 — Reviewer-ul

`.claude/agents/code-reviewer.md`:

```
---
name: code-reviewer
description: Verifică un pas încheiat contra cerinței lui și a standardelor din
  Bune_practici. Se folosește după ce pregateste-review.ps1 a rulat pentru pas.
tools: Read, Grep, Glob
---
```

Corpul: primește calea folderului pasului; citește `cerinta.md`, `diff.patch`,
`verificari.log`; aplică ordinea și regulile din `00_Proces/CodeReview.md`; întoarce
textul raportului în formatul din `ReviewReport.md`. Agentul principal îl salvează ca
`review.md`.

De ce fără `Bash`, `Edit`, `Write`: `Bash` poate modifica fișiere, iar reviewer-ul
trebuie să fie strict read-only. De aceea verificările mecanice sunt rulate de script,
nu de el. De ce context separat: agentul care a scris codul își validează propriul
raționament.

### Faza 9 — Proba cu defecte plantate

Creează un pas de test cu o cerință mică și o implementare care conține intenționat:
o încălcare de regulă OBLIGATORIU din fiecare arie (SQL, C#, frontend, domeniu), o
modificare în afara scopului și o excepție corect marcată. Rulează fluxul complet.

Raportează: ce a prins reviewer-ul, ce a ratat, ce a semnalat fără temei. Propune
ajustări de formulare pentru regulile ratate. Nu le aplica: `Bune_practici/` îl modifică
doar Aurelian sau la cererea lui explicită.

## 6. Surse verificate (15 decembrie 2026)

Redeschide fiecare sursă când o adaugi în `SURSE.md`.

**Proces**
- Google Engineering Practices, code review — https://google.github.io/eng-practices/review/
- Claude Code, subagents — https://code.claude.com/docs/en/sub-agents
- Claude Code, CLAUDE.md și rules — https://code.claude.com/docs/en/memory
- Claude Code, hooks — https://code.claude.com/docs/en/hooks-guide
- GitHub Copilot, repository instructions — https://docs.github.com/en/copilot/how-tos/configure-custom-instructions/add-repository-instructions

**SQL Server**
- Sommarskog, Error and Transaction Handling (3 părți + anexe) — https://sommarskog.se/error_handling/Part1.html
- Index architecture and design guide — https://learn.microsoft.com/sql/relational-databases/sql-server-index-design-guide
- Transaction locking and row versioning guide — https://learn.microsoft.com/sql/relational-databases/sql-server-transaction-locking-and-row-versioning-guide
- SQL Server security best practices — https://learn.microsoft.com/sql/relational-databases/security/sql-server-security-best-practices
- Sequence Numbers — https://learn.microsoft.com/sql/relational-databases/sequence-numbers/sequence-numbers
- OWASP SQL Injection Prevention — https://cheatsheetseries.owasp.org/cheatsheets/SQL_Injection_Prevention_Cheat_Sheet.html
- DbUp (dacă proiectul îl folosește) — https://dbup.readthedocs.io

**C#**
- David Fowler, AsyncGuidance — https://github.com/davidfowl/AspNetCoreDiagnosticScenarios/blob/master/AsyncGuidance.md
- David Fowler, AspNetCoreGuidance — https://github.com/davidfowl/AspNetCoreDiagnosticScenarios/blob/master/AspNetCoreGuidance.md
- Unit testing best practices — https://learn.microsoft.com/dotnet/core/testing/unit-testing-best-practices
- RFC 9457, Problem Details — https://www.rfc-editor.org/rfc/rfc9457

**React și TypeScript**
- You Might Not Need an Effect — https://react.dev/learn/you-might-not-need-an-effect
- TkDodo, Practical React Query (dacă proiectul folosește TanStack Query) — https://tkdodo.eu/blog/practical-react-query
- typescript-eslint, shared configs — https://typescript-eslint.io/users/configs

**Fiscal (nivel 1, se reverifică la fiecare modificare legislativă)**
- e-Factura, informații tehnice — https://mfinante.gov.ro/web/efactura/informatiitehnice
- RO_CIUS: OMF 1366/2021, modificat prin OMF 4092/2022 — PDF-urile de pe static.anaf.ro
- SAF-T / D406 (validator, XSD, schemă) — https://static.anaf.ro/static/10/Anaf/Informatii_R/saf_t.htm
- Codul fiscal art. 319 (conținutul facturii) și OMFP 2634/2015 pct. 24 (regim intern de
  numerotare) — forma consolidată se ia de pe https://legislatie.just.ro

**De găsit și verificat înainte de folosire (nu au fost confirmate)**
- Aaron Bertrand, seria „Bad Habits to Kick" (lipsește URL-ul indexului)
- Cărți: Ben-Gan (*T-SQL Querying*), Davidson (*Pro SQL Server Relational Database Design*),
  Ambler & Sadalage (*Refactoring Databases*), Vanderkam (*Effective TypeScript*),
  Khorikov (*Unit Testing Principles, Practices, and Patterns*), *Framework Design Guidelines*
- CIS Benchmark SQL Server, textul EN 16931, Microsoft REST API Guidelines, OWASP Code
  Review Guide, Stephen Cleary, Kimberly Tripp, WAI-ARIA Authoring Practices,
  Legea contabilității, GDPR

## 7. Ce raportezi la sfârșitul fiecărei faze

- Ce ai creat sau modificat (listă de fișiere).
- Ce ai lăsat necreat și de ce.
- Întrebările deschise pentru Aurelian, numerotate.
- Orice loc în care codul existent contrazice o regulă propusă.
