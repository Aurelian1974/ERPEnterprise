CREATE OR ALTER PROCEDURE purch.usp_CostTarget_List
    @CompanyId int
AS
BEGIN
    -- Centrele de cost si proiectele firmei (02.04, A1 3.5, R312): cele active si valabile azi (ziua Romaniei), pentru regula de potrivire pe denumire.
    -- DimensionType = COST_CENTER sau PROJECT.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date);

    SELECT d.Id, d.DimensionType, d.Code, d.Name
    FROM core.DimensionValue AS d
    WHERE d.CompanyId = @CompanyId AND d.IsActive = 1 AND d.DimensionType IN ('COST_CENTER', 'PROJECT')
      AND (d.ValidFrom IS NULL OR d.ValidFrom <= @Today) AND (d.ValidTo IS NULL OR d.ValidTo >= @Today)
    ORDER BY d.DimensionType, d.Code;
END;
