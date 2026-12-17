CREATE OR ALTER PROCEDURE fin.usp_ExpenseReport_InvoiceSearch
    @CompanyId int,
    @Search    nvarchar(100) = NULL
AS
BEGIN
    -- Facturile de furnizor care se pot alege pe linia decontului (F1 3.7 regula 1): validate in Achizitii (au partida) si cu rest de plata, cele mai
    -- noi intai. Cautarea: in numarul facturii, in numele furnizorului sau la inceputul codului lui fiscal.
    -- Pe partenerul efectiv (N5.6): factura unui furnizor unit in altul apare si se cauta la cel pastrat (core.v_PartnerEffective).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (30) CAST(o.SourceDocumentId AS int) AS InvoiceId, o.DocumentNo, o.DocumentDate, p.Name AS SupplierName, o.CurrencyCode,
        -o.OpenAmount AS OpenAmount
    FROM fin.OpenItem AS o
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, o.PartnerId)
    WHERE o.CompanyId = @CompanyId AND o.Role = 2 AND o.OpenAmount <> 0 AND o.OpenAmount < 0
      AND o.SourceDocumentType = 'Purchasing.SupplierInvoice' AND o.SourceLineKey = N''
      AND (@Search IS NULL OR o.DocumentNo LIKE N'%' + @Search + N'%' OR o.DocumentNo LIKE N'%' + UPPER(@Search) + N'%'
           OR p.NameSearch LIKE N'%' + @Search + N'%' OR p.FiscalCode LIKE @Search + N'%')
    ORDER BY o.DocumentDate DESC, o.Id DESC;
END;
