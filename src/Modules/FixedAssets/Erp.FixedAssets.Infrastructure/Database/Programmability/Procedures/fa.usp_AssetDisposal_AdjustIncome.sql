CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_AdjustIncome
    @CompanyId           int,
    @SourceDocumentType  varchar(40),
    @SalesInvoiceId      bigint,
    @CreditNoteId        bigint,
    @AdjustmentDate      date,
    @Lines               fa.AssetSaleIncomeAdjustmentList READONLY,
    @UserId              int
AS
BEGIN
    -- Nota de credit pentru diferenta de pret pe factura FV-MF (decizia D4, 13.12.2026), in tranzactia validarii notei: venitul liniei iesirii IMF-VZ se
    -- ajusteaza cu suma liniei notei (rezultatul cedarii se schimba), fisa ramane iesita. Refuzat (65660): factura fara vanzare validata, transferul in
    -- grup (intrarea primitorului are pretul facturii: se storneaza integral), o fisa care nu e pe vanzare, venitul care ar deveni negativ.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @DisposalId bigint, @Kind varchar(20);
    SELECT TOP (1) @DisposalId = d.Id, @Kind = d.DisposalKind
    FROM fa.AssetDisposal AS d WITH (UPDLOCK, HOLDLOCK)
    WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = @SourceDocumentType AND d.SourceDocumentId = @SalesInvoiceId AND d.[Status] = 3
    ORDER BY d.Id DESC;

    IF @DisposalId IS NULL
        THROW 65660, N'Factura creditată nu are o vânzare de mijloace fixe validată.', 1;
    IF @Kind <> 'SALE'
        THROW 65660, N'Transferul în grup nu primește note de credit valorice: stornați integral factura și emiteți alta cu prețul corect.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS x
               WHERE NOT EXISTS (SELECT 1 FROM fa.AssetDisposalLine AS l WHERE l.AssetDisposalId = @DisposalId AND l.AssetId = x.AssetId AND l.IncomeAmount IS NOT NULL))
        THROW 65660, N'O linie a notei de credit nu are fișa vândută pe factură.', 1;

    INSERT INTO fa.AssetDisposalIncomeAdjustment (AssetDisposalLineId, CreditNoteId, CreditNoteLineId, AdjustmentDate, Amount, CreatedBy)
    SELECT l.Id, @CreditNoteId, x.CreditNoteLineId, @AdjustmentDate, x.Amount, @UserId
    FROM @Lines AS x
    INNER JOIN fa.AssetDisposalLine AS l ON l.AssetDisposalId = @DisposalId AND l.AssetId = x.AssetId;

    IF EXISTS (SELECT 1 FROM fa.AssetDisposalLine AS l
               WHERE l.AssetDisposalId = @DisposalId AND l.IncomeAmount IS NOT NULL
                 AND l.IncomeAmount + (SELECT ISNULL(SUM(a.Amount), 0) FROM fa.AssetDisposalIncomeAdjustment AS a WHERE a.AssetDisposalLineId = l.Id) < 0)
        THROW 65660, N'Nota de credit ar face negativ venitul din vânzarea fișei.', 1;
END;
