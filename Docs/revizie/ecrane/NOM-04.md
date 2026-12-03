# NOM-04 — Nomenclatoare comerț exterior (`/configurare/nomenclatoare/comert-exterior`)

Fișiere FE: [ImportPages.tsx](../../../src/Web/erp-web/src/purchasing/ImportPages.tsx) (`TradeNomenclaturesPage`).
BE: [TradeNomenclatures.cs](../../../src/Modules/Core/Erp.Core.Application/Items/TradeNomenclatures.cs) (`GetTradeNomenclatures`, `SaveDeliveryTermFlags`). 02.04 A6; macheta a6-09.

## Analiză

- Termenii de livrare cu marcajele ERP-ului (transportul principal și asigurarea plătite de vânzător — folosite la valoarea în vamă și la Intrastat), natura tranzacției, modurile de transport. Citire cu `Core.Item.View`, marcajele cu `Core.CnNomenclature.Manage`; asigurarea cere transportul (și în FE).
- **Defecte FE:** o eroare de încărcare lăsa tabelele goale, fără mesaj; nicio stare „Se încarcă…”; antetele fără `scope`.

## Corecții și îmbunătățiri

- [x] FE: `LoadError` cu „Reîncearcă” și starea de încărcare; `scope="col"`.

## Verificare

- FE: `tsc -b` și `eslint` fără erori.
- BE nemodificat; contractul OpenAPI nu se schimbă.
