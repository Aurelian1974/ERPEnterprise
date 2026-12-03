# CFG-17 — Trezorerie (`/admin/config/finante-trezorerie`)

Fișiere FE: [TreasurySettingsTab.tsx](../../../src/Web/erp-web/src/finance/TreasurySettingsTab.tsx), [BankConfigSections.tsx](../../../src/Web/erp-web/src/finance/BankConfigSections.tsx).
BE: [TreasurySettings.cs](../../../src/Modules/Finance/Erp.Finance.Application/Treasury/TreasurySettings.cs). SQL: `fin.usp_TreasuryOperationType_Save`, `fin.usp_ExpenseType_Save`, `fin.usp_CashLimitRule_Save` și listele lor. 02.02, F1 3.2–3.7; machetele cf-01…cf-03.

## Analiză

- Secțiuni: tipuri de operațiuni, tipuri de cheltuieli (versiuni pe dată), plafoane de numerar ale firmei, setări bancare, profiluri de extras, acceptatori de carduri.
- BE: drepturi `Fin.Treasury.Configure` / `Fin.CashLimit.Manage`; validatoare (cont contabil, valabilitate, sume); contul de contrapartidă trebuie să fie analitic pe firma curentă; audit.
- SQL: tipurile livrate își păstrează codul, sensul, cerințele și decontarea; tipul de cheltuială se versionează pe dată (sumele unei versiuni nu se schimbă, deconturile vechi le păstrează); plafoanele legale nu se modifică din ecran, cele proprii doar ale firmei curente; coduri unice cu `UPDLOCK, HOLDLOCK`; concurență prin `RowVersion`.
- **Defecte FE:** erorile de încărcare apăreau ca text, fără „Reîncearcă”; la setările bancare o eroare de încărcare lăsa „Se încarcă…” la nesfârșit.

## Corecții și îmbunătățiri

- [x] FE: `LoadError` cu „Reîncearcă” pe toate secțiunile (operațiuni, cheltuieli, plafoane, setări bancare, profiluri de extras, acceptatori).

## Verificare

- FE: `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
