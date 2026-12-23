CREATE OR ALTER PROCEDURE sales.usp_SalesApproval_Decide
    @CompanyId    int,
    @DocumentType tinyint,
    @Id           bigint,
    @Approve      bit,
    @Comment      nvarchar(500) = NULL,
    @RowVersion   binary(8),
    @UserId       int
AS
BEGIN
    -- Decizia de aprobare pe valoare (V3 3.8): documentul trebuie sa astepte aprobarea (52201); cel care a cerut-o nu decide (52116); aprobatorul are o
    -- regula de nivel cel putin egal cu cel cerut (52227). Oferta aprobata trece in Aprobata (5) cu valoarea aprobata = valoarea maxima; respinsa revine
    -- in ciorna; exceptiile ei de pret aprobate (V2 3.9) devin pragurile aprobate. La comanda, aprobarea doar se jurnalizeaza si se marcheaza aici (ApprovedAt/By): confirmarea o face aplicatia; comanda confirmata cu
    -- ApprovalHold se elibereaza cu valoarea noua. Respinsa: ciorna revine in ciorna, cea confirmata ramane oprita pana la o revizie noua.
    -- Proforma (3) si factura fara sursa (6), in ciorna, asteapta doar aprobarea exceptiilor de pret: aprobata, nivelul se goleste si exceptiile devin
    -- pragurile aprobate; respinsa, ramane in ciorna cu exceptiile (se schimba preturile sau se cere din nou). Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Impartirea (valoarea neta x totalul in lei / total): deimpartitul e adus la decimal(16,4) x decimal(15,4), ca raportul sa ajunga la functia de
    -- rotunjire cu 10 zecimale, nu cu 6 (R112, G98); o valoare care nu incape in tipul ingust (TRY_CAST da NULL) se calculeaza ca inainte, fara eroarea 8115.

    DECLARE @Plan TABLE (RequiredLevel tinyint NULL, OrderValueApproval bit, ReapprovalTolerancePct decimal(9,4), ApproverLevel tinyint NULL, PriceApproverLevel tinyint NULL);
    -- Regulile aprobarii se definesc pentru oferte si comenzi; proforma si factura folosesc regulile comenzilor.
    DECLARE @PlanType tinyint = CASE WHEN @DocumentType IN (3, 6) THEN 2 ELSE @DocumentType END;
    INSERT INTO @Plan EXEC sales.usp_SalesApproval_Plan @CompanyId = @CompanyId, @UserId = @UserId, @DocumentType = @PlanType, @NetAmountRon = 0, @ExtraDays = 0;
    DECLARE @ApproverLevel tinyint = (SELECT ApproverLevel FROM @Plan), @PriceApproverLevel tinyint = (SELECT PriceApproverLevel FROM @Plan);

    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8), @Required tinyint, @Revision smallint, @Net decimal(19,4), @Hold bit = 0, @PriceLevel tinyint = NULL;
    IF @DocumentType = 1
        SELECT @Status = [Status], @Current = RowVersion, @Required = RequiredApprovalLevel, @Revision = Revision, @Net = MaxNetAmountRon,
               @PriceLevel = PriceApprovalLevel
        FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    ELSE IF @DocumentType = 3
        SELECT @Status = [Status], @Current = RowVersion, @Revision = 0, @PriceLevel = PriceApprovalLevel,
               @Net = CASE WHEN TotalAmount = 0 THEN 0 ELSE (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(ISNULL(TRY_CAST(NetAmount AS decimal(16,4)) * TRY_CAST(TotalAmountRon AS decimal(15,4)) / TotalAmount, NetAmount * TotalAmountRon / TotalAmount), @AmountDecimals, @RoundingMode) AS rnd) END
        FROM sales.SalesProforma WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    ELSE IF @DocumentType = 6
        SELECT @Status = [Status], @Current = RowVersion, @Revision = 0, @PriceLevel = PriceApprovalLevel, @Net = NetAmountRon
        FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    ELSE
        SELECT @Status = [Status], @Current = RowVersion, @Required = RequiredApprovalLevel, @Revision = Revision, @Net = NetAmountRon, @Hold = ApprovalHold,
               @PriceLevel = PriceApprovalLevel
        FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Documentul nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Documentul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @DocumentType IN (3, 6)
    BEGIN
        IF @Status <> 1 OR @PriceLevel IS NULL
           OR ISNULL((SELECT TOP (1) [Action] FROM sales.SalesApproval WHERE DocumentType = @DocumentType AND DocumentId = @Id ORDER BY Id DESC), 0) <> 1
            THROW 52201, N'Documentul nu așteaptă aprobarea.', 1;
        SET @Required = @PriceLevel;
    END
    ELSE IF NOT (@Status = 2 OR (@DocumentType = 2 AND @Status = 3 AND @Hold = 1))
        THROW 52201, N'Documentul nu așteaptă aprobarea.', 1;

    DECLARE @Requester int = (SELECT TOP (1) ActorId FROM sales.SalesApproval WHERE DocumentType = @DocumentType AND DocumentId = @Id AND [Action] = 1 ORDER BY Id DESC);
    IF @Requester = @UserId
        THROW 52116, N'Nu puteți aproba sau respinge propriul document.', 1;
    -- Exceptiile de pret (V2 3.9): aprobatorul are o regula de tip 1 de nivel cel putin egal cu cel cerut de pret; nivelul valorii se verifica atunci
    -- cand documentul nu are exceptii de pret sau cand valoarea cere un nivel mai mare decat pretul.
    IF @PriceLevel IS NOT NULL AND ISNULL(@PriceApproverLevel, 0) < @PriceLevel
        THROW 52227, N'Nivelul dumneavoastră de aprobare nu acoperă excepțiile de preț ale documentului.', 1;
    IF (@PriceLevel IS NULL OR ISNULL(@Required, 1) > @PriceLevel) AND (@ApproverLevel IS NULL OR @ApproverLevel < ISNULL(@Required, 1))
        THROW 52227, N'Nivelul dumneavoastră de aprobare nu acoperă valoarea documentului.', 1;

    INSERT INTO sales.SalesApproval (CompanyId, DocumentType, DocumentId, Revision, RequiredLevel, [Action], NetAmountRon, Comment, ActorId)
    VALUES (@CompanyId, @DocumentType, @Id, @Revision, ISNULL(@Required, 1), CASE WHEN @Approve = 1 THEN 2 ELSE 3 END, @Net, NULLIF(LTRIM(RTRIM(@Comment)), N''), @UserId);

    IF @DocumentType = 1
        UPDATE sales.SalesQuote
        SET [Status] = CASE WHEN @Approve = 1 THEN 5 ELSE 1 END,
            ApprovedAt = CASE WHEN @Approve = 1 THEN SYSUTCDATETIME() END, ApprovedBy = CASE WHEN @Approve = 1 THEN @UserId END,
            ApprovedNetAmountRon = CASE WHEN @Approve = 1 THEN MaxNetAmountRon ELSE ApprovedNetAmountRon END,
            RequiredApprovalLevel = CASE WHEN @Approve = 1 THEN RequiredApprovalLevel END,
            PriceApprovalLevel = CASE WHEN @Approve = 1 THEN NULL ELSE PriceApprovalLevel END,
            ApprovedManualPct = CASE WHEN @Approve = 0 OR @PriceLevel IS NULL THEN ApprovedManualPct ELSE ISNULL(PxManualPct, ApprovedManualPct) END,
            ApprovedTotalPct = CASE WHEN @Approve = 0 OR @PriceLevel IS NULL THEN ApprovedTotalPct ELSE ISNULL(PxTotalPct, ApprovedTotalPct) END,
            ApprovedMarginPct = CASE WHEN @Approve = 0 OR @PriceLevel IS NULL THEN ApprovedMarginPct ELSE ISNULL(PxMinMarginPct, ApprovedMarginPct) END,
            ApprovedBelowCost = CASE WHEN @Approve = 0 OR @PriceLevel IS NULL THEN ApprovedBelowCost WHEN PxBelowCost = 1 THEN 1 ELSE ApprovedBelowCost END,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    ELSE IF @DocumentType = 3
        UPDATE sales.SalesProforma
        SET PriceApprovalLevel = CASE WHEN @Approve = 1 THEN NULL ELSE PriceApprovalLevel END,
            ApprovedManualPct = CASE WHEN @Approve = 1 THEN ISNULL(PxManualPct, ApprovedManualPct) ELSE ApprovedManualPct END,
            ApprovedTotalPct = CASE WHEN @Approve = 1 THEN ISNULL(PxTotalPct, ApprovedTotalPct) ELSE ApprovedTotalPct END,
            ApprovedMarginPct = CASE WHEN @Approve = 1 THEN ISNULL(PxMinMarginPct, ApprovedMarginPct) ELSE ApprovedMarginPct END,
            ApprovedBelowCost = CASE WHEN @Approve = 1 AND PxBelowCost = 1 THEN 1 ELSE ApprovedBelowCost END,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    ELSE IF @DocumentType = 6
        UPDATE sales.SalesInvoice
        SET PriceApprovalLevel = CASE WHEN @Approve = 1 THEN NULL ELSE PriceApprovalLevel END,
            ApprovedManualPct = CASE WHEN @Approve = 1 THEN ISNULL(PxManualPct, ApprovedManualPct) ELSE ApprovedManualPct END,
            ApprovedTotalPct = CASE WHEN @Approve = 1 THEN ISNULL(PxTotalPct, ApprovedTotalPct) ELSE ApprovedTotalPct END,
            ApprovedMarginPct = CASE WHEN @Approve = 1 THEN ISNULL(PxMinMarginPct, ApprovedMarginPct) ELSE ApprovedMarginPct END,
            ApprovedBelowCost = CASE WHEN @Approve = 1 AND PxBelowCost = 1 THEN 1 ELSE ApprovedBelowCost END,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    ELSE IF @Approve = 1
        UPDATE sales.SalesOrder
        SET ApprovedAt = SYSUTCDATETIME(), ApprovedBy = @UserId, ApprovalHold = 0, PriceApprovalLevel = NULL,
            ApprovedManualPct = CASE WHEN @PriceLevel IS NULL THEN ApprovedManualPct ELSE ISNULL(PxManualPct, ApprovedManualPct) END,
            ApprovedTotalPct = CASE WHEN @PriceLevel IS NULL THEN ApprovedTotalPct ELSE ISNULL(PxTotalPct, ApprovedTotalPct) END,
            ApprovedMarginPct = CASE WHEN @PriceLevel IS NULL THEN ApprovedMarginPct ELSE ISNULL(PxMinMarginPct, ApprovedMarginPct) END,
            ApprovedBelowCost = CASE WHEN @PriceLevel IS NULL THEN ApprovedBelowCost WHEN PxBelowCost = 1 THEN 1 ELSE ApprovedBelowCost END,
            ApprovedNetAmountRon = CASE WHEN @Status = 3 THEN NetAmountRon ELSE ApprovedNetAmountRon END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    ELSE IF @Status = 2
        UPDATE sales.SalesOrder SET [Status] = 1, RequiredApprovalLevel = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    ELSE
        UPDATE sales.SalesOrder SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    COMMIT;

    IF @DocumentType = 1
        SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesQuote WHERE Id = @Id;
    ELSE IF @DocumentType = 3
        SELECT Id, Number, [Status], CAST(0 AS smallint) AS Revision, RowVersion FROM sales.SalesProforma WHERE Id = @Id;
    ELSE IF @DocumentType = 6
        SELECT Id, Number, [Status], CAST(0 AS smallint) AS Revision, RowVersion FROM sales.SalesInvoice WHERE Id = @Id;
    ELSE
        SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesOrder WHERE Id = @Id;
END;