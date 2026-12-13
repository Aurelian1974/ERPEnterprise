# ERPEnterprise - Claude Code

@AGENTS.md

Regulile globale sunt in `AGENTS.md`, importat mai sus (sursa unica; nu le copia aici). Fisierul de fata contine numai ce tine de Claude Code: orientarea in depozit, comenzile verificate si ce se incarca automat.

## Harta depozitului

| Cale | Continut |
| --- | --- |
| `src/Modules/<Modul>/Erp.<Modul>.{Contracts,Domain,Application,Infrastructure,Api,Tests}` | Modulele implementate: `Core`, `Finance`, `Inventory`, `Purchasing`, `Sales`. Restul modulelor din Docs sunt numai specificatii |
| `src/Modules/<Modul>/Erp.<Modul>.Infrastructure/Database/{Migrations,Programmability,Seed}` | Scripturile SQL ale modulului (la fel in `src/Auth/Erp.Auth/Database`) |
| `src/Host/Erp.Host`, `src/Worker/Erp.Worker` | API + Identity + `wwwroot`; outbox, consumatori si joburi |
| `src/Auth`, `src/Shared` | Identity cu Dapper; licenta, configurare, hosting, PDF, BNR |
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
| UI, din `src/Web/erp-web` | `npm run lint`, `npm run typecheck`, `npm test` |
| Tipuri din OpenAPI (cere Host pornit) | `npm run api` |
| E2E in mediu Docker separat | `./build/test-e2e.ps1 -Spec e2e/<fisier>.spec.ts` |
| Pornire/oprire dezvoltare | `./build/dev-start-backend.ps1`, `./build/dev-start-frontend.ps1`, `dev-stop-*.ps1` |
| Baza de dezvoltare, manual | `./build/dev-database.ps1` |

- Runner-ul de teste este Microsoft.Testing.Platform (`global.json`): filtrele sunt `--filter-class`, `--filter-trait`, `--filter-not-trait`, nu `--filter "FullyQualifiedName~..."`.
- Host: `https://localhost:7180`; Vite: `http://localhost:5173`; Seq: `http://localhost:5341`. `Erp.Host` in Debug tine singur baza de dezvoltare la zi. Un Host pornit blocheaza compilarea: opreste-l cu `./build/dev-stop-backend.ps1`.
- La terminarea fiecarui task, dupa verificari: commit, push pe `main` si `./build/eod.ps1 -Message "<rezumat>"` (instrumentul PowerShell; `-Message` e obligatoriu), **fara a intreba** (permisiunea din `AGENTS.md`, Lucru si verificare). Scriptul inlocuieste CI-ul de backend: compilare Release, teste unitare, Pester, apoi commit si push, fara kit si fara tag (`GIT-04`). Ruleaza-l in fundal. **Kitul de testare se face numai cand il cere utilizatorul** (`GIT-06`): `./build/eod.ps1 -Message "<rezumat>" -Kit` ruleaza intai integrarea SQL cu toate proiectele (~8 minute; un esec opreste livrarea), apoi commit, push, kitul, verificarea lui si tag-ul; kitul ramane in `artifacts`, iar instalarea de test o actualizeaza utilizatorul. La livrarea obisnuita integrarea SQL in Docker pe SQL Server 2022 porneste singura dupa push, in fundal (`build/eod-sql.ps1`; numai proiectele de teste atinse de schimbari, `build/SqlTestSelection.psm1`: de la 1-3 minute pentru un modul pana la ~8 pentru toate; nimic daca s-au schimbat numai Docs/UI/configurari/build; `-AllSql` le ruleaza pe toate, cu testele de volum `Category=Volume`, care ruleaza si la orice kit, dar nu la livrarea obisnuita): urmareste `artifacts/test-sql/integrare.json` (`State`: `running`/`passed`/`failed`) si raporteaza rezultatul; daca a picat, repara inaintea oricarei alte lucrari (livrarea urmatoare o ruleaza inainte de commit). `-WaitSql` o ruleaza inainte de commit; `-FullSql` adauga SQL Server 2025 (un kit semnat il activeaza singur).
- `./build/test-sql.ps1 -Server valeria` si `eod.ps1 -SqlTests` folosesc serverul real: numai la cerere.
- Mesajele de commit urmeaza `GIT-02`: in romana, `Modul: ce s-a facut`.

## Ce se incarca automat

- **Reguli pe domenii**: `.claude/rules/*.md` incarca instructiunea potrivita din `.github/instructions` dupa calea fisierelor atinse (backend, sql, frontend, testing, installer, documentation). Daca lucrezi fara sa fi citit un fisier din domeniu (de exemplu SQL construit din C#), citeste manual instructiunea.
- **Skill-uri**: `/erp-module-spec`, `/erp-vertical-slice`, `/erp-installer`, `/erp-autonomous` (lucru autonom pe pasi; fisierele sesiunii in `.claude/work/`, ignorat de Git); continutul lor este in `.github/skills/<nume>/SKILL.md`.
- **Hook PostToolUse**: dupa `Edit`/`Write` pe un `.ts`/`.tsx` din `src/Web/erp-web` ruleaza ESLint pe fisier; problemele raportate se corecteaza imediat.
- **Hook Git pre-commit** (`.githooks/pre-commit`): ESLint pe fisierele UI din commit si `check-sql-scripts.ps1` la orice `.sql`. Nu il ocoli cu `--no-verify`.
- **CI**: pe GitHub ruleaza automat doar `ci-web.yml` (lint, tipuri, Vitest). Backend-ul, kitul si integrarea SQL ruleaza local in `eod.ps1` (Docker); `ci.yml` doar la cerere (`GIT-04`). E2E ruleaza numai local.

## Roluri

Agentii din `.github/agents` sunt pentru Copilot. In Claude Code: analiza fara editari = modul Plan (rolul ERP Architect); implementarea = sesiunea obisnuita, cu skill-ul potrivit (rolul ERP Implementer).
