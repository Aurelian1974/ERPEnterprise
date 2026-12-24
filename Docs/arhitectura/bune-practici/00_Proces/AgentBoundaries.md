# Bune practici · Limitele agenților

Parte din [Bune practici](../BUNE_PRACTICI.md). Ce nu face un agent (Claude Code, Copilot) fără cererea explicită a lui Aurelian. Regulile globale rămân în [AGENTS.md](../../../../AGENTS.md), sursa unică; aici sunt strânse limitele, cu proveniența lor, pentru [revizuire](CodeReview.md).

| Limită | De unde vine |
| --- | --- |
| Nu instalează, nu restaurează, nu modifică IIS, servicii sau firewall și nu dezinstalează pe infrastructură reală | [Instrucțiunea installer-ului](../../../../.github/instructions/installer.instructions.md) |
| Nu rulează testele pe serverul real (`-Server valeria`, `eod.ps1 -SqlTests`) decât la cerere | `CLAUDE.md` |
| Nu construiește kit și nu pune tag decât la cerere | `GIT-06` |
| Nu ocolește hook-ul pre-commit (`--no-verify`) și nu sare verificările la un kit pentru client | `GIT-04` |
| Nu pune secrete sau date personale în cod, jurnale, argumente ori rezultate | `SEC-02`, `NET-18` |
| Nu transformă o propunere în decizie validată și nu inventează aprobări, surse sau reguli de domeniu | `AGENTS.md`; planul restructurării, DS5 |
| Nu modifică un script de migrare livrat | `MIG-02` |
| Nu rulează migrații sau SQL distructiv pe altă bază decât cea de dezvoltare ori de test | Cerința lui Aurelian, 15.12.2026 |
| Nu adaugă pachete NuGet sau npm fără aprobare | Cerința lui Aurelian, 15.12.2026 |
| Nu rescrie istoricul Git (`push --force`, `rebase` pe `main`) | Cerința lui Aurelian, 15.12.2026 |
| Nu modifică fișierele de reguli din `00_Proces`–`05_ERP_Domain` decât la o revizuire cerută; indexul, planurile și jurnalul modificărilor rămân editabile | Decizia DS10; în Claude Code scrierea e refuzată din permisiuni (`.claude/settings.json`), pentru ceilalți agenți prin [instrucțiunea de documentație](../../../../.github/instructions/documentation.instructions.md) |
| Agentul de revizuire nu modifică nimic și nu rulează comenzi | [Revizuirea](CodeReview.md) |

Ce rămâne permis fără confirmare: commit local, apoi `build/eod.ps1`, care verifică și face push pe `main`, la terminarea fiecărui pas (permisiunea din 09.12.2026, decizia DS7; ordinea din 24.12.2026), și actualizarea documentației direct afectate, în afara fișierelor de reguli.
