-- Cautarea in nomenclatorul NC8 (02.04 A6 3.6) dupa denumire, fara majuscule si diacritice (SQL-25). Cautarea e dupa un fragment
-- al descrierii (LIKE '%text%'), nu dupa prefix, deci un index pe coloana nu ar fi folosit; cautarea dupa cod ramane pe Code.
ALTER TABLE core.CnCode ADD NameSearch AS (NameRo COLLATE Latin1_General_100_CI_AI_SC_UTF8) PERSISTED;
