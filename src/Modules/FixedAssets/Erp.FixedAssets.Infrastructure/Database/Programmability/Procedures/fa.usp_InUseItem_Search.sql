CREATE OR ALTER PROCEDURE fa.usp_InUseItem_Search
    @Search nvarchar(100) = NULL,
    @Take   int = 30
AS
BEGIN
    -- Articolele de tip obiect de inventar (ItemType 9) pentru darea in folosinta manuala (m6-02; pasul M6.1): cautare prefix pe cod sau denumire
    -- (SARGable, SQL-24/25), numai articolele active.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Prefix nvarchar(101) = CASE WHEN NULLIF(LTRIM(RTRIM(@Search)), N'') IS NULL THEN NULL ELSE LTRIM(RTRIM(@Search)) + N'%' END;

    SELECT TOP (@Take) i.Id, i.Code, i.Name, u.Code AS UomCode
    FROM core.Item AS i
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    WHERE i.ItemType = 9 AND i.IsActive = 1
      AND (@Prefix IS NULL OR i.CodeKey LIKE UPPER(@Prefix) OR i.NameSearch LIKE @Prefix)
    ORDER BY i.Name, i.Code;
END;
