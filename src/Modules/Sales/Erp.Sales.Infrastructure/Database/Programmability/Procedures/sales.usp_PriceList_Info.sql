CREATE OR ALTER PROCEDURE sales.usp_PriceList_Info
    @Id int
AS
BEGIN
    -- SP-25, exceptie: cautare dupa Id pentru alte module sau pasi interni: intoarce firma randului, pe care o compara apelantul.
    -- Datele unei liste pentru celelalte module (IPriceListQueries.GetAsync): firma, felul, moneda, baza de TVA, activitatea.
    SET NOCOUNT ON;

    SELECT Id, CompanyId, Code, Name, Kind, CurrencyCode, PricesIncludeVat, IsActive FROM sales.PriceList WHERE Id = @Id;
END;
