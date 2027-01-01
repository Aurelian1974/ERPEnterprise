CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoiceTrade_Follow
    @CompanyId       int,
    @InvoiceId       bigint,
    @OldPartnerId    int,
    @OldDocumentDate date,
    @Lines           nvarchar(max),
    @UserId          int
AS
BEGIN
    -- Datele de comert exterior ale unei ciorne modificate (02.04 A6 4.1.1; R315), dupa salvarea ei si inaintea propunerilor noi (usp_SupplierInvoiceTrade_Ensure):
    -- - alt furnizor: termenul de livrare, transportul, natura tranzactiei si tara de expediere se iau din conditiile si tara celui nou, iar verificarea VIES si motivul
    --   taxarii inverse, care erau ale celui vechi, se sterg; furnizorul din Romania nu are date de comert exterior;
    -- - alta data a facturii: data livrarii propusa din ea o urmeaza; cea venita din NIR sau corectata de utilizator ramane;
    -- - liniile pastrate isi iau datele cu ele la numarul nou, cu masa si cantitatea suplimentara in proportia cantitatii (cea care n-ar mai incapea in coloana ramane
    --   necompletata); datele celorlalte se sterg.
    -- @Lines = JSON {LineNumber, OldLineNumber, OldQtyBase} pentru liniile pastrate. @OldPartnerId, @OldDocumentDate: cele dinaintea salvarii.
    -- SP-07, exceptie: @Lines e JSON, ca la celelalte proceduri ale facturii (purch.usp_SupplierInvoice_Save); forma listelor structurate se hotaraste la R201.
    -- Factura care nu e a firmei: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PartnerId int, @DocumentDate date, @Country char(2);
    SELECT @PartnerId = i.PartnerId, @DocumentDate = i.DocumentDate, @Country = p.CountryCode
    FROM purch.SupplierInvoice AS i JOIN core.Partner AS p ON p.Id = i.PartnerId
    WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId;
    IF @PartnerId IS NULL
        THROW 53017, N'Factura nu există.', 1;

    IF @Country = 'RO'
    BEGIN
        DELETE FROM purch.SupplierInvoiceLineTrade WHERE InvoiceId = @InvoiceId;
        DELETE FROM purch.SupplierInvoiceTrade WHERE InvoiceId = @InvoiceId;
        RETURN;
    END;

    CREATE TABLE #Kept (LineNumber smallint NOT NULL PRIMARY KEY, OldLineNumber smallint NOT NULL, OldQtyBase decimal(19,6) NOT NULL);
    INSERT INTO #Kept (LineNumber, OldLineNumber, OldQtyBase)
    SELECT LineNumber, OldLineNumber, OldQtyBase
    FROM OPENJSON(@Lines) WITH (LineNumber smallint, OldLineNumber smallint, OldQtyBase decimal(19,6))
    WHERE OldQtyBase <> 0;

    DELETE lt FROM purch.SupplierInvoiceLineTrade AS lt
    WHERE lt.InvoiceId = @InvoiceId AND NOT EXISTS (SELECT 1 FROM #Kept AS k WHERE k.OldLineNumber = lt.LineNumber);

    UPDATE lt
    SET LineNumber = k.LineNumber,
        NetMassKg = CASE WHEN l.QtyBase = k.OldQtyBase THEN lt.NetMassKg ELSE TRY_CONVERT(decimal(19,6), lt.NetMassKg * l.QtyBase / k.OldQtyBase) END,
        SupplementaryQty = CASE WHEN l.QtyBase = k.OldQtyBase THEN lt.SupplementaryQty ELSE TRY_CONVERT(decimal(19,6), lt.SupplementaryQty * l.QtyBase / k.OldQtyBase) END
    FROM purch.SupplierInvoiceLineTrade AS lt
    JOIN #Kept AS k ON k.OldLineNumber = lt.LineNumber
    JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = lt.InvoiceId AND l.LineNumber = k.LineNumber
    WHERE lt.InvoiceId = @InvoiceId;

    IF @PartnerId <> @OldPartnerId
    BEGIN
        UPDATE t
        SET Incoterm = st.Incoterm, IncotermPlace = st.IncotermPlace, TransportModeCode = st.TransportModeCode, TransactionNatureCode = st.TransactionNatureCode,
            DispatchCountryCode = @Country, ViesCheckId = NULL, ReverseChargeReason = NULL, ReverseChargeApprovedBy = NULL, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        FROM purch.SupplierInvoiceTrade AS t
        LEFT JOIN purch.SupplierTerms AS st ON st.CompanyId = @CompanyId AND st.PartnerId = @PartnerId
        WHERE t.InvoiceId = @InvoiceId;

        -- Originea luata din tara furnizorului vechi, la articolul fara tara de origine.
        UPDATE lt
        SET OriginCountryCode = @Country
        FROM purch.SupplierInvoiceLineTrade AS lt
        JOIN core.ItemVariant AS v ON v.Id = lt.ItemVariantId
        LEFT JOIN core.ItemTradeInfo AS ti ON ti.ItemId = v.ItemId
        WHERE lt.InvoiceId = @InvoiceId AND ti.CountryOfOriginCode IS NULL
          AND lt.OriginCountryCode = (SELECT CountryCode FROM core.Partner WHERE Id = @OldPartnerId);
    END;

    IF @DocumentDate <> @OldDocumentDate
        UPDATE purch.SupplierInvoiceTrade
        SET SupplyDate = @DocumentDate, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE InvoiceId = @InvoiceId AND SupplyDate = @OldDocumentDate
          AND NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceLine AS l WHERE l.InvoiceId = @InvoiceId AND l.SourceDocumentType = 'Purchasing.GoodsReceipt');
END;
