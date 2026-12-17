# Bune practici · Backend .NET: endpoint-uri și contractul API (`NET-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: proiectele `*.Api`, rutele, răspunsurile de eroare, contractul OpenAPI.
- Versiune țintă: .NET 10
- Reguli legate: [structură](Architecture.md) (`NET-05`), [erori](ErrorHandling_Logging.md) (`NET-09`), sumele ca text (`NET-25`, în [bani și rotunjiri](../05_ERP_Domain/Money_Rounding.md)), [securitate](Security.md) (`SEC-06`, `SEC-07`), paginarea (`SP-10`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md) (pipeline-ul comenzilor: flux 4.1; criteriile A1–A22: secțiunea 12); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `BACKEND_NET.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie se adaugă la a doua parte a pasului T5 din [plan](../PLAN-STANDARDE.md).

## NET-03 — Endpoint-urile sunt subțiri: primesc cererea, trimit comanda prin MediatR, întorc rezultatul
- Nivel: O
- Detalii: Endpoint-urile sunt subțiri: primesc cererea, trimit comanda prin MediatR, întorc rezultatul. Nicio regulă de business și niciun acces la date în endpoint.
- Motiv: O regulă pusă în endpoint ocolește pipeline-ul (licență, drepturi, validare, audit) și lipsește la orice alt punct de intrare.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `(int id, ValidateRequest body, ISender sender, CancellationToken ct) => sender.Send(new ValidateInvoice(id, body.RowVersion), ct)`
- Greșit: Verificări de drepturi, reguli de business sau apeluri de store în endpoint
- Verificare: manual la revizuire

## NET-10 — API-ul întoarce erorile ca ProblemDetails, cu statusul potrivit
- Nivel: O
- Detalii: API-ul întoarce erorile ca ProblemDetails (RFC 9457): 400 validare (cu erorile pe câmp), 401 neautentificat, 403 drepturi sau licență, 404 inexistent, 409 conflict (perioadă închisă, `RowVersion`, stare greșită), 503 serviciu indisponibil, 500 doar pentru erori neprevăzute, fără detalii tehnice către client. Mesajul erorii stă în `detail`; `type` e `about:blank`, deci `title` e numele statusului HTTP, același la fiecare apariție; codul stabil (`NET-09`) e extensia `code`, alături de `correlationId` și `errors`. Interfața afișează `detail`. În contractul OpenAPI, orice operație cu parametri sau cu corp declară răspunsul 400; declarația se adaugă central (`BadRequestResponses` din `Erp.Core.Api`), deci ruta nu o scrie decât dacă are un tip propriu.
- Motiv: Interfața leagă eroarea de câmp și alege mesajul după un format și un status stabile; un client care cunoaște numai RFC-ul găsește fiecare membru acolo unde îl așteaptă.
- Sursă: RFC-9457
- Corect: `{ "type": "about:blank", "title": "Conflict", "status": 409, "detail": "Perioada este închisă.", "code": "FIN_PERIOD_CLOSED" }`
- Greșit: mesajul erorii în `title`; în `type`, o adresă pe care nu o controlăm
- Verificare: testul `CoreApiTests` (forma răspunsului) și testul de arhitectură `OpenApiContractTests` (400 declarat în `openapi/erp-api.json`); încadrarea pe statusuri, manual la revizuire

## NET-26 — Rutele sunt `/api/<modul>/<resursă>`, cu litere mici, cratimă și plural
- Nivel: R
- Detalii: Rutele sunt `/api/<modul>/<resursă>`, cu litere mici, cratimă și plural (`/api/inventory/retail-price-changes`); o acțiune pe un document e o sub-resursă cu `POST` (`…/{id}/validate`). Numele operației din OpenAPI e numele comenzii sau al interogării (`NET-05`), iar listele sunt paginate (`SP-10`).
- Motiv: Un tipar unic face rutele și numele operațiilor previzibile în clientul generat din OpenAPI.
- Sursă: DECIZIE-PROPRIE: practica din `.Api`, regulă validată de Aurelian pe 15.12.2026 (DR5)
- Corect: `/api/inventory/retail-price-changes`, `POST …/{id}/validate`
- Greșit: `/api/Inventory/RetailPriceChange/Validate?id=5`
- Verificare: manual la revizuire
