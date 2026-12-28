CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_List
    @CompanyId int,
    @Today     date,
    @From      date = NULL,
    @To        date = NULL,
    @AfterDate date = NULL,
    @AfterId   bigint = NULL,
    @Take      int
AS
BEGIN
    -- Raportul „Comenzi deschise” (02.04 A7 10): comenzile aprobate, trimise sau confirmate, cu data in perioada @From-@To (NULL = fara capat). Aceleasi randuri
    -- ca registrul de pe ecran (purch.fn_PurchaseOrderRows).
    -- Pe pagini (SP-10): @Take comenzi, cele mai noi intai, de dupa ultima citita (@AfterDate, @AfterId; NULL = prima pagina).
    -- Marginea simpla pe data si RECOMPILE (SP-11) pornesc cautarea din index de la ultimul rand citit.
    -- Starea comenzii (Status): 3 confirmata, 5 aprobata, 6 trimisa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (@Take) r.Id, r.Number, r.DocDate, r.PartnerId, r.PartnerName, r.BuyerUserId, r.CurrencyCode, r.[Status], r.Revision, r.ConfirmationRequired,
           r.NetAmount, r.NetAmountRon, r.TotalAmount, r.SentAt, r.RequiredLevel, r.CurrentLevel, r.NextExpectedDate, r.ReceivedPct, r.InvoicedPct, r.IsOverdue,
           r.RowVersion
    FROM purch.fn_PurchaseOrderRows(@CompanyId, @Today) AS r
    WHERE r.[Status] IN (3, 5, 6) AND (@From IS NULL OR r.DocDate >= @From) AND (@To IS NULL OR r.DocDate <= @To)
      AND (@AfterDate IS NULL OR r.DocDate <= @AfterDate) AND (@AfterId IS NULL OR r.DocDate < @AfterDate OR r.Id < @AfterId)
    ORDER BY r.DocDate DESC, r.Id DESC
    OPTION (RECOMPILE);
END;
