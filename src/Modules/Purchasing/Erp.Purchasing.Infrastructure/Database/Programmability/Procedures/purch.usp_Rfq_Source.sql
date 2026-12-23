CREATE OR ALTER PROCEDURE purch.usp_Rfq_Source
    @CompanyId int,
    @Kind      tinyint,
    @Ids       core.BigIdList READONLY
AS
BEGIN
    -- Cererile si ofertele ca surse de legaturi (Nucleu 3.6, ILinkableDocumentSource), in UM de baza. Kind 1: liniile cererii (QUOTE, informativ);
    -- 2: liniile ofertei (ORDER): cantitatea atribuita, pentru liniile acceptate, altfel cantitatea ofertata.
    -- @Ids = documentele cerute (core.BigIdList), doar ale firmei. Cifrele (SP-29): SupplierQuotationLine.Decision 1 Acceptata (0 Nedecisa, 2 Respinsa).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Kind = 1
        SELECT r.Id AS DocumentId, l.Id AS LineId, r.[Status] AS DocumentStatus, CONVERT(decimal(19,6), l.Qty * l.UomFactor) AS Qty,
               ISNULL(v.Name, l.Description) AS Label, m.Code AS Unit
        FROM purch.Rfq AS r JOIN @Ids AS d ON d.Id = r.Id
        JOIN purch.RfqLine AS l ON l.RfqId = r.Id
        JOIN core.UnitOfMeasure AS m ON m.Id = l.UomId
        LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        WHERE r.CompanyId = @CompanyId;
    ELSE
        SELECT q.Id AS DocumentId, l.Id AS LineId, q.[Status] AS DocumentStatus,
               CONVERT(decimal(19,6), CASE WHEN l.Decision = 1 AND a.Qty IS NOT NULL THEN a.Qty ELSE l.Qty * l.UomFactor END) AS Qty,
               ISNULL(v.Name, l.Description) AS Label, m.Code AS Unit
        FROM purch.SupplierQuotation AS q JOIN @Ids AS d ON d.Id = q.Id
        JOIN purch.SupplierQuotationLine AS l ON l.QuotationId = q.Id
        JOIN core.UnitOfMeasure AS m ON m.Id = l.UomId
        LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        OUTER APPLY (SELECT SUM(w.AwardedQty * rl.UomFactor) AS Qty FROM purch.RfqAward AS w JOIN purch.RfqLine AS rl ON rl.Id = w.RfqLineId
                     WHERE w.QuotationLineId = l.Id) AS a
        WHERE q.CompanyId = @CompanyId;
END;
GO
