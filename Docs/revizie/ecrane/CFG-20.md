# CFG-20 — Valută (`/admin/config/finante-valuta`)

Fișiere FE: [FxSettingsTab.tsx](../../../src/Web/erp-web/src/finance/FxSettingsTab.tsx).
BE: [FxSettings.cs](../../../src/Modules/Finance/Erp.Finance.Application/Fx/FxSettings.cs). 02.02, F4 3.3, 4.6; macheta cf-08.

## Analiză

- Regula implicită de curs încrucișat a firmei și marja, reevaluarea avansurilor, blocarea alocărilor într-o lună reevaluată. Citire cu `Fin.Fx.View`, salvare cu `Fin.Fx.Settings`, pe firma curentă.
- BE: regula din lista permisă, marja numerică validată; audit.
- **Defecte FE:** eroarea de salvare arăta doar titlul (nu și mesajele pe câmpuri); fără gardă pentru modificări nesalvate; butonul „Salvează” putea trimite de două ori.

## Corecții și îmbunătățiri

- [x] FE: eroarea de încărcare cu `LoadError` și „Reîncearcă”.
- [x] FE: eroarea de salvare cu `problemMessage` (mesajele câmpurilor); garda modificărilor nesalvate; „Salvează” dezactivat cât rulează salvarea.

## Verificare

- FE: `tsc -b` și `eslint` fără erori.
- BE nemodificat; contractul OpenAPI nu se schimbă.
