# NOM-01 — Parteneri (`/nomenclatoare/parteneri`)

Fișiere FE: [PartnersPage.tsx](../../../src/Web/erp-web/src/partners/PartnersPage.tsx), [PartnerForm.tsx](../../../src/Web/erp-web/src/partners/PartnerForm.tsx), [PartnerTabs.tsx](../../../src/Web/erp-web/src/partners/PartnerTabs.tsx), [BlockTab.tsx](../../../src/Web/erp-web/src/partners/BlockTab.tsx), [partnerApi.ts](../../../src/Web/erp-web/src/partners/partnerApi.ts).
BE: [Partners/](../../../src/Modules/Core/Erp.Core.Application/Partners/) (`PartnerQueries`, `MasterDataBlocks`, comenzile partenerului). SQL: `core.usp_Partner_Search`, `_Get`, `_Save`, `_Export`, `_History`, `core.usp_PartnerAddress_Save`, `_BankAccount_Save`, `_Contact_Save`, `_Block_*`, `_Credit_Save`.

## Analiză

- Lista cu filtre (căutare, grupă, proprietar, proprietăți, inactivi), paginare pe server, export; fișa cu file (general, adrese, conturi, contacte, blocare și credit, istoric). CNP-ul doar cu `Core.Partner.ViewPersonalData`.
- BE: vizibilitatea pe proprietar (3.4) în căutare (`fn_UserOwnerNodesInContext`) și verificată pe fiecare citire / modificare după Id (`IOwnerAccess.EnsureVisibleAsync` / `EnsureManageAsync`), inclusiv istoricul și blocarea; validatoare cu mesaje în română; audit.
- SQL: unicitatea codului și a CUI-ului, implicitele adreselor / conturilor, tipurile de adresă inactive (corectat la CFG-03), concurență prin `RowVersion`.
- **Defecte FE:** încărcarea listelor de alegere și a fișei apărea fără „Reîncearcă” (la listele de alegere doar textul „Eroare la încărcare”); la fila Blocare, eroarea de încărcare era un banner simplu. Limitele de lungime fără mesaj propriu (`required.max(200)` etc.) arătau mesajul englezesc al bibliotecii zod.

## Corecții și îmbunătățiri

- [x] FE: `LoadError` cu „Reîncearcă” pe listele de alegere ale paginii, pe fișa partenerului și pe fila Blocare (partener și articol).
- [x] FE (comun întregii aplicații): mesajele implicite ale validării zod în română (`i18n/zodMessages.ts`, încărcat în `main.tsx` și în testele FE): lungimea maximă / minimă cu pluralul corect („1 caracter”, „5 caractere”, „20 de caractere”), câmp obligatoriu, valoare numerică în afara limitelor, format invalid. Mesajele date de schemă au prioritate.
- [x] Teste: FE — `zodMessages.test.ts` (pluralul, mesajele implicite, prioritatea mesajului schemei).

## Verificare

- FE: toată suita — 299 de teste trec; `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
