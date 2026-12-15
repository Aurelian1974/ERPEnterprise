CREATE OR ALTER PROCEDURE core.usp_CpvCode_Search
    @Query nvarchar(100) = NULL,
    @Top   int = 50
AS
BEGIN
    -- Codurile CPV active dupa inceputul codului (cu sau fara cifra de control) sau dupa denumirea romana.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT TOP (@Top) Code, [Level], NameRo, NameEn
    FROM core.CpvCode
    WHERE IsActive = 1
      AND (@Query IS NULL OR Code LIKE REPLACE(@Query, ' ', '') + '%' OR NameRo LIKE N'%' + @Query + N'%')
    ORDER BY Code;
END;
