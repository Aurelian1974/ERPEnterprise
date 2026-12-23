# Configurarea agentilor ERPEnterprise

Configurari locale bazate pe documentatia din [Docs](../Docs/arhitectura/README.md). Regulile de proiect nu inlocuiesc testele sau aprobarea operatiunilor administrative. Singura permisiune de instrument stabilita aici este refuzul scrierii in fisierele de reguli din Bune practici (mai jos).

## Incarcare si utilizare

- [AGENTS.md](../AGENTS.md) este unica sursa a regulilor globale. [Copilot](copilot-instructions.md) trimite la el; [CLAUDE.md](../CLAUDE.md) il importa cu `@AGENTS.md` (un link Markdown simplu nu il incarca in Claude Code) si adauga numai harta depozitului, comenzile si mecanismele Claude Code, fara copii ale regulilor.
- Claude Code nu descopera `.github/instructions`, `.github/skills` si `.github/agents`. Puntile sunt in `.claude`: `rules/<domeniu>.md` (frontmatter `paths`, aceleasi globuri ca `applyTo`) si `skills/<nume>/SKILL.md` trimit la fisierele din `.github`, care raman sursa unica. La schimbarea unui `applyTo` sau a descrierii unui skill, actualizeaza si puntea. `.claude/settings.json` contine hook-ul ESLint si refuzul (`permissions.deny`) al scrierii in folderele `00_Proces`-`05_ERP_Domain` din Bune practici (decizia DS10 din planul restructurarii): la o revizuire ceruta, responsabilul scoate temporar randul sau face el modificarea. Refuzul acopera instrumentele de editare, nu si comenzile din terminal, iar Copilot nu are un echivalent: acolo se aplica instructiunea de documentatie; setarile personale stau in `.claude/settings.local.json` (ignorat de Git).
- In VS Code/Copilot, instructiunile `applyTo` se aplica fisierelor potrivite, iar skill-urile sunt incarcate la cereri relevante sau prin `/nume-skill`. Descrierile raman scurte.
- In medii care nu descopera aceste directoare, agentul citeste manual numai instructiunea/skill-ul relevant; nu presupune ca o trimitere Markdown garanteaza incarcarea automata.
- [Setarile VS Code](../.vscode/settings.json) activeaza explicit `AGENTS.md`, instructiunile Copilot (fara `CLAUDE.md`, care este specific Claude Code: `chat.useClaudeMdFile: false`), instructiunile `applyTo` si skill-urile. Linkurile Markdown nu sunt incluse automat (`chat.includeReferencedInstructions: false`), iar output-ul mare din terminal este comprimat. Setarile se aplica numai intr-un workspace de incredere; agentii din `.github/agents` sunt descoperiti implicit.
- Deschide radacina depozitului. In VS Code: **Chat: Open Customizations** pentru verificarea listelor de Instructions, Agents si Skills. Verifica aplicarea intr-o conversatie noua; disponibilitatea nu garanteaza respectarea regulilor.

## Instructiuni pe domenii

| Fisier | Cand se foloseste |
| --- | --- |
| [backend](instructions/backend.instructions.md) | C#, proiecte .NET, contracte, pipeline, autentificare |
| [sql](instructions/sql.instructions.md) | SQL, proceduri, DbUp; se incarca si la C# din `*.Infrastructure` (store-uri, interogari); citire manuala la alt SQL construit din C# |
| [frontend](instructions/frontend.instructions.md) | TypeScript, React, CSS, Razor, machete HTML |
| [testing](instructions/testing.instructions.md) | Teste si selectarea verificarilor unei schimbari |
| [installer](instructions/installer.instructions.md) | Setup, build/kit, specificatia installer-ului |
| [documentation](instructions/documentation.instructions.md) | Docs si mentinerea personalizarilor |

Globurile urmeaza structura reala a depozitului. Cand structura se schimba, ajusteaza globurile si verifica un fisier pozitiv si unul negativ pentru fiecare.

## Agenti optionali

| Agent | Rol |
| --- | --- |
| [ERP Architect](agents/erp-architect.agent.md) | Analiza si plan, numai citire/cautare; fara modificari sau teste executate |
| [ERP Implementer](agents/erp-implementer.agent.md) | Implementare limitata la cerinta, teste si raportarea rezultatului |
| [review-sql](agents/review-sql.agent.md), [review-csharp](agents/review-csharp.agent.md), [review-ui](agents/review-ui.agent.md) | Specialistii revizuirii, numai citire, ascunsi din lista (`user-invocable: false`): constatarile pe stratul lor, fara verdict; porniti de [/erp-review](skills/erp-review/SKILL.md) |
| [erp-reviewer](agents/erp-reviewer.agent.md) | Verdictul revizuirii, numai citire: cerinta, riscurile ERP si constatarile specialistilor (echivalentul lui `code-reviewer`) |

Revizuirea e poarta obligatorie inaintea commitului la pasii cu cod ([procedura](../Docs/arhitectura/bune-practici/00_Proces/CodeReview.md)): `./build/prepare-review.ps1 -Pas <id>` scrie diff-ul si jurnalul verificarilor in `artifacts/review/<pas>/`, apoi [/erp-review](skills/erp-review/SKILL.md) porneste specialistii straturilor atinse si, ultimul, revizorul care da verdictul. In Claude Code agentii sunt in `.claude/agents` (`review-sql`, `review-csharp`, `review-ui`, `code-reviewer`, numai `Read`, `Grep`, `Glob`); in Copilot, cei din tabel.

Selecteaza un singur rol potrivit. Nu exista handoff sau echipa automata de agenti; singura delegare automata e revizuirea pe specialisti; niciun model nu este fixat. Agentul standard poate folosi aceleasi instructiuni si skill-uri.

## Skill-uri la nevoie

| Comanda | Scop | Exemplu |
| --- | --- | --- |
| [/erp-module-spec](skills/erp-module-spec/SKILL.md) | Specificatie noua/completata conform celor 12 sectiuni | „Completeaza contractele si criteriile modulului Vanzari; marcheaza deciziile lipsa.” |
| [/erp-vertical-slice](skills/erp-vertical-slice/SKILL.md) | Un caz de utilizare de business, cu teste | „Implementeaza cazul aprobat de modificare a partenerului.” |
| [/erp-installer](skills/erp-installer/SKILL.md) | O sarcina T1-T13, cu verificarile IA aferente | „Implementeaza T1; nu instala nimic pe acest calculator.” |
| [/erp-autonomous](skills/erp-autonomous/SKILL.md) | Lucru autonom pe mai multi pasi: plan, livrare pe pas, blocaje, raport | „Lucreaza autonom pasii 1-5 din M3; la final fa kitul de testare.” |
| [/erp-review](skills/erp-review/SKILL.md) | Revizuirea unui pas cu cod: specialistii SQL, C#, UI in paralel, apoi verdictul unic | „Revizuieste pasul G62, runda 1.” |

Pentru o editare triviala nu este necesar un skill. Imbunatateste skill-ul existent pentru un caz repetat in loc de a crea unul care dubleaza acelasi flux.

## Harta de lectura a surselor

| Necesitate | Document si sectiuni de pornire |
| --- | --- |
| Perimetru, P1-P10, cerinte nefunctionale | [Scop si principii](../Docs/arhitectura/01-scop-si-principii/SCOP_SI_PRINCIPII.md) |
| Module, scheme, dependente, sablon cu 12 sectiuni | [Module principale](../Docs/arhitectura/02-module-principale/MODULE_PRINCIPALE.md) |
| Conventii de cod | [Bune practici](../Docs/arhitectura/bune-practici/BUNE_PRACTICI.md): index cu fisiere pe subiecte in folderele `00_Proces` (Git/CI, checklist, revizuire, rularea `eod.ps1`), `01_SQLServer` (cu plajele de erori), `02_CSharp` (cu teste si securitate), `03_React`, `04_TypeScript`, `05_ERP_Domain` (bani, timp, documente validate, fiscal, harti); citeste numai fisierul atins, iar o regula se gaseste cautand `## <ID>`. Securitatea e citata de instructiunile backend si frontend; Git/CI si checklist-ul de `AGENTS.md` |
| Servicii comune | [Nucleu](../Docs/arhitectura/02-module-principale/01-nucleu/NUCLEU.md): 3 entitati, 4 fluxuri, 5 evenimente, 6 contracte, 7 SQL, 8 permisiuni, 11 ecrane, 12 criterii A1-A22 |
| Ecran concret | Numai HTML-ul relevant din [machete](../Docs/arhitectura/02-module-principale/01-nucleu/ecrane); PNG/browser daca trebuie verificat vizual |
| Installer/identitate | [Instalare si actualizare](../Docs/arhitectura/08-instalare-actualizare/INSTALARE_ACTUALIZARE.md): 0 reguli agent, 5 installer (5.2 straturi, 5.10 administrator, 5.12 chei), 6 CLI, 8 autentificare, 10 upgrade, 12 IA, 13 sarcini si cod existent, 15 abateri |

Schita este context istoric, nu inlocuitorul specificatiilor detaliate. Paginile marcate „de facut” nu autorizeaza inventarea regulilor. Un statut general „validat” nu transforma automat fiecare propunere interna intr-o decizie aprobata.

## Buget de context si verificare

Obiectiv: **consum cat mai mic de tokeni fara pierderea corectitudinii**. Limite de mentenanta, nu estimari de tokeni:

- Nucleu global (`AGENTS.md`) + `copilot-instructions.md`: maximum 800 de cuvinte (ridicat de la 650 pe 23.12.2026, la regula „Ce se gaseste pe langa un pas”). `CLAUDE.md`: maximum 650 de cuvinte, fara reguli copiate.
- Fiecare punte din `.claude/rules` si `.claude/skills`: o singura trimitere, fara continut propriu.
- Fiecare instructiune pe domeniu: maximum 400 de cuvinte.
- Fiecare agent: maximum 200 de cuvinte (agentii din `.claude/agents`: 300); fiecare skill: maximum 500 (fisierele lui de lucru, ca listele specialistilor, nu au limita: cat mai scurte, cu ID-uri, fara reguli copiate).
- Ghidul de fata si documentele-sursa nu se incarca integral la fiecare cerere. Exceptia de citire integrala pentru implementarea installer-ului este obligatorie.

La modificari ruleaza `./build/check-docs.ps1` (si din hook-ul pre-commit): verifica legaturile locale, intervalele de reguli din indexul Bunelor practici, limitele de mai sus, globurile puntilor si numele/descrierile skill-urilor. Frontmatter-ul si potrivirea globurilor pe un fisier pozitiv si unul negativ se verifica manual. Numararea cuvintelor separate prin spatii este doar o masura reproductibila a dimensiunii; numarul real de tokeni depinde de model si de contextul incarcat.

Teste manuale in conversatii noi:

1. Cere analiza unui modul nedetaliat cu ERP Architect: asteptat plan/decizii lipsa, fara editari.
2. Cere un flux de business: asteptat numai documentul/sectiunile si instructiunile relevante, nu toate Docs sau toate skill-urile.
3. Cere implementarea installer-ului: asteptata citirea integrala a specificatiei, dar nicio operatie administrativa neautorizata.
4. Verifica References/Agent Debug Logs si fisierele modificate; separa descoperirea configurarii de executarea corecta a sarcinii.

Formate verificate in documentatia oficiala VS Code: [instructiuni](https://code.visualstudio.com/docs/agent-customization/custom-instructions), [agenti](https://code.visualstudio.com/docs/agent-customization/custom-agents), [skill-uri](https://code.visualstudio.com/docs/agent-customization/agent-skills).
