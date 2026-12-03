# CFG-04 — Grupe de parteneri (`/admin/config/grupe-parteneri`)

Fișiere FE: [PartnerGroupsTab.tsx](../../../src/Web/erp-web/src/config/PartnerGroupsTab.tsx), [partnerApi.ts](../../../src/Web/erp-web/src/partners/partnerApi.ts).
BE: [PartnerCommands.cs](../../../src/Modules/Core/Erp.Core.Application/Partners/PartnerCommands.cs) (`SavePartnerGroup`), `GetPartnerLookups`.
SQL: `core.usp_PartnerGroup_Save`, `core.usp_PartnerLookups_Get`; folosită de `core.usp_Partner_Save`.

## Analiză

- Nomenclator la nivelul instalării, drept `Core.Nomenclature.Manage`; lista cu toate grupele (și inactive).
- BE: validator complet (cod, denumire ≤ 100, ordine, `RowVersion`), audit.
- SQL: cod unic fără diferență de majuscule (`CodeKey`, `UPDLOCK, HOLDLOCK`, 50018); o grupă cu parteneri activi nu se dezactivează (50010); partenerul nu poate fi pus pe o grupă inactivă. Acoperite de `Groups_*` din `PartnerIntegrationTests`.
- FE: aceleași lipsuri ca la CFG-03.

## Corecții și îmbunătățiri

- [x] FE: eroarea de încărcare cu `LoadError` și „Reîncearcă” (înainte „Nu există grupe”).
- [x] FE: garda modificărilor nesalvate.
- [x] FE: mesajul pentru denumirea prea lungă din resurse, în română.

## Verificare

- FE: toată suita, `tsc -b` și `eslint` (vezi verificarea grupului CFG).
- BE/SQL nemodificate; contractul OpenAPI nu se schimbă.
