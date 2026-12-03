# CFG-06 — Proprietăți (`/admin/config/proprietati`)

Fișiere FE: [PropertiesTab.tsx](../../../src/Web/erp-web/src/config/PropertiesTab.tsx).
BE: [PropertyDefinitions.cs](../../../src/Modules/Core/Erp.Core.Application/Properties/PropertyDefinitions.cs).
SQL: `core.usp_PropertyDefinition_Save`, `core.usp_PropertyDefinition_List`. Macheta 07l.

## Analiză

- Proprietățile suplimentare ale partenerilor și articolelor, pe secțiuni, cu opțiunile listelor; drept `Core.Property.Manage`; domeniu „tot grupul” sau o firmă.
- BE: validator complet (tip, aplicare, filtru doar pentru tipurile 4–6, listă cu o opțiune activă), audit cu opțiunile.
- SQL: cod unic pe entitate și domeniu (`UPDLOCK, HOLDLOCK`); codul și entitatea fixe; tipul fix după prima valoare (50010); opțiunile nu se șterg, se dezactivează.
- FE: gardă de modificări nesalvate, tipul blocat când are valori, codul opțiunilor existente needitabil.
- **Defect:** serverul permitea schimbarea codului unei opțiuni existente (interfața îl arată fix, importurile și filtrele caută după cod).
- Mesaje fixe în cod (cod, listă fără opțiuni) și mesajele implicite zod / FluentValidation în engleză pentru lungimi.

## Corecții și îmbunătățiri

- [x] SQL: codul unei opțiuni existente nu se mai schimbă (50021); actualizarea opțiunilor modifică doar eticheta, ordinea și starea.
- [x] BE: mesajul lungimii etichetei opțiunii în română.
- [x] FE: eroarea de încărcare cu `LoadError`; mesajele de validare din resurse (`property.codeInvalid`, `property.listNeedsOption`, `validation.maxLength`).
- [x] Teste: `PartnerIntegrationTests` (definițiile de proprietăți) — schimbarea codului unei opțiuni refuzată.

## Verificare

- Vezi verificarea grupului CFG. Contractul OpenAPI nu se schimbă.
