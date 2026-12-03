# FIN-28 — Plan de conturi (`/finante/contabilitate/plan-de-conturi`)

Fișiere FE: [ChartOfAccountsPage.tsx](../../../src/Web/erp-web/src/finance/ChartOfAccountsPage.tsx). BE: modulul Finanțe ([Erp.Finance.Application](../../../src/Modules/Finance/Erp.Finance.Application/)).

## Analiză

- Ecranul „Plan de conturi”.
- BE: verificat accesul — citirile după Id filtrează pe firma din antet (`CompanyId = @CompanyId`), comenzile primesc firma din context (`ICurrentContext.CompanyId`), concurență prin `RowVersion`, mesajele de eroare în română.
- **Defect (securitate):** un analitic restrâns la o firmă putea fi modificat (inclusiv mutat pe altă firmă sau făcut comun), activat / dezactivat sau i se schimbau regulile de dimensiuni din altă firmă: `fin.usp_GlAccount_Save` (modificare), `fin.usp_GlAccount_SetActive` și `fin.usp_GlAccountDimensionRule_Save` nu verificau firma contului (fișa, `usp_GlAccount_Get`, o filtra corect).

## Corecții și îmbunătățiri

- [x] SQL + BE: `usp_GlAccount_Save`, `usp_GlAccount_SetActive`, `usp_GlAccountDimensionRule_Save` primesc `@ContextCompanyId` (firma din antet; 0 = instalarea); un cont restrâns la altă firmă răspunde „Contul nu există” (51801 → `FIN_ACCOUNT_NOT_FOUND`).
- [x] FE: erorile de încărcare cu `LoadError` și „Reîncearcă” (înainte text simplu, fără reîncercare).
- [x] FE: acțiunile pe server rulează una câte una (`useExclusive`): un dublu clic nu mai trimite două cereri.
- [x] Teste: SQL — modificarea, dezactivarea și regulile de dimensiuni din altă firmă refuzate (`An_account_with_analytics_takes_no_postings_while_a_synthetic_without_analytics_does`).

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori.
- SQL + BE (`ERP_TEST_SQL_SERVER=Valeria`): `Erp.Finance.Tests` trec.
