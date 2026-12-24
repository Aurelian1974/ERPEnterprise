# Bune practici · Git, revizuire și livrare (`GIT-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: commit, pull request, CI (`.github/workflows`), livrare și kit.
- Reguli legate: [teste](../02_CSharp/Testing.md), [când e gata o schimbare](DefinitionOfDone.md), [revizuirea](CodeReview.md). Cum rulează scripturile și deciziile din spatele regulilor: [anexa de rulare](Verificari_Rulare.md), secțiunile 1 și 2.

Regulile `GIT-01`–`GIT-06` au fost mutate pe 15.12.2026 din `GIT_CI.md`, cu textul neschimbat (în „Detalii”, unde enunțul nu îl cuprinde).

## GIT-01 — Un singur depozit, cu ramura `main` mereu livrabilă
- Nivel: O
- Detalii: Un singur depozit (monorepo) pentru backend, frontend, migrații, installer și documentație. Schimbările mici, verificate local, se pot face direct pe `main` (echipa e un om plus Claude); cele mari sau riscante se fac pe ramuri scurte (`feat/sales-invoice-validate`, `claude/…`), unite prin pull request.
- Motiv: Codul, migrațiile și documentația unei schimbări trebuie să ajungă împreună la client, iar kitul se poate cere oricând din `main`.
- Sursă: DECIZIE-PROPRIE: practica proiectului, validată la revizuirea din 03.12.2026
- Verificare: `build/eod.ps1` la fiecare livrare (`GIT-04`)

## GIT-02 — Mesajul de commit, în română, începe cu modulul și partea atinsă
- Nivel: O
- Detalii: Mesajele de commit, în română, încep cu modulul și partea atinsă, apoi spun ce s-a făcut. Codurile de eroare, regulile și criteriile atinse se pot cita prin ID. Din ele se alcătuiește nota de versiune pentru clienți.
- Motiv: Nota de versiune pentru clienți se scrie din mesajele de commit.
- Sursă: DECIZIE-PROPRIE: formatul real al istoricului, validat la revizuirea din 03.12.2026
- Corect: `Achizitii A7.3: evaluarea furnizorilor…`, `Nucleu: gol în serie la rollback`
- Greșit: `fix: update invoice validation`
- Verificare: manual la revizuire ([checklist](DefinitionOfDone.md), grupul „Livrare”)

## GIT-03 — Orice schimbare trece prin revizuire
- Nivel: O
- Detalii: Orice schimbare trece prin revizuire (și în echipa de un om plus Claude: Claude revizuiește codul scris de om și invers), folosind [checklist-ul de revizuire](DefinitionOfDone.md).
- Motiv: Cine a scris codul își validează propriul raționament; greșeala o vede altcineva.
- Sursă: DECIZIE-PROPRIE: revizuirea din 03.12.2026
- Verificare: manual; de la pasul T9 din [plan](../PLAN-STANDARDE.md), verdictul [agentului de revizuire](CodeReview.md) pentru pașii cu cod

## GIT-04 — Nicio schimbare nu rămâne pe `main` neverificată, iar un `main` roșu se repară înaintea oricărei alte lucrări
- Nivel: O
- Detalii: Verificările backend rulează local, la fiecare livrare, din `build/eod.ps1`: înainte de push, compilarea Release fără avertismente, testele unitare și de arhitectură, testele Pester ale build-ului de kit și scanarea dependențelor vulnerabile (`SEC-04`); integrarea SQL pe SQL Server real (cu migrațiile pe bază goală și pe baza din versiunea anterioară, `MIG-07`) după push, în fundal, iar la kit înainte de push, cu toate proiectele. Push-ul îl face numai scriptul: orice eșec îl oprește (la fel tagul), iar un commit local făcut înainte se repară înainte să ajungă pe `main`. Pe GitHub rulează automat doar `ci-web.yml` (lint, formatare, tipuri, Vitest), la schimbările de UI; `ci.yml` rulează doar la cerere, iar fără CI verde nu se unește un pull request. Hook-ul `.githooks/pre-commit` prinde înainte de commit ce ar pica mai târziu și nu se ocolește cu `--no-verify`. Cum rulează fiecare: [anexa de rulare](Verificari_Rulare.md), secțiunea 1.
- Motiv: O greșeală găsită la client costă mai mult decât una oprită la commit.
- Sursă: DECIZIE-PROPRIE: deciziile lui Aurelian din 29.11, 05.12, 09.12, 13.12 și 24.12.2026 ([anexa de rulare](Verificari_Rulare.md), secțiunea 2)
- Verificare: `build/eod.ps1`, `.githooks/pre-commit`, `ci-web.yml`

## GIT-05 — Versiunea produsului are 5 componente: `AAAA.LL.Major.Release.ServicePack`
- Nivel: O
- Detalii: De exemplu `2026.11.8.2.3`; fiecare versiune livrată are tag în Git și pachet de instalare reproductibil. Formele mai scurte se compară completate cu zero.
- Motiv: Installer-ul și suportul trebuie să poată spune exact ce versiune rulează la un client și din ce commit a fost construită.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: build-ul kitului (`build/eod.ps1 -Kit`), care pune tagul; altfel manual la revizuire

## GIT-06 — Kitul se construiește la cerere, nu la fiecare commit
- Nivel: O
- Detalii: Kitul se construiește când lucrul e gata de testare. Livrarea obișnuită a unui task (`build/eod.ps1`) face numai commit și push, fără kit și fără tag. Livrarea cu kit (`build/eod.ps1 -Kit`), numai la cererea responsabilului proiectului, rulează înainte de push integrarea SQL cu toate proiectele, apoi construiește kitul din commitul trimis, îl verifică și pune pe commit tagul cu versiunea kitului; instalarea de test se actualizează manual din kit. Un kit primește întotdeauna tag, iar un tag de versiune există numai pentru un kit. Procedura: [ghidul de instalare, 3.2 și 3.5](../../08-instalare-actualizare/GHID_INSTALARE_ACTUALIZARE.md).
- Motiv: Kitul la fiecare commit lungea livrarea la 20 de minute fără să fie instalat de cineva.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 09.12.2026
- Verificare: `build/eod.ps1` (fără `-Kit` nu construiește kit și nu pune tag)
