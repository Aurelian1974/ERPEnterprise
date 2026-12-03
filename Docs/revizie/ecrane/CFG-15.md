# CFG-15 — Dubluri (`/admin/config/dubluri`)

Fișiere FE: [DuplicatesTab.tsx](../../../src/Web/erp-web/src/config/DuplicatesTab.tsx).
BE: [Duplicates.cs](../../../src/Modules/Core/Erp.Core.Application/Partners/Duplicates.cs). SQL: `core.usp_Duplicate_Find`, `core.usp_DuplicateIgnore_Save`, `core.usp_Partner_Merge`, `core.usp_Item_Merge`. 02.01, 3.6 punctul 7.

## Analiză

- Perechile de parteneri / articole posibil duble (motivele potrivirii), cu „Unește” (confirmare) și „Nu sunt dubluri”.
- BE: dreptul pe entitate (`Core.Partner.Manage` / `Core.Item.Manage`); ambele înregistrări trebuie să poată fi administrate de utilizator (proprietarul, 3.4); unirea publică evenimentul pentru module (mutarea documentelor) prin outbox; audit.
- SQL: unirea în tranzacția comenzii, cu blocare pe ambele rânduri; păstratul trebuie să fie activ și neunit; adresele, conturile (fără IBAN-uri dublate), contactele, proprietățile, codurile la partener și utilizatorii externi trec pe păstrat; cel unit se dezactivează cu `MergedIntoId`.
- **Defect FE:** eroarea de încărcare apărea în bannerul acțiunilor, fără „Reîncearcă”.

## Corecții și îmbunătățiri

- [x] FE: eroarea de încărcare cu `LoadError` și „Reîncearcă”, separată de eroarea acțiunilor.

## Verificare

- FE: `tsc -b`, `eslint` și `DuplicatesTab.test.ts` trec.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
