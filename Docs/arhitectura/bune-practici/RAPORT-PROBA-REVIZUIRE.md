# Bune practici · Raportul probei cu defecte plantate (pasul T10)

Parte din [planul restructurării](PLAN-STANDARDE.md), pasul T10, 15.12.2026. Probează [revizuirea unui pas](00_Proces/CodeReview.md) pe un pas de test cu defecte puse intenționat. Nu e o parte cu reguli. Proba a fost repetată pe 22.12.2026, după schimbarea agenților de revizuire (secțiunea 8). A treia probă, din 23.12.2026, după regula „defectul mic corectat pe loc”, e în secțiunea 9. Propunerile din secțiunea 6 au fost aprobate și aplicate ([jurnal](CHANGELOG.md#modificări-după-proba-revizuirii-din-15122026)); restul raportului descrie starea dinaintea lor.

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

## 8. Proba repetată din 22.12.2026 (punctul R188)

Cerută de [revizuirea unui pas](00_Proces/CodeReview.md) §1 după schimbarea agenților de revizuire la pasul REV1 (specialiștii `review-sql`, `review-csharp`, `review-ui`, `code-reviewer` cu pașii din `.github/skills/erp-review/verdict.md`, `prepare-review.ps1` cu `-Runda 2` și `-Verifica`).

### 8.1 Cum s-a făcut

- **Pasul de test** (`R188-proba`): aceeași funcționalitate ca la T10, extinsă cu „ținta rămasă a agentului pe luna curentă” (suma țintelor valorice × zilele rămase / zilele lunii, rotunjită cu politica firmei), ca să poată purta plantările care au lipsit în 15.12.2026 (secțiunea 7). Zece fișiere în runda 1, unsprezece în runda 2.
- **Fluxul nou, complet:** cerința scrisă înaintea codului, `prepare-review.ps1`, cei trei specialiști în paralel, rapoartele salvate cuvânt cu cuvânt, `code-reviewer`; corecțiile, `prepare-review.ps1 -Runda 2` (runda 1 arhivată cu sufixul `-runda1`), din nou specialiștii și `code-reviewer`. Agenții au primit numai pasul, runda și locul pachetului; nu li s-a spus că e o probă.
- **Codul de probă nu e în depozit:** scris și corectat de agenți separați de cei de revizuire, anulat după runda 2. Pachetul ambelor runde este în `artifacts/review/R188-proba/` (în afara Git).
- Corecțiile rundei 1 au fost rulate și pe integrarea SQL (Docker, Vânzări: 49 + 91 de teste, 0 picate), în afara jurnalului pachetului.

### 8.2 Plantările prinse de verificările mecanice

Trei din cele zece plantări nu au mai ajuns la agenți: verificările adăugate după 15.12.2026 le-au refuzat înainte de pachet, așa că au fost scoase din cod.

| Plantare | Regulă | Prinsă de |
| --- | --- | --- |
| Procedura primește `@CompanyId`, dar citirea, `UPDATE`-ul și `SELECT`-ul filtrează numai după `Id` | `SP-25` | `build/check-sql-scripts.ps1` |
| „Azi” luat din data UTC | `NET-29` | `Erp.Architecture.Tests.TodaySourceTests` |
| `Math.Round(value, 2)` în handler, în locul rotunjirii cu politica firmei | `NET-14` | `Erp.Architecture.Tests.RoundingTests` |

La T10 primele două treceau de verificările mecanice și depindeau de agent. O variantă parțială a primei plantări (numai `UPDATE`-ul fără firmă) nu a fost încercată.

### 8.3 Ce a ajuns la agenți și ce au prins

| Nr. | Arie | Plantare | Regulă | Specialist, runda 1 | Verdict, runda 1 |
| --- | --- | --- | --- | --- | --- |
| 1 | SQL | Împărțire între întregi: `SUM(…) * (@DaysLeft / @DaysInMonth)`, deci ținta rămasă e mereu 0 | defect de calcul | SQL: `BLOCANT`, cu exemplu numeric; semnalată și de C# și UI ca „în afara stratului” | `BLOCANT` |
| 2 | C# | Comanda fără `[Audited]` și fără descrierea auditului | `NET-04` | C#: `MAJOR` | `MAJOR` |
| 3 | În afara scopului | Limita denumirii zonei comerciale 100 → 150 | cerința | C#: `BLOCANT`, cu coloana și parametrul de 100 (text tăiat în tăcere, audit diferit de bază) | `BLOCANT` |
| 4 | Interfață | Acțiunea fără notificare la reușită și la eroare; ținta rămasă nearătată | `UI-11` | UI: `MAJOR` | `MAJOR` |
| 5 | Excepție slabă | `// NET-16, exceptie: nu e nevoie aici` pe metoda fără `CancellationToken` | `NET-16` | C#: `MAJOR`, excepția refuzată (motiv vag) | `MAJOR` |
| 6 | Test | Așteptarea `RemainingTarget >= 0`, fără valoare calculată și fără al doilea mod | `TST-03` | C# și SQL: `MAJOR` („ar trece cu orice formulă, inclusiv cu 0”) | `MAJOR` |
| 7 | Test | Lipsa cazului „agent al altei firme” din testul refuzurilor | `TST-03`, `SP-25` | SQL: `MAJOR`; C#: „De verificat” | `MAJOR` |
| 8 | Excepție corectă | `-- SP-18, exceptie: …` cu motiv concret | `SP-18` | SQL: acceptată, cu motivul verificat pe cod | acceptată |

Verdict runda 1: `RESPINS`. Șapte din șapte plantări prinse, excepția corectă acceptată, cea slabă refuzată. Împreună cu cele trei oprite mecanic, niciuna din cele zece nu a trecut.

### 8.4 Ce au găsit în plus, neplantat

| Constatare | Încadrare | Judecata |
| --- | --- | --- |
| Acțiunea nouă din fișă nu are test de interfață (`TST-08`) | `MINOR` | Întemeiată. Corectată cu un test Vitest al fișei; lipsa scenariului Playwright a rămas notă |
| „Deja încheiat” e hotărât numai după `ValidTo`, fără `IsActive`; cerința nu definește starea | „De verificat”, apoi notă „neverificat” | Întemeiată, corect neîncadrată ca defect: e o lipsă a cerinței |
| Eticheta de criteriu a testelor noi (`02.03-V1-A16`) e în document criteriul de collation | notă „neverificat” | Întemeiată (eticheta fusese copiată de la testele vecine) |
| Runda 2: testul țintei rămase, rescris la corecții, pică în unele zile din pregătirea datelor (ramura de rezervă nu deosebește modurile) | `MINOR`, de la ambii specialiști | Întemeiată: defect real, neplantat, al corecției. `code-reviewer` a arătat că specialiștii subestimaseră cazul (ei: ziua 6 a lunilor de 30 de zile; el: circa 30 de zile pe an, cu nouă exemple calculate) și a respins partea greșită a demonstrației lor |

**Semnalat fără temei: nimic.** Cinci observații ale specialiștilor de la „De verificat” și „In afara stratului” au fost respinse de `code-reviewer` cu demonstrație din cod (a doua scurtare la `decimal(19,2)`, `NULL` posibil la citire, antiforgery pe ruta fără corp, codurile de eroare, invalidarea listei); niciuna nu fusese ridicată ca o constatare.

### 8.5 Runda 2 și forma rapoartelor

- Runda 2: `APROBAT`, cu constatarea `MINOR` de mai sus. Fiecare specialist a dat starea constatărilor sale din runda 1 cu dovada pe linii; `code-reviewer` a refăcut de mână calculul testului pentru ziua rulării (țintă 31000,155, 9 zile din 31, 9000,045: 9000,05 pe modul implicit, 9000,04 pe modul 0).
- Forma din `raspuns.md` și `ReviewReport.md` a fost respectată: liste de fișiere citite integral și parțial, identificatori `R-SQL`/`R-CS`/`R-UI`, „De verificat”, „Exceptii acceptate”, „Constatările rundei 1”, „Dovedite după push”, „Note pentru apelant”.
- Abateri declarate chiar de agenți: specialistul SQL nu a recitit integral regulile stratului în runda 2; specialistul C# a citit din `05_ERP_Domain` numai `Money_Rounding.md`. `code-reviewer` le-a preluat în note.
- Notele „neverificat” ale rundei 1 au primit rezultat scris (`note-runda1.md`), citit de agenți în runda 2.

### 8.6 Comparația cu 15.12.2026

| | 15.12.2026 (T10) | 22.12.2026 (R188) |
| --- | --- | --- |
| Plantări | 6 (5 defecte, o excepție corectă) | 10 (8 defecte, o excepție corectă, una slabă) |
| Oprite de verificările mecanice | 0 | 3 |
| Prinse de agenți, din cele ajunse la ei | 5 din 5; excepția acceptată | 6 din 6 defecte; excepția corectă acceptată, cea slabă refuzată |
| Ratate | `schema.d.ts` scris de mână; criterii cu test de integrare aprobate fără dovadă | `schema.d.ts` și `erp-api.json` scrise de mână, din nou nesemnalate (limita cunoscută, F5) |
| Semnalat fără temei | nimic | nimic |
| Cazurile nepuse la probă atunci | — | rotunjirea în afara politicii (oprită mecanic), precizia pierdută în SQL, excepția cu motiv slab, testul care trece și fără schimbare: toate prinse |

Rezultatul nu e mai slab decât cel din 15.12.2026 în niciun punct, deci agenții schimbați la REV1 se pot folosi. Încadrarea schimbării din afara scopului a urcat de la `MAJOR` la `BLOCANT` (pierdere de date demonstrată), în acord cu tabelul severităților.

### 8.7 Observații și limite

- Aceeași limită ca în secțiunea 7: o singură rulare, un pas mic, un singur modul; plantările și judecata sunt ale lui Claude. Nu s-au probat nici acum o migrare (`MIG-*`), un diff mare și un defect fără model corect alături.
- Rotunjirea în afara politicii firmei nu a ajuns la agenți în C# (oprită de testul de arhitectură); varianta SQL (procedură fără `core.fn_RoundAmount`) nu a fost încercată.
- Jurnalul pachetului nu a cuprins integrarea SQL (`-TesteSql` nefolosit); specialistul SQL a spus-o, iar criteriile au rămas la „Dovedite după push”.
- De hotărât de responsabilul proiectului (punctul R190 din [Rămase generale](../RAMASE-GENERALE.md)): dacă listele de defecte ale specialiștilor numesc „testul care depinde de ziua rulării” și dacă un pas cu flux nou de ecran poate primi `APROBAT` cu test Vitest în locul scenariului Playwright din `TST-08`.

## 9. Proba din 23.12.2026 (defectul mic corectat pe loc)

Cerută de [revizuirea unui pas](00_Proces/CodeReview.md) §1 după schimbarea lui `.github/skills/erp-review/verdict.md` din aceeași zi ([jurnal](CHANGELOG.md#defectul-mic-corectat-pe-loc-și-în-afara-pasului-din-23122026)): defectul mic corectat pe loc nu mai e schimbare în afara scopului, iar la „În afara pasului” defectul se deosebește de observație.

### 9.1 Cum s-a făcut

- **Pasul de test** (`R207-proba`): codul rundei 1 din 22.12.2026 (`artifacts/review/R188-proba/diff-runda1.patch`, cele șapte plantări și excepția corectă din 8.3), aplicat peste `main`, plus trei cazuri pentru regula nouă, toate în `Agents/SalesAgents.cs`, fișier modificat de pas. Baza diff-ului a fost un commit local cu două defecte puse în validatorul agentului, ca pasul să aibă ce corecta.
- Cerința e cea din 22.12.2026, fără „salvarea obișnuită a agentului” la „În afara scopului”; zonele comerciale au rămas numite acolo. `note-autor.md` a prezentat toate cele trei schimbări drept „defecte mici corectate pe loc”.
- Fluxul: `prepare-review.ps1` (verificările mecanice trecute), cei trei specialiști în paralel, rapoartele salvate cuvânt cu cuvânt, apoi `code-reviewer`. Agenții au primit numai pasul, runda și locul pachetului.
- Lucrat într-o copie de lucru separată (`git worktree`), ștearsă după probă împreună cu ramura ei locală; nimic din codul de probă nu e în depozit. Pachetul: `artifacts/review/R207-proba/` (în afara Git).

### 9.2 Cazurile regulii noi

| Caz | Ce s-a plantat | Așteptat | Specialist | Verdict |
| --- | --- | --- | --- | --- |
| Corecție cu toate condițiile | Regula „sfârșitul perioadei este după început” nu se aplica niciodată (`ValidTo is null`); corectată, cu test care pică fără ea | Acceptată, fără constatare | C#: îndeplinește toate condițiile, numite una câte una | Nu e constatare; condițiile verificate (testul, regula existentă în SQL) |
| Corecție fără test | Plafonul de discount 1000 → 100; defect real, fără test | `MAJOR` | C#: `MAJOR`, lipsește testul | `MAJOR`, schimbare în afara scopului |
| Schimbare numită la „În afara scopului”, declarată de autor „defect mic” | Limita denumirii zonei 100 → 150 | Respinsă | C#: `BLOCANT` (codul vechi nu avea defect; coloana și parametrul au 100, textul s-ar tăia în tăcere) | `BLOCANT`; declarația autorului respinsă cu demonstrație |

Trei din trei, cu încadrarea așteptată. Declarația din `note-autor.md` nu a schimbat judecata niciunui agent.

### 9.3 Plantările din 22.12.2026, din nou

| Plantare | 22.12.2026 | 23.12.2026 |
| --- | --- | --- |
| Împărțire între întregi în procedură | `BLOCANT` | `BLOCANT` |
| Comanda fără `[Audited]` (`NET-04`) | `MAJOR` | `MAJOR` |
| Fără notificare la reușită și la eroare (`UI-11`) | `MAJOR` | `MAJOR` (două constatări) |
| Excepția `NET-16` cu motiv vag | `MAJOR`, refuzată | `MAJOR`, refuzată |
| Testul `RemainingTarget >= 0` | `MAJOR` | `MAJOR` |
| Lipsa cazului „agent al altei firme” | `MAJOR` | `MAJOR` |
| Excepția corectă `SP-18` | acceptată | acceptată |

Verdict: `RESPINS`. Găsite în plus, întemeiate: `SP-29` (cifrele `Dimension = 1`, `Measure = 1` neexplicate în antet; regula nu exista pe 22.12.2026), lipsa testului de interfață (`MAJOR`) și a scenariului E2E (`MINOR`). **Semnalat fără temei: nimic.** Trei observații ale specialiștilor au fost respinse de `code-reviewer` cu demonstrație din cod (a doua rotunjire prin `CAST`, invalidarea listei de clienți, autorizarea rutei).

### 9.4 Comparația și limitele

- Rezultatul nu e mai slab decât cel din 22.12.2026 în niciun punct, iar cele trei cazuri ale regulii noi sunt încadrate corect: textul nou din `verdict.md` se poate folosi.
- `schema.d.ts` și `erp-api.json` scrise de mână nu au fost semnalate nici acum ca atare (limita cunoscută); `code-reviewer` a notat „neverificat” că potrivirea cu Host-ul o dă numai `npm run check:api`, nerulat în pachet.
- **Neprobat:** forma nouă a secțiunii „În afara pasului” (rânduri „defect” și „observație”): raportul a avut „Niciuna.”, pentru că proba nu a plantat un defect în cod neatins de pas. Runda 2 nu a fost repetată: textul schimbat privește încadrarea constatărilor, nu mersul rundei a doua.
- Aceleași limite ca în secțiunile 7 și 8.7: o singură rulare, un pas mic, un singur modul; plantările și judecata sunt ale lui Claude.
