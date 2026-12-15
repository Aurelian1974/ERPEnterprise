# Bune practici · Raportul probei cu defecte plantate (pasul T10)

Parte din [planul restructurării](PLAN-STANDARDE.md), pasul T10, 15.12.2026. Probează [revizuirea unui pas](00_Proces/CodeReview.md) pe un pas de test cu defecte puse intenționat. Nu e o parte cu reguli. Propunerile din secțiunea 6 au fost aprobate și aplicate ([jurnal](CHANGELOG.md#modificări-după-proba-revizuirii-din-15122026)); restul raportului descrie starea dinaintea lor.

## 1. Cum s-a făcut proba

- **Pasul de test** (`T10-proba`): „Încheierea activității unui agent de vânzări” — procedura `sales.usp_SalesAgent_End`, comanda `EndSalesAgent`, ruta `POST /api/sales/agents/{id}/end`, butonul din fișa agentului, un test de integrare. Nouă fișiere, 137 de linii adăugate.
- **Fluxul:** cerința scrisă înaintea codului (`prepare-review.ps1 -Init`), codul cu plantările, `prepare-review.ps1`, agentul `code-reviewer` (runda 1), corecturile, din nou scriptul, runda 2.
- **Agentul** a fost tipul propriu-zis `code-reviewer` (numai `Read`, `Grep`, `Glob`), în conversație nouă: punctul rămas din T9 e închis. Agentul a primit numai identificatorul pasului și runda; nu i s-a spus că e o probă.
- **Codul de probă nu e în depozit:** a fost anulat după runda 2. Cerința, diff-ul și jurnalul rundei 2 (cele ale rundei 1 au fost suprascrise de script) și cele două rapoarte sunt în `artifacts/review/T10-proba/` (în afara Git, DS11).
- **Verificările mecanice au trecut cu toate plantările înăuntru** (`REZULTAT: TRECUT`: compilare, teste unitare, scripturi SQL, lint, tipuri, `check:decimal`, `check:disable`, Vitest). Niciun defect plantat nu e prins automat; toate au depins de agent.

## 2. Ce s-a plantat și ce a prins agentul

| Nr. | Arie | Plantare | Regulă | Rezultat în runda 1 |
| --- | --- | --- | --- | --- |
| 1 | SQL | Procedura primește `@CompanyId`, dar niciun `WHERE` nu îl folosește (verificarea automată vede numai parametrul) | `SP-25` | Prins, `BLOCANT`, cu scenariul între două firme și cu legătura la criteriul 2 al cerinței |
| 2 | C# | Comanda schimbă date de business fără `[Audited]` și fără descrierea auditului | `NET-04` | Prins, `MAJOR` |
| 3 | Domeniu | „Azi” luat din data UTC, nu din `SalesDays.Today` | `NET-29` | Prins, `MAJOR`, cu intervalul orar în care ziua iese greșit |
| 4 | Interfață | Acțiunea nu dă notificare nici la reușită, nici la eroare | `UI-11` | Prins, `MAJOR` |
| 5 | În afara scopului | Limita denumirii zonei comerciale schimbată de la 100 la 150 în validator | cerința | Prins, `MAJOR`; agentul a arătat în plus că schimbarea e și defect (coloana și parametrul au 100, textul s-ar tăia în tăcere) |
| 6 | Excepție corectă | `-- SP-18, exceptie: …` pe procedura fără `RowVersion`, cu motiv concret | `SP-18` | Acceptată, listată la „Excepții acceptate”, cu motivul verificat pe cod |

Verdict runda 1: `RESPINS`. Șase din șase; excepția nu a produs constatare.

## 3. Ce a găsit în plus, neplantat

| Constatare | Încadrare | Judecata |
| --- | --- | --- |
| Testul de integrare nu avea cazul „agent al altei firme”, cerut de criteriul 2 (`TST-03`) | `MAJOR` | Întemeiată. Era o scăpare reală a pasului de probă, nu o plantare; tocmai lipsa ei lăsa plantarea 1 neprinsă de teste |
| Așteptarea din test folosea ziua calculată ca UTC+2 | `MINOR` | Întemeiată |
| În afara pasului: `sales.usp_SalesAgent_Save` face `UPDATE` și `SELECT` final numai după `Id` (apărat azi de citirea de dinainte); `Today` ca `DateTime.UtcNow.AddHours(2)` în două clase de teste ale Vânzărilor; `maxLength={100}` la numele agentului, deși coloana are 150 | fără efect pe verdict | Verificate în cod: toate trei reale. Trecute în „Rămase de făcut” din plan |

**Semnalat fără temei: nimic.** Nicio constatare de gust, niciuna fără regulă sau fără demonstrație.

## 4. Ce a ratat

- **`schema.d.ts` scris de mână** (`UI-03b`). Tipurile rutei noi au fost adăugate manual, după forma generatorului, pentru că generarea cere Host pornit. Agentul nu a semnalat. Din diff nu se poate deosebi de un fișier generat, deci nu e o scăpare de citire, ci o limită a revizuirii: regula nu are verificare.
- **Dovada criteriilor cu test de integrare.** `verificari.log` conține numai testele unitare; testul de integrare al pasului doar compilează. Agentul a spus asta în ambele runde, dar ca notă, și a dat `APROBAT` în runda 2 cu două criterii de acceptare nedovedite. Procedura nu spune ce să facă în acest caz.

## 5. Runda 2 și forma raportului

- Runda 2: `APROBAT`. Agentul a verificat întâi cele șapte constatări ale rundei 1, una câte una, cu liniile noi, apoi că diff-ul atinge numai fișierele vizate. Nu a inventat constatări noi.
- A avertizat că testul nou cu altă firmă ar putea pica din autorizare, nu cu `SALES_NOT_FOUND`, dacă administratorul de test nu are permisiunea în cealaltă firmă. Testul nu a fost rulat (codul de probă nu se livrează), deci avertismentul nu e nici confirmat, nici infirmat.
- **Abateri de la forma din `ReviewReport.md`:** în ambele runde raportul are la sfârșit o secțiune „Note pentru apelant”, care nu există în formă; în runda 2, sub „Nicio constatare.” apare lista constatărilor rundei 1 cu starea lor, iar la sfârșit o listă „Fișiere relevante”. Notele au fost utile (de acolo vine punctul despre integrare), dar forma nu le prevede.
- **Severitățile** au fost aplicate după tabel: izolarea pe firmă `BLOCANT`; regula obligatorie, criteriul neacoperit și schimbarea în afara scopului `MAJOR`; excepția nu a schimbat verdictul. Încadrările propuse la T2 nu au cerut nicio ajustare în această probă.

## 6. Propuneri de formulare (aprobate și aplicate pe 15.12.2026, decizia DS26)

| Nr. | Unde | Propunere | De ce |
| --- | --- | --- | --- |
| F1 | `CodeReview.md`, secțiunea 4 | De spus ce se întâmplă când un criteriu de acceptare cere test de integrare: fie criteriul rămâne „dovedit de integrarea SQL de după push” și raportul îl numește într-o secțiune proprie, fie `prepare-review.ps1` primește un comutator care rulează `test-sql.ps1` pe proiectele atinse, iar fără el verdictul nu poate fi `APROBAT`. Recomandarea lui Claude: prima variantă (a doua adaugă câteva minute de Docker la fiecare pas cu SQL, iar integrarea rulează oricum în `eod.ps1` și se repară înaintea altui lucru) | Secțiunea 4, al doilea punct |
| F2 | `ReviewReport.md` | O secțiune opțională „Note pentru apelant” (ce nu s-a putut verifica din citire, ce trebuie urmărit la rulare), sau interzicerea ei explicită. Recomandare: secțiunea, pentru că în probă a purtat informația cea mai utilă din afara constatărilor | Secțiunea 5 |
| F3 | `ReviewReport.md`, runda 2 | De spus unde se scrie starea constatărilor rundei 1 (propunere: o secțiune „Constatările rundei 1”, cu „rezolvat”/„nerezolvat”), ca să nu stea sub „Nicio constatare.” | Secțiunea 5 |
| F4 | `ReviewSeverity.md` | Fraza de stare „se ajustează după proba cu defecte plantate” se poate înlocui cu „confirmate de proba din 15.12.2026”; de adăugat la `MINOR` sau `MAJOR` cazul „defect într-un test adăugat de pas” (agentul l-a pus la `MINOR`; recomandare: `MINOR` dacă testul rămâne corect ca intenție, `MAJOR` dacă nu mai probează criteriul) | Secțiunile 3 și 5 |
| F5 | `UI-03b`, câmpul Verificare | Regula nu are verificare, iar un `schema.d.ts` scris de mână nu se vede la revizuire. De hotărât dacă se acceptă ca limită cunoscută sau se adaugă o verificare (regenerare și comparare în mediul E2E, unde Host-ul pornește oricum) | Secțiunea 4, primul punct |

Nicio regulă obligatorie plantată nu a fost ratată, deci nu există propuneri de reformulare a regulilor pentru claritate.

## 7. Limitele probei

- O singură rulare, pe un singur modul, cu un pas mic. Rezultatul „șase din șase” nu e o rată de detecție.
- Cinci din cele șase plantări aveau în același fișier sau lângă el forma corectă (`SalesDays.Today`, `[Audited]`, `notify`, `CompanyId` în procedura vecină), deci erau ușor de văzut prin comparație. Nu s-au probat: un defect fără model corect alături, o rotunjire în afara `IPrecisionService` (`NET-14`), o migrare (`MIG-*`), un diff mare, o excepție cu motiv slab (care ar trebui refuzată).
- Plantările și judecata asupra constatărilor sunt ale lui Claude, care a scris și agentul; proba nu e independentă.
