CREATE OR ALTER PROCEDURE fa.usp_Construction_AddCost
    @CompanyId           int,
    @UserId              int,
    @ConstructionId      bigint,
    @TransactionTypeId   int,
    @CostKind            tinyint,
    @CostDate            date,
    @Amount              decimal(19,2),
    @Qty                 decimal(19,6) = NULL,
    @Description         nvarchar(300) = NULL,
    @PartnerId           int = NULL,
    @CostCenterId        int = NULL,
    @SourceDocumentType  varchar(40) = NULL,
    @SourceDocumentId    bigint = NULL,
    @SourceLineId        bigint = NULL,
    @SourceDocumentRef   nvarchar(100) = NULL,
    @IfrsOnly            bit = 0
AS
BEGIN
    -- Un cost al investitiei in curs (02.15 M2 3.5, pasii M2.5a-b): factura de furnizor (INC-FF) sau bonul de consum (INC-BC; legatura CIP_IN o scrie apelantul) ori manopera proprie ori dobanda capitalizabila
    -- (CostKind 4; @IfrsOnly = 1 doar in IFRS, in afara acumulatului BOOK). Investitia e
    -- activa sau decontata partial (65120); costul e pozitiv, manopera cere centrul de cost (65121). Intoarce costul, totalurile si versiunea investitiei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint;
    SELECT @Status = Status FROM fa.ConstructionInProgress WITH (UPDLOCK, HOLDLOCK) WHERE Id = @ConstructionId AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Investiția nu există în firma curentă.', 1;
    IF @Status NOT IN (1, 2)
        THROW 65120, N'Investiția decontată sau anulată nu mai primește costuri; costul ulterior se adaugă ca modernizare a fișei.', 1;
    IF @Amount IS NULL OR @Amount <= 0
        THROW 65121, N'Costul investiției este pozitiv.', 1;
    IF @CostKind = 3 AND @CostCenterId IS NULL
        THROW 65121, N'Manopera proprie cere centrul de cost (contul 722).', 1;
    IF @CostKind = 4 AND @IfrsOnly = 0 AND @CostCenterId IS NULL
        THROW 65121, N'Dobânda capitalizată în BOOK cere centrul de cost (contul 722).', 1;
    IF @IfrsOnly = 1 AND @CostKind <> 4
        THROW 65121, N'Doar dobânda se poate adăuga numai în regimul IFRS.', 1;
    -- Referintele sunt ale firmei curente (SP-25; R115).
    IF @CostCenterId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue
                                                 WHERE Id = @CostCenterId AND CompanyId = @CompanyId AND DimensionType = 'COST_CENTER')
        THROW 65121, N'Centrul de cost nu există în firmă.', 1;

    INSERT INTO fa.ConstructionCost (ConstructionId, TransactionTypeId, CostKind, CostDate, Amount, Qty, Description, PartnerId, CostCenterId, SourceDocumentType,
        SourceDocumentId, SourceLineId, SourceDocumentRef, IfrsOnly, CreatedBy)
    VALUES (@ConstructionId, @TransactionTypeId, @CostKind, @CostDate, @Amount, @Qty, @Description, @PartnerId, @CostCenterId, @SourceDocumentType,
        @SourceDocumentId, @SourceLineId, @SourceDocumentRef, @IfrsOnly, @UserId);
    DECLARE @CostId bigint = SCOPE_IDENTITY();

    EXEC fa.usp_Construction_Refresh @CompanyId = @CompanyId, @Id = @ConstructionId;
    UPDATE fa.ConstructionInProgress SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @ConstructionId;

    SELECT @CostId AS CostId, AccumulatedAmount, Budget, RowVersion FROM fa.ConstructionInProgress WHERE Id = @ConstructionId;
END;
