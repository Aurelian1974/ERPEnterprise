CREATE OR ALTER PROCEDURE fa.usp_RecoveryVariant_Search
    @Search  nvarchar(100) = NULL
AS
BEGIN
    -- Articolele pentru materialele recuperate la casare (02.15 M5 3.3, pasul M5.2): variantele active ale articolelor stocabile, dupa prefixul codului
    -- variantei sau al denumirii (SARGable pe CodeKey si NameSearch), cel mult 30.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Prefix nvarchar(101) = NULLIF(LTRIM(RTRIM(@Search)), N'') + N'%';

    SELECT TOP (30) v.Id, v.Code, v.Name, u.Code AS UomCode
    FROM core.ItemVariant AS v
    JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    WHERE v.IsActive = 1 AND i.IsStockable = 1
      AND (@Prefix IS NULL OR v.CodeKey LIKE UPPER(@Prefix) OR v.NameSearch LIKE @Prefix)
    ORDER BY v.Code;
END;
