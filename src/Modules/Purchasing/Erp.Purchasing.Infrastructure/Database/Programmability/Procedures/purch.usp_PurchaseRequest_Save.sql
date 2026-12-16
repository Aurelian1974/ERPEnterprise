CREATE OR ALTER PROCEDURE purch.usp_PurchaseRequest_Save
    @Id                bigint = NULL,
    @CompanyId         int,
    @TransactionTypeId int,
    @RequesterUserId   int,
    @DocDate           date,
    @CostCenterId      int = NULL,
    @ProjectId         int = NULL,
    @WarehouseId       int = NULL,
    @NeededBy          date,
    @Priority          tinyint,
    @Justification     nvarchar(1000) = NULL,
    @EstimatedValueRon decimal(19,4),
    @Lines             nvarchar(max),
    @RowVersion        binary(8) = NULL,
    @UserId            int
AS
BEGIN
    -- Ciorna referatului de necesitate (02.04 A2 3.1): antetul si liniile rescrise. Doar ciorna se modifica (53102); versiune diferita: 53014;
    -- centru de cost sau proiect al altei firme: 53015.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Referintele sunt ale firmei curente (SP-25; R115).
    IF EXISTS (SELECT 1 FROM (VALUES (@CostCenterId, 'COST_CENTER'), (@ProjectId, 'PROJECT')) AS x (Id, DimensionType)
               WHERE x.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d
                   WHERE d.Id = x.Id AND d.CompanyId = @CompanyId AND d.DimensionType = x.DimensionType))
       OR EXISTS (SELECT 1 FROM OPENJSON(@Lines) WITH (CostCenterId int, ProjectId int) AS l
                  CROSS APPLY (VALUES (l.CostCenterId, 'COST_CENTER'), (l.ProjectId, 'PROJECT')) AS x (Id, DimensionType)
                  WHERE x.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d
                      WHERE d.Id = x.Id AND d.CompanyId = @CompanyId AND d.DimensionType = x.DimensionType))
        THROW 53015, N'Un centru de cost sau un proiect al referatului nu există în firmă.', 1;

    BEGIN TRANSACTION;
    IF @Id IS NULL
    BEGIN
        INSERT INTO purch.PurchaseRequest (CompanyId, DocDate, TransactionTypeId, RequesterUserId, CostCenterId, ProjectId, WarehouseId, NeededBy, [Priority], Justification,
            EstimatedValueRon, CreatedBy)
        VALUES (@CompanyId, @DocDate, @TransactionTypeId, @RequesterUserId, @CostCenterId, @ProjectId, @WarehouseId, @NeededBy, @Priority, @Justification,
            @EstimatedValueRon, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint = (SELECT [Status] FROM purch.PurchaseRequest WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
        IF @Status IS NULL
            THROW 53017, N'Referatul nu există.', 1;
        IF @Status <> 1
            THROW 53102, N'Referatul se modifică doar în ciornă.', 1;
        UPDATE purch.PurchaseRequest
        SET RequesterUserId = @RequesterUserId, CostCenterId = @CostCenterId, ProjectId = @ProjectId, WarehouseId = @WarehouseId, NeededBy = @NeededBy,
            [Priority] = @Priority, Justification = @Justification, EstimatedValueRon = @EstimatedValueRon, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND CompanyId = @CompanyId AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
            THROW 53014, N'Referatul a fost modificat de alt utilizator; reîncărcați datele.', 1;
        DELETE FROM purch.PurchaseRequestLine WHERE RequestId = @Id;
    END;

    INSERT INTO purch.PurchaseRequestLine (RequestId, LineNumber, ItemVariantId, Description, ItemKind, UomId, UomFactor, Qty, EstimatedUnitPrice, EstimatedPriceSource,
        SuggestedPartnerId, NeededBy, WarehouseId, CostCenterId, ProjectId, Notes)
    SELECT @Id, LineNumber, ItemVariantId, NULLIF(LTRIM(RTRIM(Description)), N''), ItemKind, UomId, UomFactor, Qty, EstimatedUnitPrice, EstimatedPriceSource,
           SuggestedPartnerId, NeededBy, WarehouseId, CostCenterId, ProjectId, NULLIF(LTRIM(RTRIM(Notes)), N'')
    FROM OPENJSON(@Lines) WITH (LineNumber smallint, ItemVariantId int, Description nvarchar(300), ItemKind tinyint, UomId int, UomFactor decimal(19,6), Qty decimal(19,6),
        EstimatedUnitPrice decimal(19,6), EstimatedPriceSource tinyint, SuggestedPartnerId int, NeededBy date, WarehouseId int, CostCenterId int, ProjectId int,
        Notes nvarchar(500));
    COMMIT;

    SELECT Id, RowVersion FROM purch.PurchaseRequest WHERE Id = @Id AND CompanyId = @CompanyId;
END;
