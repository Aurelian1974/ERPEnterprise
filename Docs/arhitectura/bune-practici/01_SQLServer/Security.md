# Bune practici · SQL Server: securitatea bazei de date (`SP-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: login-uri și roluri, coloane cu date personale, tabele de audit și jurnale fiscale.
- Versiune țintă: SQL Server 2022+
- Reguli legate: [securitate și GDPR în cod](../02_CSharp/Security.md) (`SEC-01`–`SEC-07`), SQL dinamic (`SP-06`), izolarea pe firmă (`SP-25`), secretele din configurare (`NET-17`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „07” = [Stack tehnologic](../../07-stack-tehnologic/STACK_TEHNOLOGIC.md); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `SQL_PROCEDURI.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie au fost adăugate la pasul T4, unde confirmă regula ([raport](../RAPORT-BIBLIOGRAFIE-SQL.md)).

## SP-19 — Aplicația se conectează cu un login dedicat, fără `sysadmin` și fără `db_owner`
- Nivel: O
- Detalii: Aplicația se conectează cu un login dedicat, fără `sysadmin` și fără `db_owner`; drepturi prin roluri de bază de date per modul (02.01, secțiunea 7). Migrațiile rulează cu o identitate separată, folosită doar la instalare și actualizare: contul Windows al operatorului installer-ului (08, secțiunea 5.8).
- Motiv: Un cont cu drepturi minime limitează paguba unei injecții SQL sau a unei greșeli de cod.
- Sursă: MS-SQLSEC, OWASP-SQLI
- Verificare: installer-ul creează login-ul și rolurile (08, secțiunea 5.8); manual la revizuire

## SP-20 — Datele personale sensibile se criptează la nivel de coloană
- Nivel: O
- Detalii: Datele personale sensibile (CNP, salarii unde e cazul) se criptează la nivel de coloană; cheile nu stau în baza de date în clar. Detaliile vin în secțiunea 06 Securitate, unde se alege mecanismul; ghidul Microsoft (`MS-SQLSEC`, „Column-level protection”) recomandă Always Encrypted.
- Motiv: Un backup sau un acces direct la bază nu trebuie să expună CNP-uri sau salarii.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## SP-21 — Tabelele de audit și jurnalele fiscale au trigger care refuză `UPDATE` și `DELETE`
- Nivel: O
- Motiv: Un jurnal care poate fi modificat nu mai dovedește nimic.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire
