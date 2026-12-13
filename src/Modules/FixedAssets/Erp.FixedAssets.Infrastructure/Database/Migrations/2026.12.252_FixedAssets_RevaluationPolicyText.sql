-- Textul politicii contabile tiparit in procesul-verbal de reevaluare pentru fisele cu valoarea neta zero (02.15 M4, raspunsul 6 al expertului contabil;
-- plan 5.1, E12). NULL = fara text.
ALTER TABLE fa.FixedAssetSettings ADD RevaluationPolicyText nvarchar(2000) NULL;
