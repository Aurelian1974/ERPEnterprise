CREATE OR ALTER PROCEDURE sales.usp_CustomerItem_List
    @CompanyId     int,
    @PartnerId     int = NULL,
    @ItemVariantId int = NULL,
    @OnlyListed    bit = 0
AS
BEGIN
    -- Catalogul clientului (02.03, V1 3.6) vazut din firma curenta: randurile firmei si cele valabile in toate firmele (CompanyId NULL),
    -- dupa client sau dupa varianta. Listat azi = IsListed si data curenta in perioada (data o pune aplicatia la folosire).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.CompanyId, c.PartnerId, p.Name AS PartnerName, c.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, c.CustomerCode,
           c.CustomerName, c.OrderUomId, u.Code AS OrderUomCode, c.OrderMultiple, c.IsListed, c.ListedFrom, c.ListedTo, c.Source, c.IsActive, c.RowVersion
    FROM sales.CustomerItem AS c
    JOIN core.Partner AS p ON p.Id = c.PartnerId
    JOIN core.ItemVariant AS v ON v.Id = c.ItemVariantId
    JOIN core.UnitOfMeasure AS u ON u.Id = c.OrderUomId
    WHERE (c.CompanyId IS NULL OR c.CompanyId = @CompanyId)
      AND (@PartnerId IS NULL OR c.PartnerId = @PartnerId)
      AND (@ItemVariantId IS NULL OR c.ItemVariantId = @ItemVariantId)
      AND (@OnlyListed = 0 OR c.IsListed = 1)
    ORDER BY p.Name, v.Code, c.CustomerCode;
END;
