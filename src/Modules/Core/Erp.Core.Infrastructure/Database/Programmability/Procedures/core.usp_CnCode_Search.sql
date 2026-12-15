CREATE OR ALTER PROCEDURE core.usp_CnCode_Search
    @Query     nvarchar(100) = NULL,
    @ParentKey varchar(16)   = NULL,
    @OnlyNc8   bit           = 0,
    @Top       int           = 100
AS
BEGIN
    -- Nomenclatorul NC8 (02.04 A6 3.6): fara cautare, copiii unui rand (sau sectiunile, fara parinte), pentru arbore; cu cautare,
    -- codurile care incep cu cifrele date (spatiile ignorate) sau descrierile care contin textul, fara majuscule si diacritice (NameSearch,
    -- SQL-25). Doar randurile in vigoare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Digits varchar(16) = REPLACE(@Query, ' ', '');

    SELECT TOP (@Top) c.[Key], c.Code, c.Kind, c.ParentKey, c.DashLevel, c.NameRo, c.NameEn, c.SupplementaryUom, c.ValidFrom, c.ValidTo,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM core.CnCode AS ch WHERE ch.ParentKey = c.[Key] AND ch.ValidTo IS NULL) THEN 1 ELSE 0 END AS bit) AS HasChildren
    FROM core.CnCode AS c
    WHERE c.ValidTo IS NULL
      AND (@OnlyNc8 = 0 OR c.Kind = 5)
      AND (
            (@Query IS NULL AND ((@ParentKey IS NULL AND c.ParentKey IS NULL) OR c.ParentKey = @ParentKey))
         OR (@Query IS NOT NULL AND @Digits NOT LIKE '%[^0-9]%' AND c.Code LIKE @Digits + '%')
         OR (@Query IS NOT NULL AND @Digits LIKE '%[^0-9]%' AND c.NameSearch LIKE N'%' + @Query + N'%')
          )
    ORDER BY c.SortOrder;
END;
