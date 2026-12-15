CREATE OR ALTER PROCEDURE purch.usp_Rfq_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Cererea de oferta (02.04 A2 3.4): antetul, liniile (cu necesarul de origine) si furnizorii invitati cu starea lor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.Number, r.DocDate, r.TransactionTypeId, t.Code AS TransactionCode, r.BuyerUserId, u.DisplayName AS BuyerName, r.ResponseDueAt, r.DeliveryWarehouseId,
           r.DeliveryDate, r.CurrencyCode, r.Incoterm, r.MessageToSuppliers, r.[Language], r.EstimatedValueRon, r.[Status], r.SentAt, r.AwardedAt, r.CancelReason, r.RowVersion
    FROM purch.Rfq AS r
    JOIN core.TransactionType AS t ON t.Id = r.TransactionTypeId
    JOIN core.[User] AS u ON u.Id = r.BuyerUserId
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, l.Description, l.UomId, m.Code AS UomCode, l.UomFactor, l.Qty, l.NeededBy,
           l.Specification, l.NeedLineId, nl.NeedId, nl.WarehouseId AS NeedWarehouseId, l.EstimatedUnitPriceRon
    FROM purch.RfqLine AS l
    JOIN purch.Rfq AS r ON r.Id = l.RfqId AND r.CompanyId = @CompanyId
    JOIN core.UnitOfMeasure AS m ON m.Id = l.UomId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN purch.PurchaseNeedLine AS nl ON nl.Id = l.NeedLineId
    WHERE l.RfqId = @Id
    ORDER BY l.LineNumber;

    SELECT s.Id, s.PartnerId, p.Name AS PartnerName, p.FiscalCode, s.ContactEmail, s.[Language], s.[Status], s.SentAt, s.RespondedAt, s.DeclineReason, s.QuotationId,
           CAST(ISNULL(t.IsBlocked, 0) AS bit) AS IsBlocked
    FROM purch.RfqSupplier AS s
    JOIN purch.Rfq AS r ON r.Id = s.RfqId AND r.CompanyId = @CompanyId
    JOIN core.Partner AS p ON p.Id = s.PartnerId
    LEFT JOIN purch.SupplierTerms AS t ON t.CompanyId = r.CompanyId AND t.PartnerId = s.PartnerId
    WHERE s.RfqId = @Id
    ORDER BY p.Name;
END;
GO
