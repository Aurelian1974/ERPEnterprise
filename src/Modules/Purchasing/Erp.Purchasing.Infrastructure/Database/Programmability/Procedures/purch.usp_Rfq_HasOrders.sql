CREATE OR ALTER PROCEDURE purch.usp_Rfq_HasOrders
    @CompanyId int,
    @RfqId     bigint
AS
BEGIN
    -- Daca din atribuirea cererii s-a generat o comanda (ORDER activ sau in ciorna pe o linie de oferta a ei): atribuirea e blocata (53118).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM core.DocumentLink AS d JOIN purch.SupplierQuotation AS q ON q.Id = d.SourceDocumentId
                                  WHERE d.SourceDocumentType = 'Purchasing.SupplierQuotation' AND d.ConsumptionGroup = 'ORDER' AND d.State IN (1, 2)
                                    AND q.RfqId = @RfqId AND q.CompanyId = @CompanyId) THEN 1 ELSE 0 END AS bit);
END;
GO
