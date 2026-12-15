CREATE OR ALTER PROCEDURE purch.usp_SupplierImport_Resolve
    @PartnerCodes nvarchar(max) = NULL,
    @VariantCodes nvarchar(max) = NULL,
    @UomCodes     nvarchar(max) = NULL
AS
BEGIN
    -- Rezolva codurile din fisierele de import ale catalogului si ale listelor de preturi (02.04, A1 4.4); fiecare parametru e un tablou JSON de coduri,
    -- comparate exact (SQL-21). Seturile: 1 parteneri (Id, Code, IsSupplier, IsActive), 2 variante (Id, Code, ItemId, IsActive), 3 UM (Id, Code),
    -- 4 UM-urile articolelor variantelor cerute (ItemVariantId, UomId), pentru verificarea setului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT p.Id, p.Code, p.IsSupplier, p.IsActive
    FROM core.Partner AS p
    JOIN (SELECT DISTINCT [value] AS Code FROM OPENJSON(ISNULL(@PartnerCodes, N'[]'))) AS c ON c.Code = p.Code;

    SELECT v.Id, v.Code, v.ItemId, v.IsActive
    FROM core.ItemVariant AS v
    JOIN (SELECT DISTINCT [value] AS Code FROM OPENJSON(ISNULL(@VariantCodes, N'[]'))) AS c ON c.Code = v.Code;

    SELECT u.Id, u.Code
    FROM core.UnitOfMeasure AS u
    JOIN (SELECT DISTINCT [value] AS Code FROM OPENJSON(ISNULL(@UomCodes, N'[]'))) AS c ON c.Code = u.Code;

    SELECT v.Id AS ItemVariantId, iu.UomId
    FROM core.ItemVariant AS v
    JOIN (SELECT DISTINCT [value] AS Code FROM OPENJSON(ISNULL(@VariantCodes, N'[]'))) AS c ON c.Code = v.Code
    JOIN core.v_ItemUom AS iu ON iu.ItemId = v.ItemId;
END;
