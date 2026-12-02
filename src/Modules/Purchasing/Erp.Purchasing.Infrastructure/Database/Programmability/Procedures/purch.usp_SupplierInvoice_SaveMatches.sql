CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_SaveMatches
    @CompanyId   int,
    @InvoiceId   bigint,
    @Matches     nvarchar(max),
    @MatchStatus tinyint
AS
BEGIN
    -- Rezultatele potrivirii (02.04, A5 4.4): inlocuiesc potrivirea nedecisa a facturii (ciorna la salvare, factura la validare) si scriu MatchStatus pe antet.
    -- @Matches = JSON {LineId, OrderLineId, ReceiptLineId, MatchedQty, OrderPrice, ReceiptPrice, InvoicePrice, QtyDiff, PriceDiffAmountRon, Result}. Lipsa: 53017.
    -- Diferentele deja decise raman neschimbate (decizia se ia pe factura validata). Intoarce versiunea noua a facturii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @InvoiceId AND CompanyId = @CompanyId)
        THROW 53017, N'Factura nu există.', 1;

    DELETE m FROM purch.SupplierInvoiceMatch AS m JOIN purch.SupplierInvoiceLine AS l ON l.Id = m.LineId
    WHERE l.InvoiceId = @InvoiceId AND m.Decision IS NULL;

    INSERT INTO purch.SupplierInvoiceMatch (LineId, OrderLineId, ReceiptLineId, MatchedQty, OrderPrice, ReceiptPrice, InvoicePrice, QtyDiff, PriceDiffAmountRon, Result)
    SELECT x.LineId, x.OrderLineId, x.ReceiptLineId, x.MatchedQty, x.OrderPrice, x.ReceiptPrice, x.InvoicePrice, x.QtyDiff, x.PriceDiffAmountRon, x.Result
    FROM OPENJSON(@Matches) WITH (LineId bigint, OrderLineId bigint, ReceiptLineId bigint, MatchedQty decimal(19,6), OrderPrice decimal(19,6), ReceiptPrice decimal(19,6),
        InvoicePrice decimal(19,6), QtyDiff decimal(19,6), PriceDiffAmountRon decimal(19,4), Result tinyint) AS x
    JOIN purch.SupplierInvoiceLine AS l ON l.Id = x.LineId AND l.InvoiceId = @InvoiceId
    WHERE NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceMatch AS d WHERE d.LineId = x.LineId AND d.Decision IS NOT NULL);

    UPDATE purch.SupplierInvoice SET MatchStatus = @MatchStatus WHERE Id = @InvoiceId;
    SELECT RowVersion FROM purch.SupplierInvoice WHERE Id = @InvoiceId;
END;
