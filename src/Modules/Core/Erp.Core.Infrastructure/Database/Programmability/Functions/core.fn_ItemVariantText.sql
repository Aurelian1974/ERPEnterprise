CREATE OR ALTER FUNCTION core.fn_ItemVariantText
(
    @Template nvarchar(250),
    @ItemId   int,
    @Value1   int,
    @Value2   int,
    @Value3   int,
    @ForSku   bit
)
RETURNS nvarchar(250)
AS
BEGIN
    -- Sablonul de denumire / SKU al variantei (02.01, 3.3.1; A3). Jetoane: {ITEM} (codul articolului la SKU, denumirea la denumire), {AX1}-{AX3} (codul sau denumirea
    -- valorii din slot) si {<CodSablon>} pentru atributele familiei (valoarea de lista cu cod/denumire, numarul sau textul). Jetoanele goale dispar, iar
    -- separatorii ramasi dubli se curata (spatiu la denumire, „-” la SKU). Fara sablon: articolul urmat de valori.
    DECLARE @FamilyId int, @ItemText nvarchar(250);
    SELECT @FamilyId = i.ItemFamilyId, @ItemText = CASE WHEN @ForSku = 1 THEN i.Code ELSE i.Name END FROM core.Item AS i WHERE i.Id = @ItemId;

    DECLARE @T nvarchar(500) = COALESCE(@Template,
        CASE WHEN @ForSku = 1 THEN N'{ITEM}-{AX1}-{AX2}-{AX3}' ELSE N'{ITEM} {AX1} {AX2} {AX3}' END);

    SET @T = REPLACE(@T, N'{ITEM}', COALESCE(@ItemText, N''));
    SET @T = REPLACE(@T, N'{AX1}', COALESCE((SELECT CASE WHEN @ForSku = 1 THEN Code ELSE Name END FROM core.ValueListValue WHERE Id = @Value1), N''));
    SET @T = REPLACE(@T, N'{AX2}', COALESCE((SELECT CASE WHEN @ForSku = 1 THEN Code ELSE Name END FROM core.ValueListValue WHERE Id = @Value2), N''));
    SET @T = REPLACE(@T, N'{AX3}', COALESCE((SELECT CASE WHEN @ForSku = 1 THEN Code ELSE Name END FROM core.ValueListValue WHERE Id = @Value3), N''));

    DECLARE @Tokens TABLE (Id int IDENTITY(1,1) PRIMARY KEY, TemplateCode nvarchar(30) NOT NULL, Txt nvarchar(250) NOT NULL);
    INSERT INTO @Tokens (TemplateCode, Txt)
    SELECT fa.TemplateCode,
           COALESCE(CASE WHEN a.ValueId IS NOT NULL THEN (SELECT CASE WHEN @ForSku = 1 THEN v.Code ELSE v.Name END FROM core.ValueListValue AS v WHERE v.Id = a.ValueId)
                         WHEN a.NumberValue IS NOT NULL THEN CAST(CAST(a.NumberValue AS float) AS nvarchar(50))
                         ELSE a.TextValue END, N'')
    FROM core.ItemFamilyAttribute AS fa
    LEFT JOIN core.ItemAttribute AS a ON a.AttributeId = fa.AttributeId AND a.ItemId = @ItemId
    WHERE fa.ItemFamilyId = @FamilyId;

    DECLARE @I int = 1, @N int = (SELECT COUNT(*) FROM @Tokens);
    WHILE @I <= @N
    BEGIN
        SELECT @T = REPLACE(@T, N'{' + TemplateCode + N'}', Txt) FROM @Tokens WHERE Id = @I;
        SET @I += 1;
    END;

    IF @ForSku = 1
    BEGIN
        WHILE CHARINDEX(N'--', @T) > 0 SET @T = REPLACE(@T, N'--', N'-');
        SET @T = REPLACE(REPLACE(REPLACE(@T, N' ', N''), N'-.', N'.'), N'.-', N'.');
        IF LEFT(@T, 1) = N'-' SET @T = SUBSTRING(@T, 2, 500);
        IF RIGHT(@T, 1) = N'-' SET @T = LEFT(@T, LEN(@T) - 1);
    END
    ELSE
    BEGIN
        WHILE CHARINDEX(N'  ', @T) > 0 SET @T = REPLACE(@T, N'  ', N' ');
        SET @T = LTRIM(RTRIM(@T));
    END;

    RETURN LEFT(@T, CASE WHEN @ForSku = 1 THEN 50 ELSE 250 END);
END;
