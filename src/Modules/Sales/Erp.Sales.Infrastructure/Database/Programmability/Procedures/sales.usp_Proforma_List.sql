CREATE OR ALTER PROCEDURE sales.usp_Proforma_List
    @CompanyId    int,
    @UserId       int,
    @Today        date,
    @Status       tinyint = NULL,
    @PartnerId    int = NULL,
    @SalesOrderId bigint = NULL,
    @Search       nvarchar(50) = NULL
AS
BEGIN
    -- Proformele firmei (V3 3.11), pe portofoliul utilizatorului; cele mai noi primele (cel mult 500).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    SELECT TOP (500) p.Id, p.Number, p.DocDate, p.DueDate, p.Kind, p.PartnerId, pa.Name AS PartnerName, p.SalesOrderId, o.Number AS SalesOrderNumber,
           p.CurrencyCode, p.TotalAmount, p.PaidAmount, p.[Status]
    FROM sales.SalesProforma AS p
    JOIN core.Partner AS pa ON pa.Id = p.PartnerId
    LEFT JOIN sales.SalesOrder AS o ON o.Id = p.SalesOrderId
    WHERE p.CompanyId = @CompanyId AND (@Status IS NULL OR p.[Status] = @Status) AND (@PartnerId IS NULL OR p.PartnerId = @PartnerId)
      AND (@SalesOrderId IS NULL OR p.SalesOrderId = @SalesOrderId)
      AND (@Search IS NULL OR p.Number LIKE N'%' + @Search + N'%' OR pa.Name LIKE N'%' + @Search + N'%')
      AND (@Scope = 1 OR p.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today)))
    ORDER BY p.DocDate DESC, p.Id DESC;
END;
