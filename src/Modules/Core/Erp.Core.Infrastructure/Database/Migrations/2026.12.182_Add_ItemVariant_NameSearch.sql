-- Cautarea variantelor pe documente dupa cuvinte din denumire, fara majuscule si diacritice (SQL-25), ca la core.Item.NameSearch.
-- Cautarea e dupa fragmente (LIKE '%cuvant%'), nu dupa prefix, deci nu se adauga index pe coloana.
ALTER TABLE core.ItemVariant ADD NameSearch AS (Name COLLATE Latin1_General_100_CI_AI_SC_UTF8) PERSISTED;
