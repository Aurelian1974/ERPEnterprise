# ERPEnterprise - Claude Code

@AGENTS.md

Regulile globale sunt in `AGENTS.md`, importat mai sus (sursa unica; nu le copia aici). Aici e ce tine de Claude Code: harta depozitului, comenzile verificate si ce se incarca automat.

## Harta depozitului

| Cale | Continut |
| --- | --- |
| `src/Modules/<Modul>/Erp.<Modul>.{Contracts,Domain,Application,Infrastructure,Api,Tests}` | Modulele implementate: `Core`, `Finance`, `Inventory`, `Purchasing`, `Sales`. Restul modulelor din Docs sunt numai specificatii |
| `src/Modules/<Modul>/Erp.<Modul>.Infrastructure/Database/{Migrations,Programmability,Seed}` | Scripturile SQL ale modulului (la fel in `src/Auth/Erp.Auth/Database`) |
| `src/Host/Erp.Host`, `src/Worker/Erp.Worker` | API + Identity + `wwwroot`; outbox, consumatori si joburi |
| `src/Auth`, `src/Shared` | Identity cu Dapper; licenta, configurare, hosting, PDF, BNR, ajutoarele Dapper comune (`Erp.Data`) |
| `src/Setup`, `src/Tools` | Installer (WPF + CLI), generatorul de licente, `Erp.DevDatabase` |
| `src/Tests` | `Erp.Architecture.Tests` (granite), `Erp.Testing.Sql` (server SQL de test) |
| `src/Web/erp-web` | React + TypeScript (Vite); `tests` = Vitest, `e2e` = Playwright |
| `build` | Scripturi PowerShell 7.4+ (dev, teste, kit, `eod.ps1`) |
| `Docs/arhitectura` | Sursa de adevar; harta de lectura e in `.github/README.md` |
| `artifacts` | Jurnale si kituri generate, ignorate de Git |

## Comenzi

Scripturile `.ps1` se ruleaza cu instrumentul PowerShell, din radacina depozitului.

| Scop | Comanda |
| --- | --- |
| Compilare (avertismente = erori) | `dotnet build Erp.slnx -c Release` |
| Teste unitare, toata solutia | `dotnet test --solution Erp.slnx --filter-not-trait "Category=Integration"` |
| Teste dintr-un proiect/clasa | `dotnet test --project <cale.csproj> --filter-class <Namespace.Clasa>` |
| Integrare SQL (Docker) | `./build/test-sql.ps1 -Project Sales,Core` |
| Verificarea scripturilor SQL (MIG-01/02) | `./build/check-sql-scripts.ps1` |
| UI, din `src/Web/erp-web` | `npm run lint`, `npm run format`, `npm run typecheck`, `npm run check:decimal`, `npm test` |
| Tipuri din OpenAPI (cere Host pornit) | `npm run api` |
| E2E in mediu Docker separat | `./build/test-e2e.ps1 -Spec e2e/<fisier>.spec.ts` |
| Pornire/oprire dezvoltare | `./build/dev-start-backend.ps1`, `./build/dev-start-frontend.ps1`, `dev-stop-*.ps1` |
| Baza de dezvoltare, manual | `./build/dev-database.ps1` |

- Runner-ul de teste este Microsoft.Testing.Platform (`global.json`): filtrele sunt `--filter-class`, `--filter-trait`, `--filter-not-trait`, nu `--filter "FullyQualifiedName~..."`.
- Host: `https://localhost:7180`; Vite: `http://localhost:5173`; Seq: `http://localhost:5341`. `Erp.Host` in Debug tine singur baza de dezvoltare la zi. Un Host pornit blocheaza compilarea: opreste-l cu `./build/dev-stop-backend.ps1`.
- La terminarea fiecarui task, dupa verificari: commit local, apoi `./build/eod.ps1 -Message "<rezumat>"` (instrumentul PowerShell, in fundal; `-Message` e obligatoriu), **fara a intreba** (`AGENTS.md`). Scriptul inlocuieste CI-ul de backend: compilare Release, teste unitare, Pester, apoi push pe `main` (niciodata manual inainte), fara kit si tag (`GIT-04`). Dupa push porneste singura, in fundal, integrarea SQL in Docker (numai proiectele de teste atinse; nimic la schimbari numai de Docs/UI/configurari/build): urmareste `artifacts/test-sql/integrare.json` (`State`: `running`/`passed`/`failed`) si raporteaza rezultatul; daca a picat, repara inaintea oricarei alte lucrari. **Kitul de testare se face numai cand il cere utilizatorul** (`GIT-06`), cu `-Kit`. Comutatoarele (`-WaitSql`, `-AllSql`, `-FullSql`, `-Kit`) si duratele: [anexa de rulare](Docs/arhitectura/bune-practici/00_Proces/Verificari_Rulare.md).
- `./build/test-sql.ps1 -Server valeria` si `eod.ps1 -SqlTests` folosesc serverul real: numai la cerere.
- Mesajele de commit urmeaza `GIT-02`: in romana, `Modul: ce s-a facut`.

## Ce se incarca automat

- **Reguli pe domenii**: `.claude/rules/*.md` incarca instructiunea potrivita din `.github/instructions` dupa calea fisierelor atinse (backend, sql, frontend, testing, installer, documentation). La un fisier necitit din domeniu (de exemplu SQL construit din C#), citeste manual instructiunea.
- **Skill-uri**: `/erp-module-spec`, `/erp-vertical-slice`, `/erp-installer`, `/erp-autonomous` (pasi autonomi, cu `.claude/work/`), `/erp-review`; continutul in `.github/skills/<nume>/SKILL.md`.
- **Hook PostToolUse**: dupa `Edit`/`Write` pe un `.ts`/`.tsx` din `src/Web/erp-web` ruleaza ESLint fara tipuri; problemele se corecteaza imediat.
- **Hook Git pre-commit** (`.githooks/pre-commit`): ESLint, Prettier, `check:decimal` pe UI, `check-sql-scripts.ps1` la `.sql`, `check-docs.ps1` la `.md`. Nu il ocoli cu `--no-verify`.
- **CI**: pe GitHub ruleaza doar `ci-web.yml` (lint, tipuri, Vitest). Backend-ul, kitul si integrarea SQL ruleaza local in `eod.ps1` (Docker); `ci.yml` doar la cerere (`GIT-04`). E2E: numai local.

## Roluri

Agentii din `.github/agents` sunt pentru Copilot. In Claude Code: analiza fara editari = modul Plan; implementarea = sesiunea obisnuita, cu skill-ul potrivit; revizuirea unui pas cu cod = `./build/prepare-review.ps1 -Pas <id>`, apoi `/erp-review` (specialistii `review-*` in paralel, apoi `code-reviewer`).
