CREATE OR ALTER PROCEDURE fa.usp_Construction_Source
    @CompanyId   int,
    @Mode        tinyint,
    @Ids         nvarchar(max) = NULL,
    @Statuses    nvarchar(max) = NULL
AS
BEGIN
    -- Investitia in curs ca document sursa (Nucleu 3.6.2; 02.15 M2.5a): decontarea MFI-INC (si modernizarea MVM-MODM, M4) o consuma pe antet, pe valoare, in grupul
    -- SETTLE_CIP; totalul = acumulatul (costurile active). @Mode 1: investitiile in starile din @Statuses (JSON) cu rest nedecontat, pentru asistent; @Mode 2: antetele
    -- investitiilor din @Ids (JSON), doar din firma data, cu starea si acumulatul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT c.Id AS DocumentId, c.Number, c.StartDate AS DocDate, c.Status
        FROM fa.ConstructionInProgress AS c
        WHERE c.CompanyId = @CompanyId
          AND (@Statuses IS NULL OR c.Status IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@Statuses)))
          AND c.AccumulatedAmount > c.SettledAmount
        ORDER BY c.StartDate DESC, c.Id DESC;
    ELSE IF @Mode = 2
        SELECT c.Id AS DocumentId, c.Status AS DocumentStatus, c.AccumulatedAmount AS Amount, CONCAT(c.Number, N' ', c.Name) AS Label
        FROM fa.ConstructionInProgress AS c
        WHERE c.CompanyId = @CompanyId AND c.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@Ids));
END;
