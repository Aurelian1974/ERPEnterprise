# Bune practici · Backend .NET: erori, validare și jurnale (`NET-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: validatori, handler-e, maparea erorilor SQL, orice scriere în jurnal.
- Versiune țintă: .NET 10
- Reguli legate: [endpoint-uri](Api_Endpoints.md) (`NET-10`), codurile `THROW` din SQL (`SP-04`), [securitate](Security.md) (`SEC-02`), erorile pe câmp din interfață (`UI-04`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md) (pipeline-ul comenzilor: flux 4.1; criteriile A1–A22: secțiunea 12); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `BACKEND_NET.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie se adaugă la a doua parte a pasului T5 din [plan](../PLAN-STANDARDE.md).

## NET-09 — Erorile de business au un cod stabil `<MODUL>_<EROARE>` și un mesaj în română
- Nivel: O
- Detalii: Erorile de business au un cod stabil, în format `<MODUL>_<EROARE>` (`SALES_INVOICE_NOT_DRAFT`), și un mesaj în română. Codurile `THROW 5xxxx` din SQL (`SP-04`) se mapează la aceste coduri într-un singur tabel per modul.
- Motiv: Interfața, testele și suportul recunosc eroarea după cod, nu după un text care se poate schimba.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `SALES_INVOICE_NOT_DRAFT`, mapat din `THROW 52003`
- Greșit: Un mesaj comparat ca text; aceeași eroare SQL mapată în două locuri
- Verificare: manual la revizuire

## NET-11 — Validarea de formă e în FluentValidation, regulile care cer date în handler, iar integritatea și în bază
- Nivel: O
- Detalii: Validarea de formă (obligatoriu, lungime, format CUI, IBAN) e în FluentValidation; regulile care cer date (stoc disponibil, limită de credit) sunt în handler; constrângerile de integritate sunt și în bază (`SQL-16`).
- Motiv: Fiecare fel de regulă stă acolo unde are datele de care are nevoie, iar baza rămâne ultima apărare.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## NET-12 — Excepțiile nu se folosesc pentru fluxul normal și nu se înghit
- Nivel: O
- Detalii: Excepțiile nu se folosesc pentru fluxul normal și nu se înghit: fără `catch {}` gol, fără `catch (Exception)` care continuă ca și cum nimic nu s-ar fi întâmplat.
- Motiv: O eroare înghițită lasă date pe jumătate scrise și un utilizator convins că a reușit.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Greșit: `catch { }`; `catch (Exception) { }` după care execuția continuă
- Verificare: manual la revizuire

## NET-18 — Jurnale structurate cu `CorrelationId`, utilizator, firmă și modul, fără date personale și fără tokenuri
- Nivel: O
- Detalii: Jurnale structurate (Serilog) cu `CorrelationId`, utilizator, firmă și modul. Fără date personale (CNP, IBAN complet, salarii) și fără tokenuri în jurnale.
- Motiv: Jurnalul trebuie să permită urmărirea unei cereri fără să devină el însuși o scurgere de date.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire
