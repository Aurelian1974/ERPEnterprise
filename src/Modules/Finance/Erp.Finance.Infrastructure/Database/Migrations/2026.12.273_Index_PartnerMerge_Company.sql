-- 02.01 (N5.4, unificarea partenerilor; R99): indecsii din 2026.12.267 pe tabelele pe firma incep cu CompanyId (SQL-16c), iar
-- fin.usp_Partner_Merge ii cauta cu filtrul pe firme. Profilul financiar are deja cheia unica (CompanyId, PartnerId, Role).
DROP INDEX IX_PartnerFinanceProfile_PartnerId ON fin.PartnerFinanceProfile;
DROP INDEX IX_MatchingRule_PartnerId ON fin.MatchingRule;
CREATE INDEX IX_MatchingRule_CompanyId_PartnerId ON fin.MatchingRule (CompanyId, PartnerId) WHERE PartnerId IS NOT NULL;
GO
