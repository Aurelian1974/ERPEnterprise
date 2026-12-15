# Bune practici · Raportul bibliografiei C# (pasul T5)

Parte din [planul restructurării](PLAN-STANDARDE.md), pasul T5, 15.12.2026. Confruntă regulile `NET`, `SEC` și `TST` din [02_CSharp](02_CSharp/Architecture.md) și din [05_ERP_Domain](05_ERP_Domain/Money_Rounding.md) cu sursele deschise din [SURSE.md](SURSE.md) și cu codul. Nu e o parte cu reguli: se retrage când deciziile din secțiunile 3–5 sunt luate. **Stare: închis.** Confirmările (secțiunea 2) sunt aplicate; punctele din secțiunile 3–5 au fost aprobate de Aurelian pe 15.12.2026 cu recomandările de mai jos și sunt aplicate (decizia DS23; schimbările pe reguli, în [jurnal](CHANGELOG.md#modificări-după-bibliografia-c-din-15122026)). La B5 a rămas obiceiul, fără regulă. La C1, analizorul a mai găsit un loc pe care căutarea în fișierele `.cs` nu îl văzuse: pagina Razor `_AccountLayout.cshtml`.

## 1. Ce s-a citit

| Sursă | Cât | Observații |
| --- | --- | --- |
| `FOWLER-ASYNC` | Integral | Secțiunea „ConfigureAwait” e goală în sursă („TBD”) |
| `FOWLER-ASPNET` | Integral | |
| `MS-UNITTEST` | Integral (textul paginii) | Exemplele „înainte/după” sunt incluse din alt depozit și nu au fost citite; paginile legate (acoperirea codului, ciclul MSTest), necitite |
| `RFC-9457` | Integral, cu anexele | |

Verificările în cod sunt făcute pe toate fișierele `.cs` din `src`, fără `bin` și `obj`.

## 2. Confirmări (aplicate: câmpul „Sursă” completat)

| Regulă | Sursă | Ce spune sursa |
| --- | --- | --- |
| `NET-16` | `FOWLER-ASYNC`, „Asynchrony is viral”, „Async void”, „Avoid using Task.Result and Task.Wait”, „Always flow CancellationToken(s)” | Tot lanțul de apeluri e asincron; `async void` e întotdeauna greșit în ASP.NET Core; `.Result`, `.Wait()` și `GetAwaiter().GetResult()` blochează două fire în loc de unul; tokenul se transmite explicit fiecărui API care îl primește |
| `NET-10` | `RFC-9457`, secțiunile 3 și 5 | Formatul `application/problem+json`; membrul `status` egal cu statusul răspunsului; fără detalii de implementare (stivă) către client. Încadrarea pe statusuri (400/403/404/409) rămâne decizie proprie |
| `TST-02` | `MS-UNITTEST`, „Characteristics of good unit tests”, „Avoid infrastructure dependencies” | Testele unitare sunt rapide, izolate, repetabile; dependențele de infrastructură se păstrează pentru testele de integrare |

În acord cu sursele, fără a fi numite de ele (sursa rămâne decizia proprie): `NET-15` (`MS-UNITTEST`, „Handle stub static references with seams”: `DateTime.Now` nu se poate controla din test fără o cusătură; la noi cusătura e `TimeProvider`), `SEC-05` (`FOWLER-ASPNET`, „Avoid reading large request bodies… into memory”: importurile au plafon de 10 MB, verificat înaintea prelucrării), `NET-12` și `NET-18` (`RFC-9457`, secțiunea 5: detaliile rămân în jurnal, nu în răspuns), `NET-07` și `NET-22` (`FOWLER-ASPNET`, „Do not capture services injected into the controllers on background threads”: lucrul de fundal își ia serviciile din scope propriu; în cod, 71 de locuri creează scope, niciun `Task.Run` într-un endpoint).

Starea codului față de celelalte sfaturi din `FOWLER-ASYNC`, pentru care nu avem reguli: niciun `async void`, niciun `ContinueWith`, niciun `AsyncLocal`, niciun `Timer` cu callback asincron; toate cele 7 `CancellationTokenSource` de timeout sunt în `using`; singurul `TaskCompletionSource` (într-un test) are `RunContinuationsAsynchronously`; `Task.Run` apare numai în bucla outbox-ului (metodă asincronă, nu blochează un fir) și în installer-ul WPF.

## 3. Unde sursa spune altceva decât regula

| Nr. | Regulă | Regula și codul | Sursa | Recomandarea lui Claude |
| --- | --- | --- | --- | --- |
| B1 | `NET-10` | `ErpExceptionHandler` pune mesajul erorii (diferit de la o eroare la alta) în `title`, iar în `type` adresa `https://httpstatuses.io/<status>`; identificatorul stabil e extensia `code`; interfața afișează `title` (`src/Web/erp-web/src/api/problem.ts`) | `RFC-9457`, 3.1.1, 3.1.3, 3.1.4 și 4: `title` e rezumatul tipului de problemă și nu ar trebui să difere între apariții (SHOULD NOT); textul unei apariții stă în `detail`; `type` e identificatorul principal și ar trebui să fie o adresă sub controlul nostru și stabilă | De aliniat: mesajul în `detail`, `title` = textul fix al statusului, `type` = `about:blank` (tipul fără semantică proprie, 4.2.1) sau un URN propriu pe cod; `code` rămâne extensie. Cost: handler-ul, `problem.ts` (citește `detail`, apoi `title`), testele API. Nicio cerință MUST nu e încălcată azi; adresa terță din `type` e singurul punct pe care l-aș schimba oricum |
| B2 | `NET-10` | Regula enumeră 400, 403, 404, 409, 500. Codul întoarce și 401 (neautentificat), 503 (indisponibil) și 499 (cerere abandonată de client) | `RFC-9457` nu fixează statusuri | De completat textul regulii cu 401 și 503, după cod; 499 e numai în jurnal, clientul nu mai ascultă |
| B3 | `TST-07` | Regula dă numele `Validate_WhenPeriodClosed_Returns409` și cere builder-e (`APartner().WithVatPayer().Build()`). În cod: din 1.797 de teste, 1.718 au nume-propoziție (`Saving_needs_the_current_version`), niciunul forma din regulă; nu există niciun builder de date de test, ci metode ajutătoare (`Copy(…)`, `Update(…)`) | `MS-UNITTEST`, „Follow test naming standards”: numele are trei părți (metoda, scenariul, rezultatul așteptat); „Use helper methods instead of Setup and Teardown” | Regula (R) să fie rescrisă după practică: numele e o propoziție care spune scenariul și rezultatul; datele se construiesc cu metode ajutătoare. Forma în trei părți rămâne abatere asumată de la `MS-UNITTEST` (numele metodei testate nu ajută la teste prin MediatR) |
| B4 | `TST-03` | Testele de integrare înlănțuie mai multe acțiuni și verificări într-un test (un scenariu) și au bucle și condiții în ajutoare | `MS-UNITTEST`, „Avoid multiple Act tasks”, „Avoid coding logic in unit tests” | Nicio schimbare: sursa vorbește despre teste unitare; un test de integrare pe SQL Server costă secunde, deci un scenariu pe test e alegerea potrivită. De scris ca precizare în `TST-03`, dacă vrei |
| B5 | — | 7.208 din 7.585 de `await` din codul de producție au `ConfigureAwait(false)`; nicio regulă nu îl cere | `FOWLER-ASYNC`: secțiunea e goală („TBD”); la sincronizare notează că ASP.NET Core nu are `SynchronizationContext` | Practica e uniformă și are rost în bibliotecile folosite și de installer-ul WPF. De hotărât dacă devine regulă (R) sau rămâne obicei |
| B6 | — | Clasele de acces întorc direct `Task`-ul apelului Dapper în metodele de un rând | `FOWLER-ASYNC`, „Prefer async/await over directly returning Task”: `async`/`await` normalizează excepțiile și ușurează diagnosticul; întoarcerea directă e mai rapidă | Nicio schimbare: metodele de un rând nu au `using` sau `try`, deci avantajele din sursă nu se pierd. Fără regulă |

## 4. Unde codul contrazice regula

| Nr. | Regulă | Constatare | Recomandarea lui Claude |
| --- | --- | --- | --- |
| C1 | `NET-15` (O) | 6 locuri din module și Auth iau timpul din `DateTime`: `UserAccountStore.cs:111`, `Compensations.cs:357`, `SaftFileGenerator.cs:155` (`DateTime.UtcNow`); `ViesRestClient.cs:19`, `InvoiceTrade.cs:130` (`DateTime.Today`, ora locală a serverului); `CommercialPapers.cs:261`. Alte 2 sunt în installer (`AgentJobRunner`, o buclă de așteptare) | De corectat cu `TimeProvider`; verificare automată cu analizorul de API-uri interzise (`Microsoft.CodeAnalysis.BannedApiAnalyzers`), ca regula să nu mai fie numai manuală |
| C2 | `NET-16` (O) | `Erp.Setup.Cli/CommandRunner.cs`: 9 apeluri `GetAwaiter().GetResult()` la intrarea în program | Risc mic (aplicație de consolă, un singur fir). De trecut pe `Main` asincron sau de marcat ca excepție |

## 5. Reguli noi propuse

| Nr. | Regulă propusă | Nivel | Sursă | Starea codului |
| --- | --- | --- | --- | --- |
| P1 | Lucrul de fundal nu folosește `HttpContext` și nici serviciile cererii: copiază datele de care are nevoie și își creează scope propriu | O | `FOWLER-ASPNET`, „Do not capture the HttpContext in background threads”, „Do not capture services…” | Conform; regula ar ține așa |
| P2 | Un `CancellationTokenSource` de timeout stă în `using`; un `TaskCompletionSource` se creează cu `RunContinuationsAsynchronously` | R | `FOWLER-ASYNC`, secțiunile cu aceleași nume | Conform |
| P3 | `NET-15` verificată automat: `DateTime.Now`, `UtcNow`, `Today` și `DateTimeOffset.Now`, `UtcNow` interzise la compilare în afara testelor | — (verificare, nu regulă) | `MS-UNITTEST` (cusătura) | Cele 8 locuri din C1 |

## 6. Reguli pe care sursele citite nu le ating

Rămân decizii proprii, fără ca asta să fie o problemă: arhitectura pe module și pe funcționalități (`NET-01`–`NET-05`), accesul la date (`NET-06`–`NET-08`), codurile de eroare și validarea (`NET-09`, `NET-11`), banii și textul (`NET-14`, `NET-19`, `NET-21`, `NET-25`), evenimentele (`NET-22`, `NET-24`), configurarea și identificatorii (`NET-17`, `NET-23`), rutele (`NET-26`), securitatea (`SEC-01`–`SEC-07`, pentru care bibliografia nu are încă o sursă citită) și testele de integrare, arhitectură, concurență și conformitate (`TST-01`, `TST-03`–`TST-06`, `TST-08`–`TST-10`).
