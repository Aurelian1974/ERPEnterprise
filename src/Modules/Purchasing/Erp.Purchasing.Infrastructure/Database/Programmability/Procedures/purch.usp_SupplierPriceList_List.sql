CREATE OR ALTER PROCEDURE purch.usp_SupplierPriceList_List
    @CompanyId int,
    @PartnerId int = NULL,
    @Status    tinyint = NULL
AS
BEGIN
    -- Listele de preturi ale furnizorilor din firma (02.04, A1 3.6), cu numele furnizorului si numarul de linii; cele mai noi primele.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT h.Id, h.PartnerId, p.Name AS PartnerName, h.Code, h.Name, h.CurrencyCode, h.PricesIncludeVat, h.ValidFrom, h.ValidTo, h.SourceQuotationId,
           h.Status, h.Notes, (SELECT COUNT(*) FROM purch.SupplierPriceListLine AS l WHERE l.PriceListId = h.Id) AS LineCount, h.RowVersion
    FROM purch.SupplierPriceList AS h
    JOIN core.Partner AS p ON p.Id = h.PartnerId
    WHERE h.CompanyId = @CompanyId AND (@PartnerId IS NULL OR h.PartnerId = @PartnerId) AND (@Status IS NULL OR h.Status = @Status)
    ORDER BY h.ValidFrom DESC, h.Id DESC;
END;
