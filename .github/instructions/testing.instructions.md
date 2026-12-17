---
description: 'Criterii de acceptare, teste de business, SQL, arhitectura si E2E ERP.'
applyTo: '**/*Tests*/**/*,**/tests/**/*,**/*.Tests.csproj,**/*.test.ts,**/*.test.tsx,**/*.spec.ts,**/*.spec.tsx'
---
# Teste

Surse: [Bune practici teste](../../Docs/arhitectura/bune-practici/02_CSharp/Testing.md) (`TST-01`-`TST-10`); serverele si rularea: [anexa](../../Docs/arhitectura/bune-practici/00_Proces/Verificari_Rulare.md), sectiunile 3-4; criteriile din documentul modulului.

- Leaga testele de criteriul atins, de exemplu `[Trait("Criteriu", "02.01-A2")]` sau `08-IA-04`. Adauga teste pentru comportamentul schimbat, nu pentru constante/framework.
- xUnit pentru reguli pure; SQL Server real (Testcontainers, cu imaginea/colatia din `ERP_TEST_SQL_IMAGE`/`ERP_TEST_SQL_COLLATION` si `build/test-sql.ps1 -Server dev|ci|valeria`; la sfarsitul zilei `eod.ps1 -SqlTests`, sau `ERP_TEST_SQL_SERVER`, `TST-03`; pentru `Erp.Setup.Tests` serverul cere autentificarea mixtă și SQL Agent) pentru proceduri: drum bun si fiecare `THROW`. Baza CS `Latin1_General_100_CS_AS_SC_UTF8` pe server `SQL_Latin1_General_CP1_CS_AS` (serverele CI nu se folosesc, D33), aceleasi migratii ca la client.
- NetArchTest pentru granitele `.Contracts`, absenta SQL din Application si permisiuni declarate. Migrare pe baza goala si pe versiunea anterioara.
- Verifica pragul si scenariul exact, nu un substitut: [Nucleu, sectiunea 12](../../Docs/arhitectura/02-module-principale/01-nucleu/NUCLEU.md) A2 (concurenta, 1.000 documente), A3 (rollback fara gol), A8 (efect unic dupa oprire), A10 (precizie), A16 (retrimiteri), dupa caz.
- Pentru fiscalitate: fisiere de referinta si scheme/validatoare oficiale actuale. Playwright pentru fluxuri critice, local in mediul Docker separat `build/test-e2e.ps1` (SQL + Mailpit + simulatorul ANAF, baza `ERP_DEV_E2E`, Host pe 7190; `-Spec`, `-Keep`, `TST-08`); E2E installer pe VM Windows dedicata, nu pe masina comuna.
- Cand se face un test E2E (hotarat de Aurelian, 17.12.2026): la punctele care schimba un flux din ecran sau creeaza un ecran nou, rulat cu `-Spec` inainte de revizuire; suita completa (`./build/test-e2e.ps1`) inainte de fiecare kit. Calculele, SQL-ul si documentatia raman pe testele unitare si de integrare.
- Ruleaza selectia relevanta cu runner-ul deja prezent; afla comenzile din proiect/CI, nu presupune ca exista. Lipsa SQL/Docker/Windows runner este un blocaj raportat, nu test trecut.
- Selectia locala economiseste tokeni/timp, dar nu inlocuieste portile CI/livrare din `GIT-04` si specificatie. Tinta propusa de acoperire Domain/Application ramane distincta de verificarea acestei schimbari.
