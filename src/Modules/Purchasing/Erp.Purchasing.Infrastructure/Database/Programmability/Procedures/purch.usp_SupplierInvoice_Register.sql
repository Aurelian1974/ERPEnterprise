CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_Register
    @CompanyId   int,
    @Status      tinyint = NULL,
    @BlockedOnly bit = 0,
    @Search      nvarchar(300) = NULL,
    @Skip        int,
    @Take        int
AS
BEGIN
    -- Registrul facturilor de furnizor de pe ecran (02.04 A5 11, a5-05; R141): o pagina, cele mai noi intai, apoi totalul pe filtru. Starea, „blocate la plata” si
    -- cautarea (numar, documentul furnizorului, furnizor) se aplica inaintea paginarii. @Search vine cu caracterele speciale ale lui LIKE marcate literal.
    -- Furnizorul e cel efectiv (SP-24): factura unui furnizor unit in altul se cauta si se arata la cel pastrat. Rapoartele citesc purch.usp_SupplierInvoice_List.
    -- Doua seturi: randurile paginii si totalul, numarat separat, ca o pagina de dincolo de capat (goala) sa-l poarte tot pe cel real.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Key nvarchar(300) = UPPER(@Search);
    DECLARE @DocKey nvarchar(300) = NULLIF(REPLACE(REPLACE(REPLACE(REPLACE(@Key, N' ', N''), N'-', N''), N'/', N''), N'.', N''), N'');

    SELECT i.Id, i.DocKind, i.Number, i.SupplierDocNo, p.Id AS PartnerId, p.Name AS PartnerName, i.DocumentDate, i.AccountingDate, i.[Status], i.CurrencyCode,
           i.NetAmount, i.TotalAmount, i.TotalAmountRon, i.MatchStatus, i.ApprovalStatus, i.PaymentBlockReason, i.EInvoiceStatus, t.Code AS TransactionCode, i.RowVersion
    FROM purch.SupplierInvoice AS i
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = i.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, i.PartnerId)
    JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
    WHERE i.CompanyId = @CompanyId AND (@Status IS NULL OR i.[Status] = @Status) AND (@BlockedOnly = 0 OR i.PaymentBlockReason IS NOT NULL)
      AND (@Search IS NULL OR i.NumberKey LIKE N'%' + @Key + N'%' OR i.SupplierDocKey LIKE N'%' + @DocKey + N'%' OR p.NameSearch LIKE @Search + N'%')
    ORDER BY i.DocumentDate DESC, i.Id DESC
    OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY
    OPTION (RECOMPILE);

    SELECT COUNT(*) AS Total
    FROM purch.SupplierInvoice AS i
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = i.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, i.PartnerId)
    WHERE i.CompanyId = @CompanyId AND (@Status IS NULL OR i.[Status] = @Status) AND (@BlockedOnly = 0 OR i.PaymentBlockReason IS NOT NULL)
      AND (@Search IS NULL OR i.NumberKey LIKE N'%' + @Key + N'%' OR i.SupplierDocKey LIKE N'%' + @DocKey + N'%' OR p.NameSearch LIKE @Search + N'%')
    OPTION (RECOMPILE);
END;
