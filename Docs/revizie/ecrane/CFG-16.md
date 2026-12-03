# CFG-16 — Atribute variante (`/admin/config/atribute`)

Fișiere FE: [AttributesTab.tsx](../../../src/Web/erp-web/src/config/AttributesTab.tsx), [variantsApi.ts](../../../src/Web/erp-web/src/items/variantsApi.ts).
SQL: `core.usp_ItemAttribute_List`, `core.usp_ItemAttribute_Save`. 02.01, 3.6 punctul 13.

## Analiză

- Atributele de variantă (mărime, culoare…) cu valorile lor; valorile nu se șterg, se dezactivează.
- SQL: cod unic al atributului cu `UPDLOCK, HOLDLOCK` (50018); coduri de valori unice în atribut și în cerere (50018); o valoare trimisă trebuie să aparțină atributului (50021); concurență prin `RowVersion`. Variantele generate își păstrează codurile proprii, deci redenumirea unei valori nu le schimbă.
- **Defecte FE:** eroarea de încărcare fără „Reîncearcă”; formularul (atribut + valori) fără gardă pentru modificări nesalvate.

## Corecții și îmbunătățiri

- [x] FE: eroarea de încărcare cu `LoadError` și „Reîncearcă”.
- [x] FE: garda modificărilor nesalvate pe atribut și pe valorile lui (marcat curat după salvare).

## Verificare

- FE: `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
