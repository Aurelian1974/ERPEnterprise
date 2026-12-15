CREATE OR ALTER PROCEDURE sales.usp_PriceList_ResolveForDocument
    @CompanyId    int,
    @PartnerId    int,
    @CurrencyCode char(3)
AS
BEGIN
    -- Lista de preturi propusa pe un document de vanzare (02.03, V2 regula 1 si 3.1.1): lista proprie activa a clientului in moneda documentului, apoi
    -- lista din conditiile clientului, apoi lista grupei lui comerciale (doar o lista a firmei), apoi lista implicita a firmei in moneda documentului si,
    -- in lipsa ei, lista implicita in lei (pretul se converteste la curs). Fara lista: NULL.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT COALESCE(
        (SELECT TOP (1) Id FROM sales.PriceList WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND CurrencyCode = @CurrencyCode AND IsActive = 1),
        (SELECT l.Id FROM sales.CustomerTerms AS t JOIN sales.PriceList AS l ON l.Id = t.PriceListId AND l.IsActive = 1
         WHERE t.CompanyId = @CompanyId AND t.PartnerId = @PartnerId),
        (SELECT l.Id FROM sales.CustomerTerms AS t JOIN sales.CustomerGroup AS g ON g.Id = t.CustomerGroupId
         JOIN sales.PriceList AS l ON l.Id = g.PriceListId AND l.CompanyId = @CompanyId AND l.IsActive = 1
         WHERE t.CompanyId = @CompanyId AND t.PartnerId = @PartnerId),
        (SELECT TOP (1) Id FROM sales.PriceList WHERE CompanyId = @CompanyId AND Kind = 1 AND IsDefault = 1 AND IsActive = 1 AND CurrencyCode = @CurrencyCode),
        (SELECT TOP (1) Id FROM sales.PriceList WHERE CompanyId = @CompanyId AND Kind = 1 AND IsDefault = 1 AND IsActive = 1 AND CurrencyCode = 'RON')
    ) AS PriceListId;
END;
