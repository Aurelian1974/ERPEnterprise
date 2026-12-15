# Bune practici · SQL Server: chei, constrângeri și audit (`SQL-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: tabele noi sau modificate: chei primare și străine, constrângeri, coloane de audit.
- Versiune țintă: SQL Server 2022+
- Reguli legate: [indecși](IndexingStandard.md) (`SQL-16a`–`SQL-16c`, `SQL-18`), [tipuri de date](DataTypes.md), [ștergerea datelor](../05_ERP_Domain/Posting_Immutability.md) (`SQL-20`), auditul imuabil (`SP-21`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „07” = [Stack tehnologic](../../07-stack-tehnologic/STACK_TEHNOLOGIC.md); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `SQL_SCHEMA.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie se adaugă la pasul T4 din [plan](../PLAN-STANDARDE.md).

## SQL-13 — Cheia primară e `int IDENTITY` sau `bigint IDENTITY`, după volum, și e indexul clustered
- Nivel: O
- Detalii: **Chei primare:** `int IDENTITY` pentru nomenclatoare și antete de documente, `bigint IDENTITY` pentru tabelele care cresc mult (linii, mișcări de stoc, note contabile, audit, outbox). Cheia primară e și indexul clustered.
- Motiv: O cheie îngustă și crescătoare ține mici toți indecșii tabelei și inserează la capăt.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## SQL-14 — `uniqueidentifier` numai pentru date născute în afara bazei, ca o coloană `UNIQUE` separată, niciodată cheie clustered
- Nivel: O
- Detalii: **`uniqueidentifier`** doar pentru date născute în afara bazei (bonuri POS offline, `EventId`, importări și sincronizări), ca o coloană `UNIQUE` separată (`ExternalId`); niciodată cheie clustered. Opțional `PublicId` pe documentele expuse în URL sau API.
- Motiv: Un GUID aleator ca cheie clustered fragmentează tabela și lățește fiecare index al ei.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `ExternalId uniqueidentifier NOT NULL CONSTRAINT UQ_<Tabel>_ExternalId UNIQUE`, lângă `Id bigint IDENTITY`
- Greșit: `Id uniqueidentifier PRIMARY KEY CLUSTERED`
- Verificare: manual la revizuire

## SQL-15 — Orice relație are `FOREIGN KEY` declarat, fără `ON DELETE CASCADE` pe date de business
- Nivel: O
- Detalii: Orice relație are `FOREIGN KEY` declarat; fără `ON DELETE CASCADE` pe date de business (ștergerea e o decizie explicită în procedură). Excepție: liniile unei ciorne pot avea cascadă spre antetul ciornei.
- Motiv: Integritatea o garantează baza, iar o ștergere în cascadă poate lua cu ea documente fără ca cineva să fi hotărât asta.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## SQL-16d — Regulile de business simple stau în bază: `NOT NULL`, `CHECK`, `UNIQUE`
- Nivel: O
- Detalii: Regulile de business simple stau în bază: `NOT NULL`, `CHECK` (cantitate > 0, stare permisă), `UNIQUE`.
- Motiv: Datele ajung în bază și pe alte căi decât handler-ul: importuri, joburi, corecții.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `Quantity decimal(19,6) NOT NULL CONSTRAINT CK_InUseIssueLine_Quantity CHECK (Quantity > 0)`
- Greșit: Cantitatea pozitivă verificată numai în validatorul C#
- Verificare: manual la revizuire

## SQL-17 — Unicitatea condiționată se face cu index unic filtrat, nu în cod
- Nivel: O
- Detalii: Unicitatea condiționată se face cu index unic filtrat (`WHERE FiscalCode IS NOT NULL`, `WHERE IsActive = 1`), nu în cod.
- Motiv: O verificare din cod nu rezistă la două salvări simultane.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `CREATE UNIQUE INDEX UX_Partner_FiscalCode ON core.Partner (FiscalCode) WHERE FiscalCode IS NOT NULL`
- Greșit: `IF EXISTS (SELECT …) THROW …` ca singură apărare
- Verificare: manual la revizuire

## SQL-19 — Orice tabelă de business are coloanele de audit `CreatedAt`, `CreatedBy`, `ModifiedAt`, `ModifiedBy`
- Nivel: O
- Detalii: Coloanele de audit pe orice tabelă de business: `CreatedAt`, `CreatedBy`, `ModifiedAt`, `ModifiedBy` (și `RowVersion`, `SQL-11`). Documentele validate au și `ValidatedAt`, `ValidatedBy`.
- Motiv: Cine și când a creat, a modificat sau a validat un rând trebuie să se poată afla direct din tabelă.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire
