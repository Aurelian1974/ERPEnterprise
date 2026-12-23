CREATE OR ALTER PROCEDURE sales.usp_SalesApproval_Request
    @CompanyId    int,
    @DocumentType tinyint,
    @Id           bigint,
    @Level        tinyint,
    @ExtraDays    smallint,
    @UserId       int
AS
BEGIN
    -- Cererea de aprobare (V3 3.8): oferta in ciorna trece in De aprobat (2); comanda in ciorna trece in De aprobat (2), iar cea confirmata revizuita peste
    -- valoarea aprobata ramane confirmata cu ApprovalHold. Valoarea din jurnal: maxima a ofertei, neta a comenzii (in lei). Nivelul cerut se scrie pe document si in jurnal. Lipsa (52020).
    -- Proforma (3) si factura fara sursa (6) cer doar aprobarea exceptiilor de pret (V2 3.9): raman in ciorna, cu nivelul de pret deja scris; fara
    -- exceptii de aprobat sau dupa ciorna (52201).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Impartirea (valoarea neta x totalul in lei / total): deimpartitul e adus la decimal(16,4) x decimal(15,4), ca raportul sa ajunga la functia de
    -- rotunjire cu 10 zecimale, nu cu 6 (R112, G98); o valoare care nu incape in tipul ingust (TRY_CAST da NULL) se calculeaza ca inainte, fara eroarea 8115.
    BEGIN TRANSACTION;

    DECLARE @Revision smallint, @Net decimal(19,4);
    IF @DocumentType = 1
    BEGIN
        SELECT @Revision = Revision, @Net = MaxNetAmountRon FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Revision IS NULL THROW 52020, N'Oferta nu există în firmă.', 1;
        UPDATE sales.SalesQuote SET [Status] = 2, RequiredApprovalLevel = @Level, ApprovedAt = NULL, ApprovedBy = NULL, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        WHERE Id = @Id;
    END
    ELSE IF @DocumentType IN (3, 6)
    BEGIN
        DECLARE @DraftStatus tinyint, @PriceLevel tinyint;
        IF @DocumentType = 3
            SELECT @DraftStatus = [Status], @PriceLevel = PriceApprovalLevel,
                   @Net = CASE WHEN TotalAmount = 0 THEN 0 ELSE (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(ISNULL(TRY_CAST(NetAmount AS decimal(16,4)) * TRY_CAST(TotalAmountRon AS decimal(15,4)) / TotalAmount, NetAmount * TotalAmountRon / TotalAmount), @AmountDecimals, @RoundingMode) AS rnd) END
            FROM sales.SalesProforma WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        ELSE
            SELECT @DraftStatus = [Status], @PriceLevel = PriceApprovalLevel, @Net = NetAmountRon
            FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @DraftStatus IS NULL THROW 52020, N'Documentul nu există în firmă.', 1;
        IF @DraftStatus <> 1 OR @PriceLevel IS NULL
            THROW 52201, N'Documentul nu are excepții de preț de aprobat sau nu mai este în ciornă.', 1;
        SELECT @Revision = 0, @Level = @PriceLevel;
        IF @DocumentType = 3
            UPDATE sales.SalesProforma SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
        ELSE
            UPDATE sales.SalesInvoice SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint;
        SELECT @Revision = Revision, @Status = [Status], @Net = NetAmountRon FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Revision IS NULL THROW 52020, N'Comanda nu există în firmă.', 1;
        UPDATE sales.SalesOrder SET [Status] = CASE WHEN @Status = 1 THEN 2 ELSE [Status] END, ApprovalHold = CASE WHEN @Status = 3 THEN 1 ELSE 0 END,
            RequiredApprovalLevel = @Level, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END;

    INSERT INTO sales.SalesApproval (CompanyId, DocumentType, DocumentId, Revision, RequiredLevel, [Action], NetAmountRon, ExtraDays, ActorId)
    VALUES (@CompanyId, @DocumentType, @Id, @Revision, @Level, 1, @Net, @ExtraDays, @UserId);
    COMMIT;
END;