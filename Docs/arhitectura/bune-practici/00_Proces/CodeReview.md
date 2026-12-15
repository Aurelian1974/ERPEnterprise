# Bune practici · Revizuirea unui pas

Parte din [Bune practici](../BUNE_PRACTICI.md). Detaliază `GIT-03` ([Git și livrare](Git_Livrare.md)). Stare: propusă pe 15.12.2026 după cerința lui Aurelian; se aplică de la pasul T9 din [planul restructurării](../PLAN-STANDARDE.md), când există agentul și scriptul. Până atunci revizuirea se face cu [checklist-ul](DefinitionOfDone.md).

## 1. Când

- **Pas cu cod** (C#, SQL, TypeScript, scripturi de build): revizuirea e poartă obligatorie înainte de commit (decizia DS8). Fără verdict `APROBAT`, pasul nu se livrează.
- **Pas numai de documentație sau de configurare a agenților:** nu trece prin agentul de revizuire; se aplică [checklist-ul](DefinitionOfDone.md), secțiunea 3.

## 2. Cine

Agentul `code-reviewer` (`.claude/agents/code-reviewer.md`), în context separat de cel care a scris codul, numai cu `Read`, `Grep` și `Glob`. Nu are `Bash`, `Edit` sau `Write`: nu rulează nimic și nu repară nimic. Verificările mecanice le rulează scriptul, nu el.

## 3. Ce primește

`build/prepare-review.ps1 -Pas <identificator>` scrie în `artifacts/review/<pas>/`:

| Fișier | Conținut |
| --- | --- |
| `cerinta.md` | [Cerința pasului](StepDefinition.md), scrisă înaintea codului |
| `diff.patch` | Diff-ul schimbărilor pasului |
| `verificari.log` | Ieșirea compilării, a testelor și a lint-ului, cu codul de ieșire al fiecăreia |

## 4. Ordinea verificărilor

1. **Verificările:** `verificari.log` arată compilarea, testele și lint-ul trecute. Dacă nu, raportul are o singură constatare `BLOCANT` și revizuirea se oprește.
2. **Cerința:** s-a făcut ce cere `cerinta.md`, fiecare criteriu de acceptare e acoperit și nu s-a atins nimic din „În afara scopului”.
3. **Regulile:** cele din Bune practici pentru tipurile de fișiere atinse, citite din fișierele indicate de [index](../BUNE_PRACTICI.md); [excepțiile](Exceptii.md) marcate se acceptă dacă motivul e concret.
4. **Riscurile ERP:** tranzacții și atomicitate, sume și rotunjiri, migrații, izolarea pe firmă, securitate.

## 5. Reguli

- Nicio constatare fără identificatorul regulii încălcate sau fără un defect concret demonstrat (intrare, comportament greșit, linie). Gustul personal nu e constatare.
- „Nicio constatare” e un rezultat valid.
- [Severitățile](ReviewSeverity.md) decid verdictul: `RESPINS` la cel puțin o constatare `BLOCANT` sau `MAJOR`.
- Agentul întoarce textul [raportului](ReviewReport.md); agentul principal îl salvează ca `review.md` în folderul pasului, corectează și cere runda a doua.
- După două runde `RESPINS`, pasul se oprește și ajunge la Aurelian, cu ambele rapoarte.
- Verdictul și runda se trec în mesajul de commit (`Revizuire: APROBAT, runda 1`), pentru că folderul pasului nu intră în Git (decizia DS11).
