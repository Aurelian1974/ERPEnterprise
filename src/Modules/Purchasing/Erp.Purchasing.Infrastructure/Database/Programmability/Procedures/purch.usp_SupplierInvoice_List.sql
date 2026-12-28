CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_List
    @CompanyId int,
    @Status    tinyint = NULL,
    @PartnerId int = NULL,
    @From      date = NULL,
    @To        date = NULL,
    @AfterDate date = NULL,
    @AfterId   bigint = NULL,
    @Take      int = 1000
AS
BEGIN
    -- Facturile de furnizor ale firmei pentru rapoarte (02.04, A5 11), cele mai noi intai; filtrabile pe stare, furnizor si perioada (data facturii). Ecranul
    -- citeste purch.usp_SupplierInvoice_Register. Furnizorul e cel efectiv (SP-24): factura unui furnizor unit in altul apare la cel pastrat, iar @PartnerId
    -- cuprinde tot grupul unificat.
    -- Pe pagini (SP-10): @Take randuri de dupa ultimul rand citit (@AfterDate, @AfterId; NULL = prima pagina).
    -- Marginea simpla pe data si RECOMPILE (SP-11) pornesc cautarea din index de la ultimul rand citit.
    -- Starea facturii (SupplierInvoice.Status): 1 ciorna, 2 in aprobare, 3 validata, 4 stornata, 9 anulata; DocKind: 1 factura, 2 avans, 3 nota de credit.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (@Take) i.Id, i.DocKind, i.Number, i.SupplierDocNo, p.Id AS PartnerId, p.Name AS PartnerName, i.DocumentDate, i.AccountingDate, i.[Status], i.CurrencyCode,
           i.NetAmount, i.TotalAmount, i.TotalAmountRon, i.MatchStatus, i.ApprovalStatus, i.PaymentBlockReason, i.EInvoiceStatus, t.Code AS TransactionCode, i.RowVersion
    FROM purch.SupplierInvoice AS i
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = i.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, i.PartnerId)
    JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
    WHERE i.CompanyId = @CompanyId AND (@Status IS NULL OR i.[Status] = @Status) AND (@PartnerId IS NULL OR i.PartnerId IN (SELECT m.PartnerId FROM core.fn_PartnerMembers(@PartnerId) AS m))
      AND (@From IS NULL OR i.DocumentDate >= @From) AND (@To IS NULL OR i.DocumentDate <= @To)
      AND (@AfterDate IS NULL OR i.DocumentDate <= @AfterDate) AND (@AfterId IS NULL OR i.DocumentDate < @AfterDate OR i.Id < @AfterId)
    ORDER BY i.DocumentDate DESC, i.Id DESC
    OPTION (RECOMPILE);
END;
