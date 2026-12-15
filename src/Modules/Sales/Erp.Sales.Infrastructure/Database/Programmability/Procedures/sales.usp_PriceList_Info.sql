CREATE OR ALTER PROCEDURE sales.usp_PriceList_Info
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Datele unei liste pentru celelalte module (IPriceListQueries.GetAsync): firma, felul, moneda, baza de TVA, activitatea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id, CompanyId, Code, Name, Kind, CurrencyCode, PricesIncludeVat, IsActive FROM sales.PriceList WHERE Id = @Id AND CompanyId = @CompanyId;
END;
