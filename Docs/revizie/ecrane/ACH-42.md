# ACH-42 — Catalog furnizori (`/achizitii/furnizori/catalog`)

Fișiere FE: [CatalogPage.tsx](../../../src/Web/erp-web/src/purchasing/CatalogPage.tsx). BE: modulul Achiziții ([Erp.Purchasing.Application](../../../src/Modules/Purchasing/Erp.Purchasing.Application/)).

## Analiză

- Ecranul „Catalog furnizori”.
- BE: verificat accesul — citirile după Id filtrează pe firma din antet (`CompanyId = @CompanyId`), comenzile primesc firma din context (`ICurrentContext.CompanyId`), concurență prin `RowVersion`, mesajele de eroare în română.
- Defectele găsite sunt pe ecran (vezi mai jos).

## Corecții și îmbunătățiri

- [x] FE: erorile de încărcare cu `LoadError` și „Reîncearcă” (înainte text simplu, fără reîncercare).
- [x] FE: acțiunile pe server rulează una câte una (garda `running` lângă starea „ocupat”, care se aplică abia la următoarea randare): un dublu clic nu mai trimite două cereri.

## Rămas (nemodificat)

- Maparea UM-urilor furnizorului e pe partener, la nivelul instalării (partenerii sunt comuni firmelor), fără verificarea vizibilității pe proprietar (3.4): modulul Achiziții nu folosește `IOwnerAccess` din Nucleu. De reluat împreună cu vizibilitatea regulilor pe parteneri (CFG-24).

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate pentru acest ecran; contractul OpenAPI nu se schimbă.
