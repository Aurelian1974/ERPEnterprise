# CFG-14 — Audit (`/admin/config/audit`)

Fișiere FE: [AuditTab.tsx](../../../src/Web/erp-web/src/audit/AuditTab.tsx), [auditApi.ts](../../../src/Web/erp-web/src/audit/auditApi.ts).
BE: [AuditLog.cs](../../../src/Modules/Core/Erp.Core.Application/Audit/AuditLog.cs). SQL: `core.usp_Audit_Search`, `core.usp_Audit_Get`, `core.usp_AuditEntry_Insert`. Macheta 07h.

## Analiză

- Jurnalul modificărilor (filtre pe perioadă, utilizator, entitate, acțiune, căutare; detaliul cu Înainte / După) și jurnalul autentificărilor. Doar citire; dreptul `Core.Audit.View`.
- SQL: vizibilitatea pe firmele pe care utilizatorul are `Core.Audit.View` (`fn_UserCompanies`); intrările fără firmă (nivelul instalării) doar pentru cine vede toate firmele; detaliul are aceeași regulă (niciun rând = nu există sau nu e vizibil → 404); căutarea e protejată pentru `LIKE`; paginare pe server.
- **Defecte FE:** erorile de încărcare (lista, detaliul) apăreau fără „Reîncearcă”.

## Corecții și îmbunătățiri

- [x] FE: `LoadError` cu „Reîncearcă” pe listă (jurnalul modificărilor sau al autentificărilor, după fila deschisă) și pe detaliu.

## Verificare

- FE: `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
