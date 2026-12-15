CREATE OR ALTER PROCEDURE sales.usp_Quote_LineData
    @CompanyId int,
    @PartnerId int,
    @DocDate   date,
    @Items     nvarchar(max) = NULL
AS
BEGIN
    -- Datele pentru liniile ofertei (V3 3.3): pe varianta, UM-ul (cerut, altfel UM-ul de comanda din catalogul clientului, altfel cel de baza) cu factorul lui
    -- (NULL = UM in afara setului articolului), cota de TVA a articolului in vigoare la data ofertei si codul clientului; apoi setarile ofertelor ale firmei,
    -- partenerul si contactele lui. @Items: [{ "ItemVariantId": 1, "UomId": null }].
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH Req AS (
        SELECT DISTINCT r.ItemVariantId, r.UomId
        FROM OPENJSON(ISNULL(@Items, N'[]')) WITH (ItemVariantId int '$.ItemVariantId', UomId int '$.UomId') AS r
    ), Base AS (
        SELECT r.ItemVariantId, r.UomId AS RequestedUomId, i.Id AS ItemId, v.Code AS VariantCode, CAST(CASE WHEN v.IsActive = 1 AND i.IsActive = 1 THEN 1 ELSE 0 END AS bit) AS IsActive,
               i.IsStockable, i.BaseUomId, i.UomSetId, i.DefaultVatRateId, ci.CustomerCode, ci.OrderUomId,
               COALESCE(r.UomId, ci.OrderUomId, i.BaseUomId) AS UomId
        FROM Req AS r
        JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId
        JOIN core.Item AS i ON i.Id = v.ItemId
        OUTER APPLY (SELECT TOP (1) c.CustomerCode, c.OrderUomId FROM sales.CustomerItem AS c
                     WHERE c.PartnerId = @PartnerId AND c.ItemVariantId = r.ItemVariantId AND c.IsActive = 1 AND (c.CompanyId IS NULL OR c.CompanyId = @CompanyId)
                     ORDER BY CASE WHEN c.CompanyId IS NULL THEN 1 ELSE 0 END) AS ci
    )
    SELECT b.ItemVariantId, b.RequestedUomId, b.ItemId, b.VariantCode, b.IsActive, b.IsStockable, b.UomId,
           CASE WHEN b.UomId = b.BaseUomId THEN CAST(1 AS decimal(19,6))
                ELSE COALESCE((SELECT TOP (1) iu.FactorToBase FROM core.ItemUom AS iu WHERE iu.ItemId = b.ItemId AND iu.UomId = b.UomId),
                              (SELECT TOP (1) sl.FactorToBase FROM core.UomSetLine AS sl WHERE sl.UomSetId = b.UomSetId AND sl.UomId = b.UomId)) END AS FactorToBase,
           ISNULL(cur.Id, def.Id) AS VatRateId, ISNULL(cur.[Percent], def.[Percent]) AS VatPercent, b.CustomerCode AS CustomerItemCode
    FROM Base AS b
    JOIN core.VatRate AS def ON def.Id = b.DefaultVatRateId
    OUTER APPLY (SELECT TOP (1) x.Id, x.[Percent] FROM core.VatRate AS x
                 WHERE x.Code = def.Code AND x.ValidFrom <= @DocDate AND (x.ValidTo IS NULL OR x.ValidTo >= @DocDate) ORDER BY x.ValidFrom DESC) AS cur;

    SELECT QuoteValidityDays, QuoteMaxValidityDays, QuoteSendOnApproval, QuoteFollowUpDays, QuoteExpiryReminderDays, DefaultDeliveryWarehouseId,
           DefaultPaymentMethodId
    FROM sales.SalesSettings WHERE CompanyId = @CompanyId;

    SELECT Name, IsCustomer, IsActive, Email FROM core.Partner WHERE Id = @PartnerId;

    SELECT Id, Name, Email, IsActive FROM core.PartnerContact WHERE PartnerId = @PartnerId;
END;
