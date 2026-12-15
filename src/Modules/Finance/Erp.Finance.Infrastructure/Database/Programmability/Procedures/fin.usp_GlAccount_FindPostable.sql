CREATE OR ALTER PROCEDURE fin.usp_GlAccount_FindPostable
    @CompanyId  int,
    @Code       nvarchar(20),
    @OnDate     date
AS
BEGIN
    -- Contul care poate primi note la o data (C1 6, IChartOfAccountsQueries): al planului romanesc, frunza, activ, in vigoare, comun sau al
    -- firmei. Fara rand daca nu exista; al doilea set spune de ce (pentru mesajul validarii).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Chart int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

    SELECT a.Id, a.Code, a.Name, a.AccountType, CAST(1 AS bit) AS IsPostable, a.CurrencyMode, a.CurrencyCode, a.PartyRequirement, a.CompanyId
    FROM fin.GlAccount AS a
    WHERE a.ChartId = @Chart AND a.CodeKey = UPPER(@Code) AND a.IsActive = 1
      AND (a.IsPostable = 1 OR (a.Level > 2 AND NOT EXISTS (SELECT 1 FROM fin.GlAccount AS k WHERE k.ParentId = a.Id AND k.IsActive = 1
            AND (k.ValidFrom IS NULL OR k.ValidFrom <= @OnDate) AND (k.ValidTo IS NULL OR k.ValidTo >= @OnDate))))
      AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId)
      AND (a.ValidFrom IS NULL OR a.ValidFrom <= @OnDate) AND (a.ValidTo IS NULL OR a.ValidTo >= @OnDate);

    SELECT CASE
               WHEN a.Id IS NULL THEN 1
               WHEN a.CompanyId IS NOT NULL AND a.CompanyId <> @CompanyId THEN 1
               WHEN a.IsActive = 0 OR (a.ValidFrom IS NOT NULL AND a.ValidFrom > @OnDate) OR (a.ValidTo IS NOT NULL AND a.ValidTo < @OnDate) THEN 2
               WHEN a.IsPostable = 0 AND (a.Level <= 2 OR EXISTS (SELECT 1 FROM fin.GlAccount AS k WHERE k.ParentId = a.Id AND k.IsActive = 1
                    AND (k.ValidFrom IS NULL OR k.ValidFrom <= @OnDate) AND (k.ValidTo IS NULL OR k.ValidTo >= @OnDate))) THEN 3
               ELSE 0 END AS Reason
    FROM (SELECT 1 AS One) AS d
    LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.CodeKey = UPPER(@Code);
END;
