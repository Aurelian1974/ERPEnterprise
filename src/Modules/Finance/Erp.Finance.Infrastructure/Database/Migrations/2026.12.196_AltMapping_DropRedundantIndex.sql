-- 02.02 Contabilitate, C1-A10: maparea unei note in planurile alternative scrie in fin.JournalLineAltAccount la fiecare validare, iar fiecare index
-- secundar adauga o ramura la inserare. IX_JournalLineAltAccount_Chart_Line (ChartId, JournalLineId) nu mai serveste nimic: stergerea randurilor unei
-- linii si legaturile spre linie folosesc IX_JournalLineAltAccount_JournalLineId, citirile pe plan pornesc din IX_JournalLineAltAccount_Period, iar
-- cheia straina ChartId ramane indexata prin acesta (prima coloana, SQL-16).
DROP INDEX IF EXISTS IX_JournalLineAltAccount_Chart_Line ON fin.JournalLineAltAccount;
