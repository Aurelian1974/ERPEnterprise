# CFG-13 — Tranzacții (`/admin/config/tranzactii`)

Fișiere FE: [TransactionsTab.tsx](../../../src/Web/erp-web/src/transactions/TransactionsTab.tsx), [transactionsApi.ts](../../../src/Web/erp-web/src/transactions/transactionsApi.ts).
BE: [TransactionTypes.cs](../../../src/Modules/Core/Erp.Core.Application/Documents/TransactionTypes.cs), [TransactionTypeAdminStore.cs](../../../src/Modules/Core/Erp.Core.Infrastructure/Documents/TransactionTypeAdminStore.cs).
SQL: `core.usp_TransactionType_List`, `core.usp_TransactionType_Save`. 02.01, 3.6.1 și 3.6.7; Achiziții A1 4.1.

## Analiză

- Tranzacțiile firmei curente și cele pentru toate firmele: copiere dintr-una existentă, denumire, toleranță, valori implicite, semnale de contare, stările surselor și drepturile pe roluri; comportamentul vine din cod.
- BE: comportamentul trebuie să existe și să fie al tipului de document; toleranța doar unde comportamentul o admite; valorile implicite și stările surselor restrânse la cele declarate; folosirea numărată prin probele modulelor; audit.
- SQL: salvările pe același tip de document serializate (`sp_getapplock`); comportamentul și tipul nu se schimbă după prima folosire (50047); cel mult o implicită pe rol și tip pe firme care se suprapun (50048); cod unic pe firmă și tip (50018); tranzacția livrată își schimbă doar denumirea, descrierea, ordinea, activitatea și drepturile; concurență prin `RowVersion`.
- **Defect de securitate:** firma tranzacției venea din cerere fără verificare: cu dreptul `Core.TransactionType.Manage` pe firma A se putea crea o tranzacție pentru firma B, modifica (după Id) sau muta pe „toate firmele” o tranzacție a firmei B ori copia una a ei. Lista arăta corect doar firma curentă.
- FE: garda modificărilor nesalvate exista; eroarea de încărcare apărea ca text, fără „Reîncearcă”.

## Corecții și îmbunătățiri

- [x] BE: firma cerută trebuie să fie firma din antet (sau contextul instalării) — `CompanyScope.Ensure`; „toate firmele” rămâne permis, ca până acum.
- [x] SQL: `usp_TransactionType_Save` primește `@ContextCompanyId`; tranzacția modificată și cea din care se copiază trebuie să fie pentru toate firmele sau ale firmei din antet (altfel 50027, „nu există”).
- [x] FE: eroarea de încărcare cu `LoadError` și „Reîncearcă”.
- [x] Teste: SQL — `A_transaction_of_another_company_is_neither_created_nor_changed_from_the_current_one`; testul implicitei pe firme diferite trimite tranzacția firmei 6 din contextul firmei 6.

## Verificare

- SQL + BE (`ERP_TEST_SQL_SERVER=Valeria`): `TransactionTypeAdminIntegrationTests` — 10 teste trec.
- FE: `tsc -b` și `eslint` fără erori.
- Contractul OpenAPI nu se schimbă.
