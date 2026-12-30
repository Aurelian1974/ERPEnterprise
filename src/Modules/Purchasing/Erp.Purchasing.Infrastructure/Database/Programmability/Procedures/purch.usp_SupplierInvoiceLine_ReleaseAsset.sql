CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoiceLine_ReleaseAsset
    @CompanyId int,
    @InvoiceId bigint,
    @LineId    bigint,
    @Reason    nvarchar(500),
    @UserId    int
AS
BEGIN
    -- „Nu e imobilizare” (02.15 M2 3.3, pasii M2.4 si M2.5): linia de mijloc fix (NonStockAssetKind 1) sau de investitie in curs (2) a facturii validate devine obisnuita (0),
    -- cu motivul, cine si cand. Legaturile ASSET_IN / CIP_IN le verifica apelantul (50046), in aceeasi tranzactie, iar nota de reincadrare o trimite evenimentul ImobilizareReincadrata.
    -- Linia inexistenta: 53017; linia care nu mai e de mijloc fix sau factura nevalidata: 53450. Linia cu o nota de credit din ea, in ciorna sau validata: 53431 (R214): nota
    -- scade 231, deci intai se anuleaza sau se storneaza nota, apoi linia trece pe cheltuiala, iar nota refacuta scade cheltuiala.
    -- Cifrele (SP-29): SupplierInvoice.[Status] 3 = validata; DocKind 1 = factura; IsInternalReversal 1 = stornare interna; NonStockAssetKind 0 = linie obisnuita.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Kind tinyint, @DocKind tinyint, @Internal bit;
    SELECT @Status = i.[Status], @Kind = l.NonStockAssetKind, @DocKind = i.DocKind, @Internal = i.IsInternalReversal
    FROM purch.SupplierInvoice AS i
    JOIN purch.SupplierInvoiceLine AS l WITH (UPDLOCK, HOLDLOCK) ON l.InvoiceId = i.Id
    WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId AND l.Id = @LineId;

    IF @Status IS NULL
        THROW 53017, N'Linia facturii nu există.', 1;
    IF @Status <> 3 OR @DocKind <> 1 OR @Internal = 1 OR @Kind NOT IN (1, 2)
        THROW 53450, N'Linia nu mai este o linie de imobilizare de preluat a unei facturi validate.', 1;
    DECLARE @CreditNote nvarchar(40) = (SELECT TOP (1) c.NoteNumber FROM purch.fn_InvoiceLineCreditNotes(@CompanyId, @LineId) AS c ORDER BY c.NoteId);
    IF @CreditNote IS NOT NULL
    BEGIN
        DECLARE @Message nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Linia are nota de credit ', @CreditNote, N', care scade valoarea de preluat; anulați (în ciornă) sau stornați ',
            N'întâi nota, apoi mutați linia pe cheltuială și refaceți nota.'));
        THROW 53431, @Message, 1;
    END;
    SET @Reason = NULLIF(LTRIM(RTRIM(@Reason)), N'');
    IF @Reason IS NULL
        THROW 53450, N'Motivul este obligatoriu.', 1;

    UPDATE purch.SupplierInvoiceLine
    SET NonStockAssetKind = 0, AssetReleasedAt = SYSUTCDATETIME(), AssetReleasedBy = @UserId, AssetReleaseReason = @Reason
    WHERE Id = @LineId;
END;
