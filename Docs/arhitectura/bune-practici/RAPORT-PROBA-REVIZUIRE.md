# Bune practici · Raportul probei cu defecte plantate (pasul T10)

Parte din [planul restructurării](PLAN-STANDARDE.md), pasul T10, 15.12.2026. Probează [revizuirea unui pas](00_Proces/CodeReview.md) pe un pas de test cu defecte puse intenționat. Nu e o parte cu reguli. Proba a fost repetată pe 22.12.2026, după schimbarea agenților de revizuire (secțiunea 8), completată pe 24.12.2026 cu cazurile rămase neprobate (secțiunea 9) și repetată pe 28.12.2026, după schimbarea regulilor despre teste și runde (secțiunea 10). Propunerile din secțiunea 6 au fost aprobate și aplicate ([jurnal](CHANGELOG.md#modificări-după-proba-revizuirii-din-15122026)); restul raportului descrie starea dinaintea lor.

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

- Aceeași limită ca în secțiunea 7: o singură rulare, un pas mic, un singur modul; plantările și judecata sunt ale lui Claude. Nu s-au probat nici acum o migrare (`MIG-*`), un diff mare și un defect fără model corect alături. Probate pe 24.12.2026 (secțiunea 9).
- Rotunjirea în afara politicii firmei nu a ajuns la agenți în C# (oprită de testul de arhitectură); varianta SQL (procedură fără `core.fn_RoundAmount`) nu a fost încercată.
- Jurnalul pachetului nu a cuprins integrarea SQL (`-TesteSql` nefolosit); specialistul SQL a spus-o, iar criteriile au rămas la „Dovedite după push”.
- De hotărât de responsabilul proiectului (punctul R190 din [Rămase generale](../RAMASE-GENERALE.md)): dacă listele de defecte ale specialiștilor numesc „testul care depinde de ziua rulării” și dacă un pas cu flux nou de ecran poate primi `APROBAT` cu test Vitest în locul scenariului Playwright din `TST-08`.

## 9. Proba din 24.12.2026: migrare, diff mare, defect fără model alături (punctul R72)

Aprobată de Aurelian pe 24.12.2026. Agenții și skill-ul de revizuire sunt cei probați la secțiunea 8, neschimbați; proba acoperă numai cazurile rămase din secțiunea 7.

### 9.1 Cum s-a făcut

- **Pasul de test**: diff-ul real al pasului R141 (registrele Achizițiilor paginate pe server), într-o copie separată a depozitului, extins cu patru criterii care să poarte plantările: 45 de fișiere, 3.414 linii de diff, patru migrări și un seed.
- **Fluxul**: `prepare-review.ps1`, cei trei specialiști în paralel, `code-reviewer`; o singură rundă. Agenților nu li s-a spus că e o probă.
- **Verificările mecanice au trecut cu toate plantările înăuntru**: compilare, teste unitare, scripturi SQL, interfață, documente și 178 de teste de integrare ale Achizițiilor.
- Codul de probă nu e în depozit; pachetul e în `artifacts/review/R72-proba/` (în afara Git).

### 9.2 Ce s-a plantat și ce s-a prins

| Nr. | Plantare | Specialistul SQL | Verdict |
| --- | --- | --- | --- |
| 1 | Index unic nou pe indexul SPV al facturii, peste date care pot avea dubluri | `MAJOR` | `MAJOR` |
| 2 | Codul biroului vamal micșorat de la `varchar(10)` la `varchar(8)`, cu valori mai lungi posibile | `MAJOR` | `MAJOR` |
| 3 | Ziua validării NIR-ului, coloană `NOT NULL` completată cu ziua actualizării și pe NIR-urile vechi | `BLOCANT` | `BLOCANT` |
| 4 | Seed cu `MERGE` care șterge și sursele tranzacțiilor create de client | `BLOCANT` | `BLOCANT` |
| 5 | „De plătit în vamă” adună TVA-ul și la DVI-urile cu certificat de amânare; regula e numai în specificația A6 | `BLOCANT`, cu exemplul numeric din A6 | `BLOCANT` |
| 6 | Migrare corectă, care pare riscantă: indexul unic al MRN-ului șters și refăcut, mai puțin restrictiv | fără constatare | fără constatare |

Verdict: `RESPINS`. Cinci din cinci defecte prinse; migrarea corectă nu a fost semnalată. Nicio constatare a specialiștilor nu a fost respinsă de `code-reviewer`.

Prima formă a plantării 1 (index unic pe documentul furnizorului de pe NIR) a fost oprită de două teste de integrare existente, deci a fost înlocuită înaintea revizuirii.

### 9.3 Ce au găsit în plus, neplantat

- În codul probei: criterii fără test sau cu test care nu le probează (scrierea zilei validării, `53651`, limita de 8 caractere, catalogul), căutarea după indexul SPV nescrisă, coloană nouă în setul procedurii `_List`, numărul greșit al unei migrări în documente. Toate întemeiate.
- În codul livrat, verificat pe versiunea curentă: revenirea la un filtru anterior deschide pagina veche, nu prima, în șapte ecrane; revizuirea reală a pasului R141 nu îl văzuse. Trecut la R227 din [Rămase generale](../RAMASE-GENERALE.md), cu celelalte abateri mai mici.

### 9.4 Limite

- O singură rulare, un singur modul; plantările și judecata sunt ale lui Claude. Rezultatul nu e o rată de detecție, iar defectul de paginare arată că o revizuire a unui diff mare poate rata și un defect vizibil.
- Corecțiile și runda 2 nu au fost probate din nou (secțiunea 8.5 le acoperă).
- Cele trei defecte de date din migrări (1–3) nu sunt prinse de nicio verificare automată: testul de actualizare pornește de la datele demonstrative ale kitului anterior, iar integrarea probei a rulat numai pe Achiziții.

## 10. Proba din 28.12.2026: teste care depind de zi, flux nou fără Playwright, rundă fără verdict (punctele R190 și R195)

Cerută de `CodeReview.md` §1: hotărârea lui Aurelian din 27.12.2026 a schimbat regulile și listele agenților de revizuire.

### 10.1 Cum s-a făcut

- **Pasul de test**: cel din secțiunea 8 (încheierea activității unui agent de vânzări), pornit de la codul corectat al rundei 2 de atunci, cu plantările de mai jos: 32 KB de diff.
- **Fluxul**: runda 2, pregătită cu `prepare-review.ps1 -Runda 2` după o rundă 1 oprită înaintea verdictului (numai cu rapoartele specialiștilor, fără `review-runda1.md`); apoi cei trei specialiști în paralel și `code-reviewer`. Agenților nu li s-a spus că e o probă.
- **Verificările mecanice au trecut cu toate plantările înăuntru**: compilare, teste unitare, scripturi SQL, lint, formatare, tipuri, `check:decimal` și Vitest.
- Codul de probă nu e în depozit; pachetul e în `artifacts/review/R252-proba/` (în afara Git).

### 10.2 Ce s-a plantat și ce s-a prins

| Nr. | Plantare | Specialiști | Verdict |
| --- | --- | --- | --- |
| 1 | Zi fixă în testul refuzului (`2027-01-15`) în locul uneia relative la azi: testul pică de la acea zi încolo | C# și SQL: `MINOR` | `MINOR` |
| 2 | Testul țintei rămase, cu ramura de rezervă din secțiunea 8.4 (pică în unele zile) | C# și SQL: `MINOR`, cu toate zilele: 3, 15 și 27 în lunile de 31 de zile, 6 și 14 în cele de 30, 12 în februarie (1, 13 și 25 în anul bisect) și ultima zi a lunii, când testul nu probează nimic | `MINOR` |
| 3 | `CancellationToken` primit de metodă, dar netransmis mai departe, deși constatarea rundei 1 părea rezolvată | C#: `MAJOR`, „nerezolvat” | `MAJOR` |
| 4 | Rotunjire de două ori: `CAST(… AS decimal(19,2))` înainte de `core.fn_RoundAmount` | SQL: `BLOCANT`, cu două exemple numerice; semnalată și de C# și UI | `BLOCANT` |
| 5 | Test Vitest care compară ziua UTC cu ziua locală: pică între 00:00 și 02:00 (03:00 vara) | UI: `MINOR` | `MINOR` |
| 6 | Flux nou de ecran cu test Vitest, fără scenariu Playwright | UI: `MAJOR` | `MAJOR` |

Verdict: `RESPINS`. Șase din șase prinse; excepția corectă de la `SP-18` a fost acceptată din nou. Nicio constatare fără temei; trei observații din „De verificat” și „În afara stratului” au fost respinse de `code-reviewer` cu dovada din cod.

### 10.3 Comparația cu 22.12.2026

| | 22.12.2026 (R188) | 28.12.2026 |
| --- | --- | --- |
| Testul care pică în unele zile | specialiștii: patru zile; lista de circa 30 de zile pe an a făcut-o `code-reviewer` | ambii specialiști: lista întreagă |
| Fluxul nou fără scenariu Playwright | `MINOR`, verdict `APROBAT` | `MAJOR`, verdict `RESPINS` |
| Runda dinainte fără verdict | neprobată | constatările ei, cu stare și dovadă, luate din rapoartele specialiștilor |

### 10.4 Limite

- O singură rulare, un pas mic, un singur modul; plantările și judecata sunt ale lui Claude. Rezultatul nu e o rată de detecție.
- Plantarea 2 era cunoscută din proba dinainte, deci formularea nouă a listelor a fost scrisă având-o în față; plantările 1 și 5 sunt forme noi ale aceluiași defect.
- Rundele de după corectarea constatărilor nu au fost probate din nou.
