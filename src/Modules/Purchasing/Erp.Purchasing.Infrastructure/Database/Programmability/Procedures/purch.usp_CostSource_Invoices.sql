CREATE OR ALTER PROCEDURE purch.usp_CostSource_Invoices
    @CompanyId int,
    @Search    nvarchar(300) = NULL,
    @Skip      int,
    @Take      int
AS
BEGIN
    -- Facturile de cost care se pot alege pe a6-02 si a6-03 (02.04 A6 4.4, 4.5): validate, cu cel putin o linie de cost de achizitie; cautate dupa numar, documentul
    -- furnizorului sau furnizor, cele mai noi intai, pe pagini. @Search vine cu caracterele speciale ale lui LIKE marcate literal.
    -- Furnizorul e cel efectiv (SP-24): documentul unui furnizor unit in altul se cauta si se arata la cel pastrat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Key nvarchar(300) = UPPER(@Search);
    DECLARE @DocKey nvarchar(300) = NULLIF(REPLACE(REPLACE(REPLACE(REPLACE(@Key, N' ', N''), N'-', N''), N'/', N''), N'.', N''), N'');

    SELECT i.Id, i.Number, i.SupplierDocNo, p.Name AS PartnerName, i.DocumentDate, COUNT(*) OVER () AS Total
    FROM purch.SupplierInvoice AS i
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = i.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, i.PartnerId)
    WHERE i.CompanyId = @CompanyId AND i.[Status] = 3
      AND EXISTS (SELECT 1 FROM purch.SupplierInvoiceLine AS l WHERE l.InvoiceId = i.Id AND l.LineKind = 3)
      AND (@Search IS NULL OR i.NumberKey LIKE N'%' + @Key + N'%' OR i.SupplierDocKey LIKE N'%' + @DocKey + N'%' OR p.NameSearch LIKE @Search + N'%')
    ORDER BY i.DocumentDate DESC, i.Id DESC
    OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY
    OPTION (RECOMPILE);
END;
