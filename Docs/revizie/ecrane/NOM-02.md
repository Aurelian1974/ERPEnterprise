# NOM-02 — Coduri NC8 (`/configurare/nomenclatoare/nc8`)

Fișiere FE: [ImportPages.tsx](../../../src/Web/erp-web/src/purchasing/ImportPages.tsx) (`CnCodesPage`), [importApi.ts](../../../src/Web/erp-web/src/purchasing/importApi.ts).
BE: [TradeNomenclatures.cs](../../../src/Modules/Core/Erp.Core.Application/Items/TradeNomenclatures.cs) (`SearchCnCodes`, `ListCnCodesToReview`, `SetItemVariantCnCode`). SQL: `core.usp_CnCode_Search`, `core.usp_CnCode_ReviewList`, `core.usp_ItemVariant_SetCnCode`. 02.04 A6 3.6, 10.

## Analiză

- Arborele nomenclatorului combinat (căutare, coborâre pe nivele, unitatea suplimentară) și lista „Coduri NC8 de revizuit”: articole stocabile fără cod, coduri scoase din nomenclator (cu înlocuitorii propuși la ultimul import) sau necunoscute. Citire cu `Core.Item.View`.
- **Defect de securitate:** lista de revizuit cuprindea toate articolele și variantele instalării, fără vizibilitatea pe proprietar (3.4) — codurile și denumirile articolelor proprii altor firme apăreau oricui avea `Core.Item.View`.
- **Defect de securitate:** `SetItemVariantCnCode` (codul NC8 al unei variante, folosit din fișa articolului) cerea doar `Core.Item.Manage`, fără proprietarul articolului: se putea schimba codul variantei unui articol al altei firme.
- FE: erorile de încărcare (arbore, listă) fără „Reîncearcă” la listă (nicio afișare); antetele tabelelor fără `scope`.

## Corecții și îmbunătățiri

- [x] SQL + BE: `usp_CnCode_ReviewList` primește utilizatorul și firma din antet și păstrează doar articolele vizibile (aceeași regulă ca `usp_Item_Search`: comune, dacă utilizatorul are un nod în firmă, și cele proprii nodurilor lui).
- [x] SQL + BE: `usp_ItemVariant_SetCnCode` întoarce articolul variantei; comanda verifică `EnsureManageAsync` pe articol, iar refuzul anulează modificarea (tranzacția comenzii).
- [x] FE: `LoadError` cu „Reîncearcă” pe arbore și pe lista de revizuit; `scope="col"`.
- [x] Teste: SQL — lista nu arată articolele fără drept în firmă; codul variantei unui articol al altei firme e refuzat și rămâne neschimbat.

## Verificare

- SQL + BE (`ERP_TEST_SQL_SERVER=Valeria`): `TradeNomenclatureIntegrationTests` — 2 teste trec; toată suita Core la sfârșitul grupului.
- FE: `tsc -b` și `eslint` fără erori.
- Contractul OpenAPI nu se schimbă.
