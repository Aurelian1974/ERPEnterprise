# Bune practici · Revizuirea unui pas

Parte din [Bune practici](../BUNE_PRACTICI.md). Detaliază `GIT-03` ([Git și livrare](Git_Livrare.md)). Stare: propusă pe 15.12.2026 după cerința lui Aurelian; se aplică de la pasul T9 din [planul restructurării](../PLAN-STANDARDE.md). Precizată după [proba cu defecte plantate](../RAPORT-PROBA-REVIZUIRE.md) (pasul T10, decizia DS26) și pe 28.12.2026 (corecția înaintea verdictului, scenariul Playwright, testul care depinde de zi; hotărâte de Aurelian pe 27.12.2026).

## 1. Când

- **Pas cu cod** (C#, SQL, TypeScript, scripturi de build): revizuirea e poartă obligatorie înainte de commit (decizia DS8). Fără verdict `APROBAT`, pasul nu se livrează.
- **Pas numai de documentație sau de configurare a agenților:** nu trece prin agentul de revizuire; se aplică [checklist-ul](DefinitionOfDone.md), secțiunea 3.
- **Schimbarea agenților de revizuire sau a regulilor lor** (`code-reviewer`, specialiștii, `.github/skills/erp-review/`): înainte de folosire se repetă [proba cu defecte plantate](../RAPORT-PROBA-REVIZUIRE.md) și se compară cu rezultatul anterior. Nu se schimbă cât timp o revizuire e în curs.

## 2. Cine

Agentul `code-reviewer` (`.claude/agents/code-reviewer.md`), în context separat de cel care a scris codul, numai cu `Read`, `Grep` și `Glob`. Nu are `Bash`, `Edit` sau `Write`: nu rulează nimic și nu repară nimic. Verificările mecanice le rulează scriptul, nu el. Înaintea lui rulează, în paralel, specialiștii de revizuire `review-sql`, `review-csharp` și `review-ui`, câte unul pentru fiecare strat atins de diff, numai cu `Read`, `Grep`, `Glob`. Rapoartele lor sunt intrări pentru `code-reviewer`, nu verdicte. Forma lor e în `.github/skills/erp-review/raspuns.md`. `code-reviewer` pornește numai după ce s-au salvat rapoartele tuturor straturilor atinse.

## 3. Ce primește

`build/prepare-review.ps1 -Pas <identificator>` scrie în `artifacts/review/<pas>/`:

| Fișier | Conținut |
| --- | --- |
| `cerinta.md` | [Cerința pasului](StepDefinition.md), scrisă înaintea codului |
| `diff.patch` | Diff-ul schimbărilor pasului |
| `verificari.log` | Ieșirea compilării, a testelor unitare și a lint-ului, cu codul de ieșire al fiecăreia |
| `review-sql.md`, `review-csharp.md`, `review-ui.md` | Constatările specialiștilor, salvate neschimbate de agentul principal |
| Fișierele cu sufixul `-runda<n-1>` | De la runda 2: diff-ul, jurnalul și rapoartele rundei dinainte. `review-runda<n-1>.md` lipsește dacă runda s-a oprit înaintea verdictului |

Testele de integrare SQL nu sunt în jurnal: rulează după push, în `build/eod.ps1` ([anexa de rulare](Verificari_Rulare.md)).

Înaintea unei runde noi:

1. `build/prepare-review.ps1 -Pas <identificator> -Runda <n>` copiază întâi rapoartele, diff-ul și jurnalul rundei dinainte cu sufixul `-runda<n-1>` (la runda 2: `review-runda1.md`, `diff-runda1.patch` și celelalte), apoi regenerează `diff.patch` și `verificari.log`, ca să cuprindă corecțiile.
2. Agenții rundei noi citesc rapoartele rundei dinainte din fișierele cu sufix; cele fără sufix se înlocuiesc pe măsură ce sosesc rapoartele noi.
3. Rulează din nou specialiștii tuturor straturilor atinse de noul diff, inclusiv ai celor atinse abia de corecții, apoi `code-reviewer`.

## 4. Ordinea verificărilor

1. **Pachetul:** `verificari.log` arată compilarea, testele și lint-ul trecute, `cerinta.md` și `diff.patch` există, de la runda 2 există și cel puțin un raport cu sufixul `-runda<n-1>`, iar fiecare strat atins are raportul specialistului, pentru pasul și runda curente, cu toate fișierele lui listate. Dacă nu, raportul are o singură constatare `BLOCANT` și revizuirea se oprește.
2. **Cerința:** s-a făcut ce cere `cerinta.md`, fiecare criteriu de acceptare e acoperit și nu s-a atins nimic din „În afara scopului”. Un criteriu care cere test de integrare se verifică prin citirea testului (acoperă criteriul și fiecare `THROW`, `TST-03`) și se trece în raport la „Dovedite după push”: dovada lui e integrarea SQL din `eod.ps1`, nu jurnalul.
3. **Diff-ul:** se citește integral, inclusiv straturile cu specialist, căutând defecte, nu abateri de la reguli. Lipsa constatărilor unui specialist nu dovedește că stratul e corect.
4. **Regulile:** pentru straturile cu specialist, se verifică fiecare constatare a lui, fără recitirea regulilor acelor domenii; o constatare se respinge numai cu demonstrație, notată la «Note pentru apelant». Punctele lui din „De verificat” și „In afara stratului” devin constatări, se resping cu demonstrație sau se trec la note ca „neverificat”. Pentru fișierele fără specialist (scripturi, configurări, documentație), regulile se citesc din fișierele indicate de [index](../BUNE_PRACTICI.md). [Excepțiile](Exceptii.md) marcate se acceptă dacă motivul e concret.
5. **Granițele dintre straturi:** parametrii și coloanele SQL față de C#, contractul API față de UI, drepturile verificate pe server, erorile propagate până la utilizator, ceilalți apelanți ai codului schimbat.
6. **Testele:** un test care ar trece și fără schimbarea pe care o verifică e constatare și nu se trece la „Dovedite după push”. La fel, un test al cărui rezultat depinde de ziua sau de ora rulării. La un flux nou de ecran, scenariul Playwright e obligatoriu, iar un test Vitest nu îl înlocuiește; la un flux schimbat se aplică `TST-08`.
7. **Riscurile ERP:** tranzacții și atomicitate, sume și rotunjiri, migrații, izolarea pe firmă, securitate.

## 5. Reguli

- Nicio constatare fără identificatorul regulii încălcate sau fără un defect concret demonstrat (intrare, comportament greșit, linie). Gustul personal nu e constatare.
- „Nicio constatare” e un rezultat valid.
- Agentul principal salvează rapoartele cuvânt cu cuvânt, fără rezumat, completări sau constatări omise.
- [Severitățile](ReviewSeverity.md) decid verdictul: `RESPINS` la cel puțin o constatare `BLOCANT` sau `MAJOR`.
- Agentul întoarce textul [raportului](ReviewReport.md); agentul principal îl salvează ca `review.md` în folderul pasului, corectează și cere runda următoare.
- O corecție făcută după rapoartele specialiștilor, dar înaintea verdictului, încheie runda: urmează o rundă nouă, cu pachet nou și cu toți specialiștii, apoi `code-reviewer`. Nu se repornește numai specialistul care a găsit problema.
- După două runde care au cerut corecții (verdict `RESPINS` sau corecție înaintea verdictului), pasul se oprește și ajunge la Aurelian, cu rapoartele ambelor runde.
- Un criteriu de la „Dovedite după push” nu oprește verdictul `APROBAT`, dar pasul e încheiat numai când integrarea SQL a trecut; dacă pică, se repară înaintea oricărei alte lucrări.
- Verdictul `APROBAT` e valabil numai pentru codul din `diff.patch`. Orice schimbare de cod făcută după el, inclusiv corectarea unei constatări `MINOR`, cere o nouă revizuire înainte de commit. Imediat înainte de commit, `build/prepare-review.ps1 -Pas <identificator> -Verifica` trebuie să iasă cu 0.
- Fiecare notă „neverificat” din raport primește un rezultat scris de agentul principal: înainte de commit sau, dacă cere test de integrare, imediat după push. Dacă nota se dovedește defect, pasul nu e încheiat.
- Verdictul și runda se trec în mesajul de commit (`Revizuire: APROBAT, runda 1`), pentru că folderul pasului nu intră în Git (decizia DS11).
