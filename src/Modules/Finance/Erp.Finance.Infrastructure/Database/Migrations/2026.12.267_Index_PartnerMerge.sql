-- 02.01 (N5.4, unificarea partenerilor): indecsi pe coloanele de partener filtrate de consumatorul PartenerUnificat care nu aveau un index care sa
-- inceapa cu ele (SQL: cheile straine indexate). Fara ei, actualizarile din tranzactia consumatorului ar scana tabela si ar tine blocarile pana la
-- commit. Cele cu index (CompanyId, PartnerId, ...) sunt cautate prin filtrul pe firme din procedura.
CREATE INDEX IX_BankStatementLinePart_PartnerId ON fin.BankStatementLinePart (PartnerId) INCLUDE (BankStatementLineId) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_MatchingRule_PartnerId ON fin.MatchingRule (PartnerId) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_PartnerFinanceProfile_PartnerId ON fin.PartnerFinanceProfile (PartnerId);
GO
