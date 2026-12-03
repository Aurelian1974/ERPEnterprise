# CFG-18 — Rate de referință BNR (`/admin/config/finante-rate-referinta`)

Fișiere FE: [ReferenceRatesTab.tsx](../../../src/Web/erp-web/src/finance/ReferenceRatesTab.tsx).
BE: [Penalties.cs](../../../src/Modules/Finance/Erp.Finance.Application/Settlement/Penalties.cs) (`SaveReferenceRate`). SQL: `fin.usp_ReferenceRate_List`, `fin.usp_ReferenceRate_Save`. F3 3.10 regula 2 (OG 13/2011).

## Analiză

- Rata de referință BNR pe date de vigoare, comună tuturor firmelor; folosită la calculul penalităților legale.
- BE: rata 0–100 cu cel mult 4 zecimale; audit; dreptul `Fin.Treasury.Configure`.
- SQL: adăugare / modificare cu `UPDLOCK, HOLDLOCK`, ștergere pe dată. Calculele de penalități salvate își memorează rata anuală pe linie (`AnnualRate`), deci o corecție ulterioară nu le schimbă.
- Datele sunt la nivelul instalării, administrate cu un drept pe firmă — aceeași decizie ca la nomenclatoarele comune (CFG-03, CFG-11).
- **Defect FE:** eroarea de încărcare fără „Reîncearcă”.

## Corecții și îmbunătățiri

- [x] FE: eroarea de încărcare cu `LoadError` și „Reîncearcă”.

## Verificare

- FE: `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
