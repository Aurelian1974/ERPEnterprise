# Bune practici · Jurnalul modificărilor

Parte din [Bune practici](BUNE_PRACTICI.md): ce s-a schimbat la fiecare regulă, de ce și cine a validat. Starea fiecărei revizuiri e în [index](BUNE_PRACTICI.md#stare-și-istoric). O revizuire nouă se adaugă sus. Tabelele de mai jos au fost mutate din index pe 15.12.2026 (pasul T1 din [planul restructurării](PLAN-STANDARDE.md)), fără schimbări de conținut.

## Părțile integrării SQL din 31.12.2026

Făcută de Claude pe 31.12.2026, aprobată de Aurelian în aceeași zi. Nicio regulă nouă.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| [Cum rulează verificările](00_Proces/Verificari_Rulare.md) §3.2 | `Purchasing` rulează în 5 părți (două jumătăți fără notele de credit și notele de credit în trei), nu în două | Scriptul `build/test-sql.ps1` împarte notele de credit separat, iar textul spunea încă „două jumătăți” |

## Verificarea regulii SEC-02 din 28.12.2026

Făcută de Claude pe 28.12.2026 (R229 și R266 din [Rămase generale](../RAMASE-GENERALE.md)), aprobată de Aurelian în aceeași zi. Nicio regulă nouă.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `SEC-02`, [cum rulează verificările](00_Proces/Verificari_Rulare.md) §1.1, §1.3 | Secretele din Git sunt căutate automat de `build/check-secrets.ps1`, la orice commit și la fiecare livrare; jurnalele și mesajele de eroare rămân la revizuire | Scriptul rulează din R229, iar regula spunea încă „manual la revizuire” |

## Excepția regulii SQL-16a din 28.12.2026

Făcută de Claude pe 28.12.2026 (R248 din [Rămase generale](../RAMASE-GENERALE.md)), după hotărârea lui Aurelian din 27.12.2026.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `SQL-16a` | Excepție: cheile spre nomenclatoarele care nu se șterg, din lista testului `ForeignKeyIndexTests`, dacă nicio procedură nu ajunge la rânduri după ele. Verificarea devine automată, iar checklist-ul și instrucțiunea SQL o amintesc | Din 1.676 de chei, 588 nu aveau niciun index; 444, spre 63 de nomenclatoare, rămân așa: un index pe fiecare ar încetini scrierile fără să ajute vreo căutare (`SQL-18`) |

## Rundele revizuirii și testele din 28.12.2026

Făcută de Claude pe 28.12.2026 (R190 și R195 din [Rămase generale](../RAMASE-GENERALE.md)), după hotărârea lui Aurelian din 27.12.2026. Nicio regulă nouă. Probată din nou cu defecte plantate: [raportul probei](RAPORT-PROBA-REVIZUIRE.md), secțiunea 10.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| [Revizuirea](00_Proces/CodeReview.md) §3, §5, [raportul](00_Proces/ReviewReport.md) | O corecție făcută după rapoartele specialiștilor, dar înaintea verdictului, încheie runda: pachet nou și toți specialiștii. Rundele se numără fără limita de două în script (`prepare-review.ps1 -Runda <n>`), iar rapoartele rundei dinainte se citesc din fișierele cu sufixul `-runda<n-1>` | La R141, după corecție a repornit numai specialistul UI, iar procedura nu spunea dacă e admis |
| [Revizuirea](00_Proces/CodeReview.md) §4.6, [severitățile](00_Proces/ReviewSeverity.md) | Un flux nou de ecran fără scenariu Playwright e `MAJOR`, chiar dacă are test Vitest | `TST-08` e regulă recomandată, deci lipsa scenariului nu oprea verdictul |
| [Revizuirea](00_Proces/CodeReview.md) §4.6, listele specialiștilor | Un test al cărui rezultat depinde de ziua sau de ora rulării e constatare, cu zilele în care pică | În proba R188, un test corectat pica în circa 30 de zile pe an, iar specialiștii au găsit patru |

## Sursele regulilor de securitate din 25.12.2026

Făcută de Claude pe 25.12.2026 (R74 din [Rămase generale](../RAMASE-GENERALE.md)), aprobată de Aurelian în aceeași zi. Nicio regulă nouă. Ce spune fiecare sursă și ce rămâne decizie proprie: [raportul](RAPORT-BIBLIOGRAFIE-SECURITATE.md).

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `SEC-01`–`SEC-07` | Câmpul „Sursă”: foile OWASP, pagina Microsoft despre antiforgery și GDPR, în locul deciziei proprii | Regulile de securitate nu aveau nicio sursă citită. Deciziile înlocuite: `SEC-01`, `SEC-03`, `SEC-05` documentul inițial (14.11.2026); `SEC-02` același, precizat pe 03.12.2026; `SEC-04` revizuirea din 15.12.2026; `SEC-06`, `SEC-07` decizia DR5 (15.12.2026) |
| `SEC-01` | XML-ul din afară se citește cu DTD-ul refuzat | `OWASP-XXE`; codul, din R228 |
| `SEC-05` | La arhive, limita se aplică și conținutului dezarhivat | `OWASP-UPLOAD`; măsurat: un ZIP de 298 KB se desface în 300 MB; codul, din R228 |

## Ordinea livrării din 24.12.2026

Făcută de Claude pe 24.12.2026 (R71 din [Rămase generale](../RAMASE-GENERALE.md)), aprobată de Aurelian în aceeași zi. Nicio regulă nouă.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `GIT-04`, `GIT-06` | Verificările din `build/eod.ps1` trec înainte de push, nu înainte de commit; push-ul îl face numai scriptul. La fel în [checklist](00_Proces/DefinitionOfDone.md), [limitele agentului](00_Proces/AgentBoundaries.md) și [anexa de rulare](00_Proces/Verificari_Rulare.md) | Instrucțiunile cereau commit, push și abia apoi `eod.ps1`: codul ajungea pe `main` înaintea verificărilor |
| Repetarea compilării și a testelor în `prepare-review.ps1` și `eod.ps1` | Rămâne | Măsurat: cel mult 100 de secunde pe livrare; a doua rulare e ultima verificare înainte de `main` |

## Semnul % în mesajele THROW din 24.12.2026

Făcută de Claude pe 24.12.2026 (R222 din [Rămase generale](../RAMASE-GENERALE.md)), cu fraza aprobată de Aurelian în aceeași zi.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `SP-04` | În mesajul lui `THROW`, `%` se scrie `%%`; mesajul dat prin variabilă trece prin `core.fn_ThrowMessage`. Mesajele fixe și cele variabile sunt verificate automat în `build/check-sql-scripts.ps1` | Măsurat pe SQL Server 2022 și 2025: `THROW` citește `%` ca format, deci semnul se pierdea sau mesajul ajungea gol |

## Verificarea regulii NET-14 și starea excepțiilor din 24.12.2026

Făcută de Claude pe 24.12.2026 (R155 din [Rămase generale](../RAMASE-GENERALE.md)), cu textele aprobate de Aurelian în aceeași zi. Nicio regulă nouă.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `NET-14` | Detalii: ajutoarele comune pentru codul fără acces la serviciu. Verificare: automat, testul de arhitectură `RoundingTests`; la revizuire rămân motivul excepției, `double`/`float` și `Floor`/`Ceiling`/`Truncate` | Testul există din pasul G63, dar regula spunea „manual la revizuire” |
| `00_Proces/Exceptii.md` | §3: cifrele la zi și marcajele `NET-14`, `SQL-19`, `UI-19`, `SQL-16c` și `NET-16` | Starea era din 15.12.2026 |
| `00_Proces/Exceptii.md` §2, `PLAN-REVIZUIRE.md` | Comanda de regăsire a excepțiilor e `git grep` | `Select-String` nu are parametrul `-Recurse`, deci comanda veche se oprea cu eroare |

## Verificarea regulii NET-22 din 24.12.2026

Făcută de Claude pe 24.12.2026 (R152 din [Rămase generale](../RAMASE-GENERALE.md)), cu textul aprobat de Aurelian în aceeași zi. Nicio regulă nouă.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `NET-22` | Verificare: automat, testul de arhitectură `ConsumerTransactionTests`, pentru cererea tranzacției; la revizuire rămân poziția cererii față de prima scriere și interdicția altei tranzacții | Testul există din pasul G61, dar regula spunea „manual la revizuire” |

## Excepțiile regulii SQL-16c din 24.12.2026

Făcută de Claude pe 24.12.2026 (R151 din [Rămase generale](../RAMASE-GENERALE.md)), cu excepțiile și retragerea abaterilor hotărâte de Aurelian în aceeași zi.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `SQL-16c` | Două excepții: tabelele cu `CompanyId` NULL și indecșii care servesc numai o cheie străină, din modul sau spre `core`. Cheile spre partener, articol, variantă și grupele lor rămân sub regulă, cu verificare automată (`CompanyIndexTests`) | Citite literal, `SQL-16a` și `SQL-16c` se contraziceau, iar filtrul pe firme sare rândurile cu `CompanyId` NULL |
| Abaterile de la `SQL-16c` din V2, V3, V4 și V5 (DS16, DS19) | Retrase: indecșii unificării partenerilor încep cu `CompanyId` în toate modulele (migrările `2026.12.287`) | Aceeași practică peste tot, ca la pasul G60 |

## Cifrele explicate în antetul obiectelor SQL din 23.12.2026

Făcută de Claude pe 23.12.2026, la cererea lui Aurelian din aceeași zi (R198 din [Rămase generale](../RAMASE-GENERALE.md)), care a hotărât nivelul regulii și că obiectele existente nu se rescriu; fișierele de reguli au fost deblocate pentru această modificare.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `SP-29` | Nouă (O): cifrele care înseamnă o stare, un fel sau un tip dintr-o procedură, funcție sau view sunt explicate în comentariul de la începutul obiectului; se aplică obiectelor noi și celor modificate de un pas. Verificare: manual la revizuire | Condiții ca `i.[Status] = 3` nu se înțeleg fără căutarea constrângerii sau a enumerării din C# |
| Șablonul de procedură | Comentariu de început cu stările folosite | Exemplul regulii noi |
| `00_Proces/DefinitionOfDone.md` | Punct nou pentru `SP-29` la SQL | Regulă obligatorie fără punct de verificare |
| `.github/instructions/sql.instructions.md` | Regula citată pe rândul `SP-22`–`SP-24`, scurtat cu trei cuvinte ca fișierul să rămână în limita de 400 | Instrucțiunea de domeniu o citează |

## Precizările revizuirii unui pas din 22.12.2026

Aplicate de Claude pe 22.12.2026, cu textele date de Aurelian (fișierele `CodeReview.md`, `ReviewReport.md`, agentul `code-reviewer`, fișierele skill-ului `erp-review` și `build/prepare-review.ps1`), care a deblocat `00_Proces` pentru această modificare. Nicio regulă nouă. Proba cu defecte plantate, cerută de noul `CodeReview.md` §1 la schimbarea agenților de revizuire, a fost repetată în aceeași zi, cu rezultatul în [raportul probei](RAPORT-PROBA-REVIZUIRE.md), secțiunea 8 (R188 din [Rămase generale](../RAMASE-GENERALE.md)).

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `00_Proces/CodeReview.md` | §1: schimbarea agenților de revizuire sau a regulilor lor cere repetarea probei cu defecte plantate și nu se face cât timp o revizuire e în curs. §2: `code-reviewer` pornește numai după salvarea rapoartelor tuturor straturilor atinse. §3: `review.md` în pachetul rundei 2; `-Runda 2` păstrează rapoartele și diff-ul rundei 1 cu sufixul `-runda1`; specialiștii tuturor straturilor atinse rulează din nou. §4: pachetul verificat întâi (inclusiv rapoartele de specialist și listele lor de fișiere), diff-ul citit integral, punctele „De verificat” și „In afara stratului” ale specialiștilor, granițele dintre straturi, testul care ar trece și fără schimbare. §5: rapoartele salvate cuvânt cu cuvânt; `APROBAT` valabil numai pentru codul din `diff.patch`, cu `-Verifica` înainte de commit; fiecare notă „neverificat” primește un rezultat | Revizuirile pașilor G62–G94 au arătat locuri lăsate la aprecierea agenților: runda 1 suprascrisă de runda 2, schimbări făcute după verdict, note rămase fără rezultat |
| `00_Proces/ReviewReport.md` | Constatarea poartă identificatorul specialistului (`R-SQL-nr`, `R-CS-nr`, `R-UI-nr`); notele pentru apelant au două forme, „neverificat” și „respins”; omisiunea se raportează la linia din diff care o face necesară; constatarea despre pachet numește fișierul, fără linie; un defect demonstrat nu se coboară la note; „rezolvat” cere dovada în cod | Aceeași formă în raportul specialistului și în cel cu verdict |
| `00_Proces/DefinitionOfDone.md` | Punctul revizuirii cere și rezultatul notelor „neverificat” și `prepare-review.ps1 -Verifica` ieșit cu 0 înainte de commit | Regulă nouă în `CodeReview.md` §5, fără punct de verificare |
| `.claude/agents/code-reviewer.md`, `.github/agents/erp-reviewer.agent.md`, `.github/skills/erp-review/verdict.md` (nou) | Pașii agentului care dă verdictul, în noua ordine din `CodeReview.md` §4, stau în `verdict.md`; cei doi agenți trimit la el | Concordanță cu procedura; textul pașilor are 617 cuvinte, peste limita de 300 a fișierelor de agent din `check-docs.ps1` |
| `.github/skills/erp-review/` (`raspuns.md`, `sql.md`, `csharp.md`, `ui.md`, `SKILL.md`; `verdict.md` e în rândul de mai sus) | Forma răspunsului: fișiere citite integral și parțial, identificatori `R-…`, secțiunile „De verificat” și „Exceptii acceptate”, reguli pentru runda 2; fiecare specialist are lista defectelor de căutat pe stratul lui și limitele stratului; `SKILL.md` descrie `-Runda 2`, `-Verifica` și `-TesteSql` | Specialiștii raportau numai abateri de la reguli; defectele fără regulă (precizie pierdută în expresii, rânduri multiplicate, trimitere dublă) depindeau de inițiativa lor |
| `build/prepare-review.ps1` | `-Runda 2` (arhivează runda 1), `-Verifica` (verdict `APROBAT`, runda și amprenta fișierelor revizuite, fără să scrie nimic), `-TesteSql` (integrarea SQL în jurnal), amprenta SHA-256 a fișierelor în `verificari.log`, nume de fișiere cu diacritice, verificare că fișierele nu s-au schimbat în timpul rulării. Teste: `build/tests/PrepareReview.Tests.ps1` | Verdictul nu era legat de conținutul revizuit |

## Ajutoarele comune pentru accesul la date din 21.12.2026

Făcute de Claude la pasul DA1, la cererea lui Aurelian din 21.12.2026 (analiza codului repetitiv din accesul la date cu Dapper), care a deblocat fișierele de reguli pentru această modificare. Închide R145 din [Rămase generale](../RAMASE-GENERALE.md). Nicio regulă nouă.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `NET-07` | Detalii: comanda se construiește cu `session.Proc`/`session.Sql` din `src/Shared/Erp.Data`; consumatorii rămân cu tranzacția cerută explicit (`NET-22`). Verificare: `DataAccessHelperTests` pe modulele migrate | 183 de ajutoare `Command(...)` identice, copiate în 170 de clase, plus 334 de `new CommandDefinition` |
| `NET-08` | Detalii: ajutorul comun pentru parametrii de tip tabel e `Tvp` (`Ids`, `Create`, `AddRow`). Verificare: `DataAccessHelperTests` | Regula cerea un ajutor care nu exista (R145): 71 de fișiere își construiau singure `DataTable` |
| `00_Proces/DefinitionOfDone.md` | Punct nou pentru `NET-07`/`NET-08` la backend | Regulă obligatorie fără punct de verificare |
| `NET-07` (pasul DA2) | Detalii: forma statică `DbCommands.Proc/Sql(..., tranzacție, ct)` pentru lucrul de fundal cu conexiune proprie | Dispecerul outbox-ului, licența și joburile Worker nu au `IDbSession` |
| `NET-07`, `NET-08` (pasul DA6) | Detalii: zilele rămân `DateOnly` până în SQL (`DapperTypes`), fără `ToDateTime(TimeOnly.MinValue)`/`DateOnly.FromDateTime` la granița Dapper; `AddRow` trimite un `DateOnly` într-o coloană `DateTime` ca miezul nopții. Verificare: `DateOnlyDapperIntegrationTests` | Aproape 1.000 de conversii manuale și zeci de ajutoare `Day(...)`/`Date(...)` copiate în store-uri |
| `NET-07` (pasul DA7) | Detalii: rezultatul se citește direct în tipul final când coloanele corespund constructorului (număr, ordine, nume, tipuri; enum cu tipul de bază al coloanei); rândul intermediar numai dacă transformă ceva. Corect/Greșit completate. Verificare: manual la revizuire. Completare făcută pe 22.12.2026, după ce Aurelian a deblocat din nou fișierele de reguli | 180 de rânduri `private sealed record` doar copiau coloanele în DTO |
| `NET-25` (pasul DA8) | Detalii: textul zecimal se citește înapoi cu ajutorul comun `TextDecimal` din `Erp.Core.Contracts` (`Parse`, `TryParse` strict, `TryParse` cu zecimale și limită; `Money` și `Quantity` deleagă la el); local rămân numai citirile cu altă semantică. Corect/Greșit completate. Verificare: `TextDecimalTests`. Completare făcută pe 22.12.2026, la cererea lui Aurelian | Zeci de `decimal.Parse`/`TryParse` scrise de mână, cu aceeași semantică, în module diferite |
| `NET-25` (pasul DA9) | Detalii: enumerarea formelor ajutorului primește `TryParseNumber` (forma largă a lui `Parse`, fără excepție). Completare făcută pe 22.12.2026, la cererea lui Aurelian, care a deblocat din nou fișierele de reguli | Trei citiri (`Penalties`, `DepreciationPlan`, `D300Layout`) scriau de mână `decimal.TryParse` cu `NumberStyles.Number`, formă care lipsea din ajutor |

## Revizuirea pe specialiști din 18.12.2026

Făcută de Claude la pasul G62, cu textul propus în documentul de predare al variantei A2 (revizuirea pe specialiști SQL, C# și UI), aleasă de Aurelian, care a deblocat `00_Proces` pentru această modificare pe 18.12.2026. Nicio regulă nouă.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `00_Proces/CodeReview.md` | §2: înaintea lui `code-reviewer` rulează, în paralel, specialiștii `review-sql`, `review-csharp`, `review-ui`, numai citire; rapoartele lor sunt intrări, nu verdicte. §3: fișierele `review-<domeniu>.md`. §4 pasul 3: pe straturile cu specialist, `code-reviewer` verifică fiecare constatare a lui și o respinge numai cu demonstrație; regulile se citesc din index numai pentru fișierele fără specialist | Fiecare specialist citește integral regulile stratului lui; `code-reviewer` nu le mai recitește și rămâne singurul verdict. Procedura e în skill-ul `erp-review` |

## Răspunsul 400 în contractul API din 17.12.2026

Făcute de Claude la pasul G53 (punctele R93 și R138 din [Rămase generale](../RAMASE-GENERALE.md)). Declararea centrală (varianta A) a fost aleasă de Aurelian pe 17.12.2026. Nicio regulă nouă.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `NET-10` | Detalii: orice operație cu parametri sau cu corp declară 400 în contractul OpenAPI, central. Verificare: testul de arhitectură `OpenApiContractTests` | 425 de operații puteau răspunde 400 fără ca un client din afară să afle din contract |
| `UI-03b` | Verificare: ce prinde `npm test` și ce prinde numai `check:api` | Testul lui `check:api` există din pasul G52 |

## „Azi” în SQL și contractul API din 17.12.2026

Făcute de Claude la pasul G51 (punctele R84, R86, R89 și R90 din [Rămase generale](../RAMASE-GENERALE.md)), la cererea lui Aurelian din 17.12.2026. Nicio regulă nouă.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `NET-29` | Detalii: „azi” se poate calcula în SQL, numai ca zi a României și cu un singur nume de fus; excepția licenței numește toate cele patru locuri care compară cu data locală. Verificare: `TodaySourceTests`, cu ce rămâne la revizuire | Regula nu spunea nimic despre SQL, iar textul excepției și cel al verificării rămăseseră în urma codului (G4, G8, G9) |
| `UI-03b` | Verificare: `npm run check:api`, rulat de `build/test-e2e.ps1` înaintea testelor; `npm run api` la schimbarea contractului rămâne | Verificarea automată există din 15.12.2026 (G5) |
| `00_Proces/Verificari_Rulare.md` | Secțiunea 4: `npm run check:api` | La fel |
| `00_Proces/DefinitionOfDone.md` | Punctul despre „azi” pomenește calculul în SQL | Urmează `NET-29` |

## Testele end-to-end din 17.12.2026

Făcută de Claude la pasul G50 (punctul R135 din [Rămase generale](../RAMASE-GENERALE.md)). Regula a fost hotărâtă de Aurelian pe 17.12.2026, după măsurarea duratelor la pasul G49. Nicio regulă nouă.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `TST-08` | Enunț și Detalii: test end-to-end la pașii care schimbă un flux din ecran sau creează un ecran nou, rulat înainte de revizuire; suita completă înainte de fiecare kit (înainte: numai fluxurile critice ale modulului, nu fiecare ecran). Nivelul rămâne R | Un defect care apărea numai în browser (G48); un test durează acum circa 2 minute, nu 5 |
| `00_Proces/Verificari_Rulare.md` | Secțiunea 2: decizia; secțiunea 4: când rulează, duratele și aplicația de dezvoltare pornită | Regula trimite la anexă pentru rulare |
| `00_Proces/DefinitionOfDone.md` | Punct nou la teste | Regula se verifică la revizuire |

## Regulile ESLint fără abateri din 17.12.2026

Făcute de Claude la pasul G47 (punctul R11 din [Rămase generale](../RAMASE-GENERALE.md)), după [măsurătoarea pe codul de la acea dată](RAPORT-MASURARE-ESLINT.md#6-măsurătoarea-din-17122026-r11). Varianta B a fost aleasă de Aurelian pe 17.12.2026. Nicio regulă nouă în Bune practici.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `UI-01` | Detalii: ESLint rulează și cele 28 de reguli din `strict-type-checked` și `stylistic-type-checked` fără nicio abatere (17 cu tipuri în `eslint.config.js`, 11 fără tipuri în `eslint.base.js`, deci și în hook-ul de după editare); două reguli fără abateri rămân oprite, pentru durată | Nu cer corecturi și nu lungesc lint-ul, dar verifică tot codul nou |
| V3 și V4 | Rămân neactivate | `no-unnecessary-condition` cere ștergerea unor protecții necesare, acolo unde tipurile generate nu spun că serverul poate răspunde gol; restul sunt reguli de formă |

## Precizarea la `SP-25` din 16.12.2026

Făcută de Claude la pasul G36 (punctul R114 din [Rămase generale](../RAMASE-GENERALE.md)), după analiza celor circa 330 de proceduri care verifică firma la început și apoi filtrează numai după `Id`. Textul precizării și controlul automat au fost aprobate de Aurelian pe 16.12.2026. Nicio regulă nouă.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `SP-25` | Detalii: după verificarea inițială a înregistrării pe firmă, instrucțiunile următoare din aceeași procedură pot filtra numai după acel `Id` sau după cheia lui în tabelele-copil; orice alt identificator primit se verifică separat | Al doilea filtru nu adaugă protecție; riscul real e la ceilalți identificatori primiți, unde s-au găsit defectele |
| `SP-25` | Verificare: `build/check-sql-scripts.ps1` refuză un parametru căutat într-o tabelă pe firmă fără ca vreo instrucțiune să îi verifice firma chiar pe tabela în care se caută; identificatorii din JSON, din tipuri tabel și din coloanele cu alt nume decât `Id` rămân la verificarea manuală | Verificarea era numai manuală |
| Proceduri | `fa.usp_InUseSheet` întorcea numele angajatului și al locației altei firme, corectat; filtrul adăugat în `fa.usp_AssetCount_ScanList`, `fa.usp_AssetCount_SetDecision`, `sales.usp_ETransport_Data` și `sales.usp_SalesOrder_Settings`; excepții scrise în `intg.usp_AnafRequest_ETransport`, `fin.usp_AccountMappingRule_Save`, `fin.usp_AltMappingRequest_RunNext` și `core.usp_PropertyDefinition_Save` | Semnalate de controlul nou |

## Regulile ESLint cu informații de tip din 15.12.2026

Făcute de Claude la pasul T11 din [plan](PLAN-STANDARDE.md), după [măsurătoare](RAPORT-MASURARE-ESLINT.md). Varianta V2 și hook-ul fără tipuri au fost alese de Aurelian pe 15.12.2026 (decizia DS27). Nicio regulă nouă în Bune practici.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `UI-01` | Detalii și Verificare: ESLint rulează `strict`, `recommended-type-checked` și patru reguli din `strict-type-checked`; hook-ul de după editare rulează numai regulile fără tipuri (`eslint.fast.config.js`) | Punctul B4 din raportul bibliografiei React; lint-ul cu tipuri durează circa 6,5 s pe fișier |
| `src/Web/erp-web` | Cele 218 abateri măsurate corectate (106 fișiere), fără dezactivări pe rând; `no-invalid-void-type` acceptă `this: void`, forma cerută de `unbound-method` pentru metodele desprinse de obiect | Aplicarea variantei V2 |

## Modificări după proba revizuirii din 15.12.2026

Făcute de Claude după [raportul probei cu defecte plantate](RAPORT-PROBA-REVIZUIRE.md) (pasul T10 din [plan](PLAN-STANDARDE.md)). Propunerile F1–F5 au fost aprobate de Aurelian pe 15.12.2026, cu recomandările lui Claude (decizia DS26). Nicio regulă nouă.

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `00_Proces/CodeReview.md` | Jurnalul verificărilor are numai testele unitare; un criteriu de acceptare cu test de integrare se verifică prin citirea testului și se trece în raport la „Dovedite după push”; pasul e încheiat când integrarea SQL a trecut | F1: în probă agentul a aprobat cu două criterii nedovedite, iar procedura nu spunea ce să facă |
| `00_Proces/ReviewReport.md` | Secțiuni noi în forma raportului: „Constatările rundei 1” (numai în runda 2), „Dovedite după push”, „Note pentru apelant” (numai cu conținut); alte secțiuni nu se adaugă | F1–F3: agentul a scris aceste informații în afara formei |
| `00_Proces/ReviewSeverity.md` | Încadrările sunt confirmate de probă; testul adăugat de pas care nu probează criteriul e `MAJOR`, defectul într-un test care încă îl probează e `MINOR` | F4 |
| `UI-03b` | Câmpul Verificare numește limita: un `schema.d.ts` completat de mână nu se deosebește în diff de unul generat; verificarea automată e de făcut | F5: scăparea din probă |

## Domeniul ERP și sursele fiscale din 15.12.2026

Făcute de Claude la pasul T7 din [plan](PLAN-STANDARDE.md). Constatările și regulile candidate din [raportul domeniului ERP](RAPORT-DOMENIU-ERP.md) au fost aprobate de Aurelian pe 15.12.2026, cu recomandările lui Claude (decizia DS25).

| Ce | Schimbare | Motiv |
| --- | --- | --- |
| `05_ERP_Domain` | Hărți noi, fără reguli proprii: [audit](05_ERP_Domain/Audit_Trail.md), [numerotare](05_ERP_Domain/Document_Numbering.md), [concurență](05_ERP_Domain/Concurrency.md) | Planul, secțiunea 5: ce reguli se aplică temei și unde e specificația |
| `05_ERP_Domain` | Cele patru fișiere existente au primit trimiterile la specificații în locul notei „fișier în lucru” | Decizia DS3 |
| `SURSE.md` | `CF-319`, `OMFP-2634` și `RO-CIUS` au trecut din `NEVERIFICAT` la surse deschise | Actele au fost deschise și citite pe portalul legislativ |
| `TST-06` | Precizare: e-Factura se probează manual la serviciul public de validare ANAF până la testul automat cu Schematronul oficial | Constatarea A2 |
| `NET-29` | Nouă (O): ziua de lucru dintr-un singur ajutor comun, `RomaniaTime`; aplicată: 19 copii ale fusului și 6 funcții `Today` trec prin el, 19 locuri cu dată UTC sau oră locală folosesc ziua României, tipăritul listei de inventariere la fel; fusul e interzis la compilare în afara ajutorului; licența rămâne excepție | Constatarea B3, candidata K1 |
| `NET-30` | Nouă (O): textul peste limita unui format fiscal se refuză, nu se taie; aplicată în `UblInvoiceWriter` (denumirea liniei, adresele, observațiile, mențiunile legale) | `RO-CIUS`; constatarea B1, candidata K2 |

## Modificări după bibliografia React din 15.12.2026

Făcute de Claude după [raportul bibliografiei React](RAPORT-BIBLIOGRAFIE-REACT.md) (pasul T6 din [plan](PLAN-STANDARDE.md)). Diferențele, abaterile și propunerile din raport au fost aprobate de Aurelian pe 15.12.2026, cu recomandările lui Claude (decizia DS24).

| Regulă | Schimbare | Motiv |
| --- | --- | --- |
| `UI-03a` | Sursa: `TKDODO-QUERY` în locul deciziei proprii | Sursa citită integral confirmă regula |
| `UI-01` | Sursa: `TSESLINT-CONFIGS` în locul deciziei proprii | Sursa confirmă configurarea comună, interdicția lui `any` și Prettier; `strict: true` rămâne decizie proprie |
| `UI-01` | Forma excepției ESLint (`// eslint-disable-next-line <regulă> -- <motiv>`), verificată de `npm run check:disable`; cele 28 de dezactivări fără motiv au dispărut (hook-ul `useFormReset`, funcții scoase din componentă) | Punctul rămas din T2; secțiunea 5 din raport |
| `UI-03a` | Precizare: și listele de căutare trec prin `useQuery`; aplicată în cele 5 locuri care citeau dintr-un efect | Abaterea C1 |
| `UI-19` | Nouă (R): un efect numai pentru sincronizarea cu ceva din afara React | `REACT-EFFECT`; propunerea P1, diferențele B1 și B2 |
| `UI-20` | Nouă (R): cheia interogării cuprinde toate valorile de care depinde și vine din fabrica de chei | `TKDODO-QUERY`; propunerea P2 |
| `UI-21` | Nouă (R): `setQueryData` numai cu răspunsul serverului după o salvare | `TKDODO-QUERY`; propunerea P3 |

## Modificări după bibliografia C# din 15.12.2026

Făcute de Claude după [raportul bibliografiei C#](RAPORT-BIBLIOGRAFIE-CSHARP.md) (pasul T5 din [plan](PLAN-STANDARDE.md)). Diferențele, abaterile și propunerile din raport au fost aprobate de Aurelian pe 15.12.2026, cu recomandările lui Claude (decizia DS23).

| Regulă | Schimbare | Motiv |
| --- | --- | --- |
| `NET-16` | Sursa: `FOWLER-ASYNC` în locul deciziei proprii | Sursa citită integral confirmă regula |
| `NET-10` | Sursa: `RFC-9457` în locul deciziei proprii | Formatul e cel din RFC; încadrarea pe statusuri rămâne a noastră (diferențele B1 și B2 din raport) |
| `TST-02` | Sursa: `MS-UNITTEST` în locul deciziei proprii | Sursa citită integral confirmă regula |
| `NET-10` | Mesajul erorii în `detail`, `type` = `about:blank`, `title` = numele statusului; adăugate 401 și 503; aplicată în `ErpExceptionHandler` și în interfață (`problem.ts`) | `RFC-9457`, 3.1 și 4.2.1; diferențele B1 și B2 |
| `TST-07` | Rescrisă după practică: nume-propoziție și metode ajutătoare, în locul formei în trei părți și al builder-elor | 1.718 din 1.797 de teste au nume-propoziție și niciun builder nu există; diferența B3 |
| `NET-15` | Verificare automată la compilare (`RS0030`, `build/BannedSymbols.txt`); corectate 9 locuri (8 în C#, unul într-o pagină Razor) | Abaterea C1 și propunerea P3 |
| `NET-16` | Adăugat `GetAwaiter().GetResult()` între formele interzise; excepția marcată din `Erp.Setup.Cli/CommandRunner.cs` | Abaterea C2 |
| `NET-27` | Nouă (O): lucrul de fundal nu folosește `HttpContext` și nici serviciile cererii, ci scope propriu | `FOWLER-ASPNET`; propunerea P1 |
| `NET-28` | Nouă (R): `CancellationTokenSource` de timeout în `using`; `TaskCompletionSource` cu `RunContinuationsAsynchronously` | `FOWLER-ASYNC`; propunerea P2 |

## Modificări după bibliografia SQL din 15.12.2026

Făcute de Claude după [raportul bibliografiei SQL](RAPORT-BIBLIOGRAFIE-SQL.md) (pasul T4 din [plan](PLAN-STANDARDE.md)); validate de Aurelian pe 15.12.2026 (deciziile DS13–DS22).

| Regulă | Schimbare | Motiv |
| --- | --- | --- |
| `SP-03` | Rescrisă: o procedură cu mai multe scrieri poate deschide tranzacție proprie, necondiționat, cu `XACT_ABORT ON`; nu face `ROLLBACK` al tranzacției apelantului; tiparul `@@TRANCOUNT` nu mai e cerut | Textul vechi interzicea tranzacțiile proprii, dar 172 de proceduri le au; `BEGIN`/`COMMIT` imbricate doar numără (`SOMMARSKOG-ERR`) |
| `SP-02` | Verificare automată în `build/check-sql-scripts.ps1`; 867 de proceduri completate cu `SET XACT_ABORT ON` | Regula era respectată numai de 756 din 1.623 de proceduri |
| `SP-26` | Nouă (R): instrucțiunea dinaintea lui `THROW` se încheie cu `;` | `SOMMARSKOG-ERR`; propunerea P1 |
| `SP-26` | Verificare automată în `build/check-sql-scripts.ps1` pentru `THROW` fără argumente (DS20) | Căutarea precisă din 15.12.2026: 6 retrimiteri, toate corecte; verificarea le ține așa |
| `SP-27` | A cincea condiție: SQL dinamic numai în `TRY…CATCH` care retrimite; aplicată în `core.usp_VatRate_SaveBatch` și `core.usp_Maintenance_IndexesAndStatistics` (DS21) | `SOMMARSKOG-ERR`, partea 3, „Error Handling with Dynamic SQL”; constatarea D2 |
| `SP-03` | Precizare: revenirea la un punct de salvare numai pe o ramură fără eroare (DS21) | `SOMMARSKOG-ERR`, partea 2, „SAVE TRANSACTION”; constatarea D3 |
| `SP-02` | Adăugat: declanșatoarele noi încep cu `SET NOCOUNT ON` (DS21) | `SOMMARSKOG-ERR`, partea 3, declanșatoare; constatarea D5 |
| Toate | Câmpurile Motiv, Corect, Greșit și Verificare scrise de Claude la restructurare sunt validate fără corecturi (DS22) | Validarea lui Aurelian pe tabelul celor 133 de blocuri |
| `SP-27` | Nouă (O): fără erori prinse ca să se continue și fără `TRY…CATCH` general; cele patru condiții care îl înlocuiesc | Propunerea P2 și diferența B1 față de `SOMMARSKOG-ERR` |
| `SP-28` | Nouă (R): curățările și completările în masă din joburi lucrează în loturi | `MS-LOCKING`; propunerea P4, restrânsă la joburi și migrații |
| `SQL-26` | Nouă (R): ordinea coloanelor într-un index compus | `MS-INDEX`; propunerea P3, cu `CompanyId` rămas primul |
| `MIG-08` | Nouă (O): migrațiile rulează cu tranzacție pe script | `DBUP`; propunerea P5, practica din `MigrationRunner` |
| `SP-25` | Verificare automată în `build/check-sql-scripts.ps1`; păstrată în locul Row-Level Security | Diferența B3; o procedură nouă fără filtru era prinsă numai la revizuire |
| `SP-16` | Adăugat: „optimized locking” nu se activează fără reanalizarea regulii | `MS-LOCKING`; diferența B5 |
| `SP-20` | Adăugat: mecanismul se alege la 06 Securitate, cu recomandarea Always Encrypted în față | `MS-SQLSEC`; diferența B4 |
| `SQL-16c` | Abatere scrisă pentru cei opt indecși ai unificării partenerilor de pe tabele pe firmă (V2–V5, secțiunea 7) | Indecși livrați, folosiți de unificarea partenerilor pe toate firmele |

## Revizuirea de formă și concordanță din 15.12.2026

Făcută de Claude după [plan](PLAN-REVIZUIRE.md), la cererea lui Aurelian. Regulile noi și precizările de conținut au fost validate de Aurelian pe 15.12.2026; celelalte rânduri îndreaptă numai forma sau o trimitere rămasă în urmă.

| Regulă | Schimbare | Motiv |
| --- | --- | --- |
| Index | Tabelul [Stare și istoric](BUNE_PRACTICI.md#stare-și-istoric) în locul paragrafului din antet; nota despre ordinea identificatorilor | Starea validărilor nu se putea citi |
| `MIG-07`, `TST-09` | „În CI” devine „la integrarea SQL (`GIT-04`)”; `MIG-07` numește testul de actualizare | Din 09.12.2026 verificările backend rulează local, din `build/eod.ps1` |
| `GIT-04`, `TST-03`, `TST-08` | Regula în câteva fraze; procedura de rulare mutată în secțiuni proprii (`GIT_CI.md` 2, `TESTE.md` 2 și 3), deciziile în `GIT_CI.md` 3. Niciun fapt scos, în afară de „scanare de dependențe vulnerabile” din lista verificărilor, care nu rulează (pasul R9 din plan) | Regulile erau celule de 400–1000 de cuvinte, cu „CI la fiecare push” contrazis de verificările locale din 09.12.2026 |
| `SP-25`, `SEC-07` | Izolarea pe firmă: `@CompanyId` din context în orice procedură pe tabele pe firmă; o înregistrare a altei firme e 404 | Invarianta din `AGENTS.md` nu avea regulă cu identificator; 1.280 din 1.611 proceduri aveau deja `@CompanyId`; celelalte 157 pe tabele pe firmă au fost verificate în pasul R12 din plan |
| `NET-25` | Sumele ca text zecimal în contractele API, serializare strictă | `UI-05` o cerea numai în interfață; practica e în `CoreApiRegistration`. Contractul avea circa 800 de câmpuri de sume ca număr JSON: au trecut la text prin `DecimalText`, regulă generală pentru tipurile `Erp.*` (decizia DR8, pasul R13 din plan, încheiat la 15.12.2026) |
| `NET-26` (R) | Convențiile rutelor și ale numelor de operații | Practica din `.Api` nu era scrisă |
| `UI-12` | Precizarea despre DropDownList | Era numai în `frontend.instructions.md`, fără regulă-sursă |
| `TST-10` (R) | Teste Vitest pentru interfață și Pester pentru scripturile de build | Rulează deja (`ci-web.yml`, `eod.ps1`), dar nicio regulă nu le numea |
| `SEC-06` | Antiforgery, 401/403 fără redirect, chei API | Regulile erau numai în 08, secțiunea 8, și în instrucțiunea de backend |
| Checklist | Punctele pentru `NET-06`, `NET-07`, `NET-16`, `UI-05`, `UI-07`, `SEC-03`, `SEC-04`, `TST-09`, regulile noi și grupul „Livrare” (`GIT-02`, `GIT-04`, „Rămase de făcut”) | Reguli obligatorii fără punct de verificare |
| `NET-13` | Creat `.editorconfig` în rădăcina depozitului (DR3 din plan); activat `AnalysisMode` `Recommended` (DR6), cu regulile dezactivate și motivele lor în `.editorconfig`; regula spune acum unde se dezactivează o regulă de analiză | Regula cerea ambele, dar fișierul nu exista, iar nivelul nu era setat |
| `UI-01` | Adăugat Prettier în `src/Web/erp-web` (DR7): configurare, `npm run format`, verificare în `ci-web.yml` și în pre-commit; tot codul UI reformatat o dată | Regula îl cerea, dar proiectul avea numai ESLint |
| `SEC-04` | Dependabot săptămânal, PR-urile unite cel târziu lunar | Regula spunea „lunar”, iar `GIT-04` descrie PR-uri săptămânale |
| `SEC-04`, `GIT-04` | Scanarea dependențelor vulnerabile la fiecare livrare (`build/check-vulnerabilities.ps1`, pasul R9) și `npm audit` în `ci-web.yml`; reparate `cross-spawn` (critică) și `minimatch` în `package-lock.json` | Regula cerea blocarea livrării, dar nimic nu căuta vulnerabilitățile; prima rulare a găsit una critică |

## Revizuirea din 15.12.2026

Propusă de Claude, validată de Aurelian pe 15.12.2026. Punctele `NET-22`, `NET-23` și precizarea `SQL-16` vin din constatările lui Aurelian la revizuirea consumatorului `MergePartnerFinance` (N5.4, 14.12.2026): atomicitatea, utilizatorul `1` scris ca o constantă și indecșii pe `PartnerId`. Celelalte vin din lucrul la unificarea dublurilor (N5.3–N5.7).

| Regulă | Schimbare | Motiv |
| --- | --- | --- |
| `NET-22` | Consumatorii lucrează în tranzacția dispecerului și o cer explicit (`RequireTransaction`) | Atomicitatea mutărilor depindea tacit de apelant; garda e în C#, nu `@@TRANCOUNT` + `THROW` în SQL, pentru că lipsa tranzacției e o greșeală de programare |
| `NET-23` | Fără ID-uri literale; utilizatorul vine din context sau din eveniment, cu un test pe eveniment | `MergedBy > 0 ? MergedBy : 1` ascundea utilizatorul și un eveniment publicat fără el; încălcările rămase sunt în PLAN-NUCLEU, N14.10 |
| `SQL-16` | Indexul cuprinde coloanele de rol și coloanele spre `core` filtrate de proceduri, cu `CompanyId` în față | Coloanele plătitor, transportator, comisionar și altele nu aveau index, deși unificarea le filtrează |
| `NET-24` | Contractele de evenimente evoluează aditiv | `MergedBy` a fost adăugat cu valoarea implicită 0, iar mesajele vechi din outbox trebuie tratate |
| `SP-22` | Mutările în masă exclud explicit conflictele cu indecșii unici | Ofertele mutate la unificare loveau `UX_SupplierQuotation_Active` |
| `SP-23` (R) | Gardă de adâncime la CTE-urile recursive | Lanțurile `MergedIntoId` (N5.6); 12 CTE-uri recursive fără gardă, de revăzut în N14.11 |
| `SP-24` | Rapoartele și soldurile se citesc pe înregistrarea efectivă | Decizia D6 (13.12.2026), aplicată în N5.6–N5.7 |
| `MIG-04` | Ordinea de rulare din `Programmability` și dependențele dintre obiecte | O funcție nu poate folosi o vedere, pentru că funcțiile rulează înaintea vederilor |
| Checklist | Punctele pentru `NET-22`–`NET-24`, `SQL-16`, `SP-22`–`SP-24` | Reguli fără punct de verificare |

## Revizuirea din 03.12.2026

Propusă de Claude, validată de Aurelian pe 15.12.2026. Regulile au fost comparate cu codul existent; unde documentul rămăsese în urma practicii deja aplicate, regula descrie acum practica.

| Regulă | Schimbare | Motiv |
| --- | --- | --- |
| `SQL-01`, plajele de erori | Adăugată schema `fa` și plaja `65000–65999` | Modulul 02.15 Mijloace fixe le folosește deja (M1–M7); lipseau din listă |
| `SQL-05`, `SP-07`, `SQL-23` | TVP-urile se numesc `<schemă>.<Nume>List`, nu `tt_<Nume>`; vederile publicate pentru Raportare au prefixul `vw_`, cele interne `v_` | Toate cele 65 de tipuri tabelă existente folosesc `…List`; documentele 02.13, A7, V7, C5 definesc vederile `vw_` ca contract |
| `MIG-01`, `MIG-04`, `MIG-06` | Calea reală (`<proiect>/Database/{Migrations,Programmability,Seed}`), ordinea de execuție între module, locul datelor livrate | Calea veche (`Migrations/<modul>/`) nu mai corespundea; ordinea e cea din 08, 5.9 |
| `NET-01`, `NET-02`, exemplul | Proiectul `.Tests`, proiectele tehnice exceptate; organizarea pe zone funcționale cu endpoint-urile în `.Api` | Vechiul `NET-02` punea endpoint-ul lângă handler, în contradicție cu `NET-01` |
| `NET-04` | Permisiunile și modulul prin constantele modulului | Practica din cod (`PurchasingPermissions.*`) |
| `UI-02`, `UI-03`, `UI-06` | Structura reală din `src/Web/erp-web/src`, tipurile generate în `src/api/schema.d.ts`, traducerile în `src/i18n/ro.ts` | `src/modules/…` și `src/shared` nu există |
| `UI-09` | Contrastul scos (rămâne doar în `UI-16`, obligatoriu) | Dublare cu nivel diferit (R față de O) |
| `TST-03` | Varianta `ERP_TEST_SQL_SERVER` (server existent, fără Docker) și categoria `Integration` | Practica din `Erp.Testing.Sql` |
| `GIT-01`, `GIT-02`, `GIT-03`, `GIT-04` | Commit direct pe `main` pentru schimbări mici; formatul real al mesajelor (`<Modul> <parte>: …`, în română); revizuirea pentru orice schimbare; CI și la push pe `main` | Istoricul Git nu folosește Conventional Commits, iar `ci.yml` rulează și la push |
| `SEC-02` | Adăugată licența Syncfusion între secrete | Regula din 07 Stack tehnologic (`ST4`) |
| Checklist | Adăugate `SP-16`/`SP-18`, `MIG-04`–`MIG-06`, `NET-09`/`NET-10`, `UI-03`/`UI-06`/`UI-11`/`UI-12`, `SEC-01`/`SEC-05`, vederile `vw_`, sub-plajele pe părți | Reguli obligatorii fără punct de verificare |
