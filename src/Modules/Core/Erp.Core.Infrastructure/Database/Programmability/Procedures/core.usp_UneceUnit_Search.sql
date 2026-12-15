CREATE OR ALTER PROCEDURE core.usp_UneceUnit_Search
    @Query      nvarchar(50) = NULL,
    @OnlyCommon bit = 0,
    @Top        int = 50
AS
BEGIN
    -- Codurile UN/ECE (Rec. 20 cu Rec. 21) dupa cod sau denumire; intai subsetul uzual, apoi in ordinea codului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT TOP (@Top) Code, Name, IsCommon
    FROM core.UneceUnit
    WHERE (@OnlyCommon = 0 OR IsCommon = 1)
      AND (@Query IS NULL OR Code LIKE UPPER(@Query) + '%' OR Name LIKE N'%' + @Query + N'%')
    ORDER BY CASE WHEN Code = UPPER(@Query) THEN 0 ELSE 1 END, IsCommon DESC, Code;
END;
