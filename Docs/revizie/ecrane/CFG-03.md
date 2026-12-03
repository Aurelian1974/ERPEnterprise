# CFG-03 — Tipuri de adrese (`/admin/config/tipuri-adrese`)

Fișiere FE: [AddressTypesTab.tsx](../../../src/Web/erp-web/src/config/AddressTypesTab.tsx), [orgApi.ts](../../../src/Web/erp-web/src/org/orgApi.ts).
BE: [OrganizationCommands.cs](../../../src/Modules/Core/Erp.Core.Application/Organization/OrganizationCommands.cs) (`SaveAddressType`), [OrganizationQueries.cs](../../../src/Modules/Core/Erp.Core.Application/Organization/OrganizationQueries.cs) (`GetOrgLookups`).
SQL: `core.usp_AddressType_Save`, `core.usp_OrgLookups_Get`; folosite de `core.usp_CompanyAddress_Save` și `core.usp_PartnerAddress_Save`.

## Analiză

- Nomenclator la nivelul instalării (fără `CompanyId`), folosit de adresele firmelor și ale partenerilor; lista vine din `GetOrgLookups` (toate tipurile, și cele inactive), salvarea cere `Core.Company.Manage`.
- BE: validator complet (cod `^[A-Z][A-Z0-9_]{0,29}$`, denumire ≤ 100, ordine 0–9999, `RowVersion`); audit.
- SQL: codul unic și neschimbabil (50029 / 50030), tipurile de sistem nu se dezactivează, concurență prin `RowVersion`.
- Formularele de adrese (firmă, partener) oferă doar tipurile active plus tipul curent al adresei.
- **Defect:** la parteneri, serverul accepta pentru orice adresă existentă orice tip inactiv (condiția era doar `@Id IS NOT NULL`); la firme regula era corectă (doar tipul pe care adresa îl are deja). Textul ecranului promite că un tip inactiv nu mai poate fi ales.
- Două creări simultane cu același cod ajungeau la eroarea brută a constrângerii `UQ_AddressType_Code`.
- Permisiunea: tipurile sunt sub `Core.Company.Manage` (partenerii folosesc aceleași tipuri, dar nu le administrează); specificația nu spune altceva, rămâne așa.

## Corecții și îmbunătățiri

- [x] SQL: `usp_PartnerAddress_Save` — o adresă existentă își păstrează tipul inactiv, dar nu poate trece pe alt tip inactiv (ca la firme; 50021 → `CORE_INVALID_REFERENCE`).
- [x] SQL: `usp_AddressType_Save` — verificarea codului cu `UPDLOCK, HOLDLOCK`.
- [x] FE: eroarea de încărcare cu `LoadError` și „Reîncearcă” (înainte apărea „Nu există tipuri de adrese”).
- [x] FE: garda modificărilor nesalvate pe formular.
- [x] FE: mesajele de validare din resurse, în română (codul — `addressType.codeInvalid`, ca pe server; denumirea — `validation.maxLength`, înainte mesajul implicit zod, în engleză).
- [x] Teste: SQL — `Existing_partner_address_cannot_move_to_an_inactive_type_but_keeps_its_own`.

## Verificare

- SQL + BE (`ERP_TEST_SQL_SERVER=Valeria`): toată suita `Erp.Core.Tests` — 218 teste trec (testul nou pică pe procedura veche).
- FE: toată suita — 297 de teste trec; `tsc -b` și `eslint` fără erori.
- Contractul OpenAPI nu se schimbă.
