CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_CloseCreditRequests
    @CompanyId int,
    @InvoiceId bigint,
    @Reason    nvarchar(500),
    @ActorId   int
AS
BEGIN
    -- Nota de credit validata (FS-FF, 02.04 A5 4.11) inchide diferentele „nota de credit ceruta” ale facturii: decizia devine 3 (corectat prin alt document), cu motivul
    -- si utilizatorul; MatchStatus se recalculeaza si se intoarce. Lipsa: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @InvoiceId AND CompanyId = @CompanyId)
        THROW 53017, N'Factura nu există.', 1;

    UPDATE m
    SET Decision = 3, Reason = LEFT(CONCAT(m.Reason, CASE WHEN m.Reason IS NULL THEN N'' ELSE N' · ' END, @Reason), 500), DecidedBy = @ActorId, DecidedAt = SYSUTCDATETIME()
    FROM purch.SupplierInvoiceMatch AS m
    JOIN purch.SupplierInvoiceLine AS l ON l.Id = m.LineId
    WHERE l.InvoiceId = @InvoiceId AND m.Decision = 2;

    DECLARE @MatchStatus tinyint = CASE WHEN EXISTS (SELECT 1 FROM purch.SupplierInvoiceMatch AS m JOIN purch.SupplierInvoiceLine AS l ON l.Id = m.LineId
                                                     WHERE l.InvoiceId = @InvoiceId AND m.Result IN (3, 4) AND m.Decision IS NULL) THEN 3
                                         WHEN EXISTS (SELECT 1 FROM purch.SupplierInvoiceMatch AS m JOIN purch.SupplierInvoiceLine AS l ON l.Id = m.LineId
                                                      WHERE l.InvoiceId = @InvoiceId AND m.Result IN (3, 4)) THEN 4
                                         ELSE (SELECT MatchStatus FROM purch.SupplierInvoice WHERE Id = @InvoiceId) END;
    UPDATE purch.SupplierInvoice SET MatchStatus = @MatchStatus, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @InvoiceId;
    SELECT @MatchStatus;
END;
