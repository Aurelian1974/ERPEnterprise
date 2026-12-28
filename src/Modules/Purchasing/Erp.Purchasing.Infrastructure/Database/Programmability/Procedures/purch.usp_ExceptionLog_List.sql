CREATE OR ALTER PROCEDURE purch.usp_ExceptionLog_List
    @CompanyId     int,
    @FromUtc       datetime2(3),
    @ToUtc         datetime2(3),
    @ExceptionCode varchar(40) = NULL,
    @ApprovedBy    int = NULL,
    @PartnerId     int = NULL,
    @Skip          int = 0,
    @Take          int = 200,
    @AfterId       bigint = NULL
AS
BEGIN
    -- Jurnalul de exceptii pe perioada (02.04 A7 4.4), filtrat pe tip, aprobator si furnizor, cu numarul documentului; ecranul cere pagina cu @Skip (SP-11),
    -- iar raportul continua dupa ultima exceptie citita (@AfterId, SP-10). Momentul ei se ia din jurnal, care nu se modifica dupa scriere.
    -- Marginea simpla pe moment si RECOMPILE (SP-11) pornesc cautarea din index de la ultimul rand citit.
    -- Perioada vine ca interval UTC [@FromUtc, @ToUtc): zilele Romaniei convertite de aplicatie (OccurredAt e UTC).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @AfterAt datetime2(3) = (SELECT a.OccurredAt FROM purch.ExceptionLog AS a WHERE a.Id = @AfterId AND a.CompanyId = @CompanyId);

    SELECT e.Id, e.OccurredAt, e.ExceptionCode, e.DocType, e.DocId, e.DocLineId,
           COALESCE(po.Number, gr.Number, si.Number, si.SupplierDocNo, st.Number) AS DocNumber,
           e.PartnerId, p.Name AS PartnerName, e.AmountRon, e.Details, e.RequestedBy, ru.DisplayName AS RequestedByName, e.ApprovedBy,
           au.DisplayName AS ApprovedByName, e.Reason
    FROM purch.ExceptionLog AS e
    JOIN core.[User] AS ru ON ru.Id = e.RequestedBy
    JOIN core.[User] AS au ON au.Id = e.ApprovedBy
    LEFT JOIN core.Partner AS p ON p.Id = e.PartnerId
    LEFT JOIN purch.PurchaseOrder AS po ON e.DocType = 'Purchasing.PurchaseOrder' AND po.Id = e.DocId
    LEFT JOIN purch.GoodsReceipt AS gr ON e.DocType = 'Purchasing.GoodsReceipt' AND gr.Id = e.DocId
    LEFT JOIN purch.SupplierInvoice AS si ON e.DocType IN ('Purchasing.SupplierInvoice', 'Purchasing.SupplierCreditNote') AND si.Id = e.DocId
    LEFT JOIN purch.SupplierReturn AS st ON e.DocType = 'Purchasing.SupplierReturn' AND st.Id = e.DocId
    WHERE e.CompanyId = @CompanyId AND e.OccurredAt >= @FromUtc AND e.OccurredAt < @ToUtc
      AND (@ExceptionCode IS NULL OR e.ExceptionCode = @ExceptionCode) AND (@ApprovedBy IS NULL OR e.ApprovedBy = @ApprovedBy)
      AND (@PartnerId IS NULL OR e.PartnerId = @PartnerId)
      AND (@AfterAt IS NULL OR e.OccurredAt <= @AfterAt) AND (@AfterId IS NULL OR e.OccurredAt < @AfterAt OR e.Id < @AfterId)
    ORDER BY e.OccurredAt DESC, e.Id DESC
    OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY
    OPTION (RECOMPILE);
END;
GO
