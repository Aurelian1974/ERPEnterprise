CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoiceLine_SetKind
    @CompanyId int,
    @InvoiceId bigint,
    @LineId    bigint,
    @LineKind  tinyint,
    @UserId    int
AS
BEGIN
    -- Felul unei linii de serviciu pe factura in ciorna (02.04 A5 regula 3, A6 4.3): serviciu (2), cost de achizitie (3, „408 = 401”, repartizat apoi pe NIR-uri) sau
    -- taxe vamale refacturate de comisionar (6, „446 = 401”, fara TVA). Marfa, avansul si garantia nu se schimba; o linie de cost deja consumata de un NIR sau de un
    -- CA nu se mai muta (53667). Factura iese din ciorna doar prin validare (53403).
    -- Cifrele (SP-29): factura (Status) 1 ciorna.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Kind tinyint, @VatRon decimal(19,4);
    SELECT @Status = i.[Status], @Kind = l.LineKind, @VatRon = l.VatAmountRon
    FROM purch.SupplierInvoice AS i WITH (UPDLOCK, HOLDLOCK)
    JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = i.Id
    WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId AND l.Id = @LineId;

    IF @Status IS NULL
        THROW 53017, N'Linia facturii nu există.', 1;
    IF @Status <> 1
        THROW 53403, N'Felul liniei se schimbă doar pe factura în ciornă.', 1;
    IF @Kind NOT IN (2, 3, 6) OR @LineKind NOT IN (2, 3, 6)
        THROW 53667, N'Doar liniile de serviciu se pot marca drept cost de achiziție sau taxe vamale refacturate.', 1;
    IF @LineKind = 6 AND @VatRon <> 0
        THROW 53667, N'Taxele vamale refacturate nu au TVA: alegeți o cotă de 0%% pe linie înainte de marcare.', 1;
    IF @Kind = 3 AND @LineKind <> 3
       AND EXISTS (SELECT 1 FROM purch.LandedCostConsumption WHERE SourceType = 'SupplierInvoiceLine' AND SourceLineId = @LineId)
        THROW 53667, N'Costul de achiziție a fost deja repartizat pe un NIR sau un CA.', 1;

    UPDATE purch.SupplierInvoiceLine SET LineKind = @LineKind WHERE Id = @LineId AND LineKind <> @LineKind;
    UPDATE purch.SupplierInvoice SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @InvoiceId;
END;
