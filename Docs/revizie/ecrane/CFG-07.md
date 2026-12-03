# CFG-07 — Import (`/admin/config/import`)

Fișiere FE: [ImportTab.tsx](../../../src/Web/erp-web/src/config/ImportTab.tsx).
BE: [PartnerImport.cs](../../../src/Modules/Core/Erp.Core.Application/Partners/PartnerImport.cs), [ItemImport.cs](../../../src/Modules/Core/Erp.Core.Application/Items/ItemImport.cs), [ImportJobStore.cs](../../../src/Modules/Core/Erp.Core.Infrastructure/Data/ImportJobStore.cs), endpoint-urile `/api/core/import/*`.
SQL: `core.usp_ImportJob_Create`, `_Get`, `_List`, `_Update`, `core.usp_Partner_FindForImport`. Macheta 07g; fluxul 02.01, 4.8.

## Analiză

- Pașii: entitatea (parteneri / articole), șablonul, încărcarea și validarea (cu ANAF opțional, în afara tranzacției), raportul cu erori și avertizări, confirmarea în loturi de 500, fișierul cu rândurile greșite; drept `Core.Import.Run`.
- BE: limita de 10 MB, același validator ca fișa, potrivirea după cod / CUI, crearea partenerilor comuni cere `Core.Partner.Manage` pe toată firma, un lot eșuat lasă importul parțial.
- **Securitate:** joburile nu erau filtrate pe firmă. Cu `Core.Import.Run` pe firma B se puteau:
  - vedea istoricul și raportul importurilor firmei A (inclusiv rândurile cu date de parteneri, prin fișierul de erori);
  - anula sau confirma un import al firmei A — la articole, rândurile validate pe listele firmei A se creau în firma B.
  Același depozit servește și importurile Finanțelor (solduri inițiale, prin `IImportJobs`).
- FE: eroarea de încărcare a jobului fără „Reîncearcă”; la validare se afișau doar erorile câmpului `file`.

## Corecții și îmbunătățiri

- [x] **Securitate** SQL + BE: `usp_ImportJob_Get` / `_List` primesc `@CompanyId`; `ImportJobStore` trimite firma din context — jobul altei firme apare ca inexistent (404), istoricul arată doar importurile firmei. Se aplică tuturor fluxurilor (parteneri, articole, solduri inițiale).
- [x] FE: `LoadError` cu „Reîncearcă” pentru jobul din URL; mesajul de validare cu toate erorile pe câmp (`problemMessage`).
- [x] Teste: `Import_job_of_one_company_is_not_visible_or_actionable_from_another` (citire, anulare, fișierul de erori, istoric).

## Verificare

- Vezi verificarea grupului CFG. Contractul OpenAPI nu se schimbă.
