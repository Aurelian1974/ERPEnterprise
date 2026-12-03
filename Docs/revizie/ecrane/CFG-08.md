# CFG-08 — Nomenclatoare (`/admin/config/nomenclatoare`)

Fișiere FE: [NomenclaturesTab.tsx](../../../src/Web/erp-web/src/config/NomenclaturesTab.tsx), [date.ts](../../../src/Web/erp-web/src/format/date.ts).
BE: [ItemNomenclatures.cs](../../../src/Modules/Core/Erp.Core.Application/Items/ItemNomenclatures.cs).
SQL: `core.usp_VatRate_SaveBatch`, `core.usp_UnitOfMeasure_SaveBatch`, `core.usp_UomSet_Save`, `core.usp_ItemGroup_Save`, `core.usp_ItemLookups_Get`. Macheta 07.

## Analiză

- Patru liste: cotele TVA și UM editate în tabel (salvate împreună), seturile de UM și grupele de articole cu fișă; drept `Core.Nomenclature.Manage`; gardă de modificări nesalvate în toate.
- SQL: perioadele aceluiași cod de cotă nu se suprapun; codurile unice (`UPDLOCK, HOLDLOCK`); grupa nu se mută sub ea însăși; o grupă cu subgrupe / articole active nu se dezactivează.
- **Defect (fiscal):** o cotă TVA era „folosită” doar dacă era cota implicită a unui articol. Liniile comenzilor, recepțiilor, retururilor și facturilor de furnizor (`purch`) referă cota și citesc procentul din ea — se putea schimba procentul unei cote de pe facturi validate, iar documentele ar fi arătat alt procent.
- **Defect:** erorile serverului pe rânduri („rows[2]”) numără rândurile trimise (doar cele modificate), dar mesajul le arăta ca număr de rând din tabel — trimitea utilizatorul la alt rând.
- „Azi” (starea cotelor, „Valabil de la” pentru o cotă nouă) era ziua UTC: între 00:00 și 02:00/03:00 ora României, ziua precedentă.
- Mesaje fixe în cod / implicite în engleză; eroarea de încărcare fără „Reîncearcă”.

## Corecții și îmbunătățiri

- [x] **Fiscal** SQL: `usp_VatRate_SaveBatch` — o cotă referită de orice tabel (orice modul, aflat din cheile străine către `core.VatRate`, fără nume de tabele din alte module) nu-și mai schimbă codul, procentul, categoria sau începutul; denumirea și „valabil până la” rămân editabile.
- [x] FE: numărul rândului din mesajele serverului e cel din tabel.
- [x] FE: `todayIso()` comun în `format/date.ts` (fusul Europe/Bucharest), folosit de cote.
- [x] FE: `LoadError`; mesajele din resurse (`nom.set.oneBase`, `validation.maxLength`).
- [x] Teste: `Vat_rate_referenced_by_a_document_of_another_module_keeps_its_percent` (tabel de test cu cheie străină, ca o linie de factură).

## Rămas

- Indicatorul „folosită” din tabel (`UsageCount` din `usp_ItemLookups_Get`) numără încă doar articolele; serverul refuză oricum modificarea, cu mesaj clar.
- `toISOString().slice(0, 10)` pentru „azi” apare în încă ~30 de locuri din FE — de trecut pe `todayIso()` în lista comună.

## Verificare

- Vezi verificarea grupului CFG. Contractul OpenAPI nu se schimbă.
