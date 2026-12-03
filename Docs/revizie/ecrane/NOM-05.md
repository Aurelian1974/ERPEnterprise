# NOM-05 — Articole (`/nomenclatoare/articole`)

Fișiere FE: [ItemsPage.tsx](../../../src/Web/erp-web/src/items/ItemsPage.tsx), [ItemForm.tsx](../../../src/Web/erp-web/src/items/ItemForm.tsx), [ItemCatalogTabs.tsx](../../../src/Web/erp-web/src/items/ItemCatalogTabs.tsx), [VariantsTab.tsx](../../../src/Web/erp-web/src/items/VariantsTab.tsx), [BlockTab.tsx](../../../src/Web/erp-web/src/partners/BlockTab.tsx) (`ItemBlockTab`).
BE: [Items/](../../../src/Modules/Core/Erp.Core.Application/Items/) (`Items`, `ItemCatalog`, `ItemVariants`, `ItemImport`). SQL: `core.usp_Item_Search`, `_Get`, `_Save`, `core.usp_ItemVariant_*`, `core.usp_ItemBarcode_Save`.

## Analiză

- Lista cu filtre (căutare inclusiv cod de bare și cod la partener, grupă cu subgrupe, tip, stocabil, proprietăți, proprietar), export; fișa cu file (general, coduri de bare, coduri la parteneri, traduceri, variante, blocare, istoric).
- BE: vizibilitatea pe proprietar în căutare și verificată după Id pe fișă, istoric, coduri, traduceri, variante și blocare (`IOwnerAccess`); validatoare în română; audit.
- Codul NC8 al variantei (din fișa articolului) nu verifica proprietarul — corectat la NOM-02.
- **Defecte FE:** listele de alegere și fișa fără „Reîncearcă” la eroarea de încărcare; filele de catalog și Variante cu banner simplu.

## Corecții și îmbunătățiri

- [x] FE: `LoadError` cu „Reîncearcă” pe listele de alegere, pe fișă, pe filele coduri la parteneri / traduceri, Variante și Blocare.
- [x] (NOM-02) codul NC8 al variantei verifică proprietarul articolului.
- [x] (NOM-01) mesajele implicite ale validării în română, și pentru limitele formularului articolului.

## Verificare

- FE: `tsc -b` și `eslint` fără erori; toată suita FE.
- SQL + BE: toată suita Core la sfârșitul grupului.
