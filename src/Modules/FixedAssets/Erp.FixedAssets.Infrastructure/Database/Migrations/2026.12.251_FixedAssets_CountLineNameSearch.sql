-- Cautarea bunului cu eticheta deteriorata in tot inventarul (plan 5.1, 13.12.2026, sesiunea 6 E9; 02.15 M7 4.3): denumirea liniei fara diacritice si
-- majuscule (SQL-NameSearch), cu index pe inventar pentru cautarea dupa prefix.
ALTER TABLE fa.AssetCountLine ADD NameSearch AS (Name COLLATE Latin1_General_100_CI_AI_SC_UTF8) PERSISTED;
GO

CREATE INDEX IX_AssetCountLine_Count_NameSearch ON fa.AssetCountLine (AssetCountId, NameSearch);
GO
