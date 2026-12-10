CREATE OR ALTER PROCEDURE fa.usp_AssetTransfer_Reverse
    @CompanyId     int,
    @UserId        int,
    @Id            bigint,
    @RowVersion    binary(8),
    @ReversalDate  date,
    @Reason        nvarchar(500)
AS
BEGIN
    -- Stornarea bonului de miscare (02.15 M4 2 regula 3), in tranzactia aplicatiei (SP-03): numai daca e ultima operatie pe fise (65490, fara loc,
    -- operatie de valoare sau amortizare validate dupa el). Randurile de loc scrise de bon se sterg, iar randurile inchise de el se redeschid; bonul
    -- ramane in registru, stornat. Intoarce fisele cu locul (vechi = cel al bonului, nou = cel redeschis), apoi RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Date date, @ValidatedAt datetime2(3);
    SELECT @Status = Status, @Current = RowVersion, @Date = DocumentDate, @ValidatedAt = ValidatedAt
    FROM fa.AssetTransfer WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Bonul de mișcare nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 65405, N'Se stornează numai un bon de mișcare validat.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Bonul de mișcare a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;
    IF @ReversalDate < @Date
        THROW 65406, N'Data stornării nu poate fi înaintea datei bonului.', 1;

    DECLARE @Assets fa.AssetIdList;
    INSERT INTO @Assets (Id) SELECT AssetId FROM fa.AssetTransferLine WHERE AssetTransferId = @Id;
    IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK) JOIN @Assets AS s ON s.Id = a.Id WHERE a.Status NOT IN (1, 2, 3, 4))
        THROW 65401, N'O fișă a bonului nu mai este activă (ieșită, compusă sau anulată); bonul nu se mai stornează.', 1;

    EXEC fa.usp_AssetOperation_Check @Assets = @Assets, @EffectiveDate = @Date, @DocumentType = 'FixedAssets.AssetTransfer', @DocumentId = @Id,
        @ValidatedAt = @ValidatedAt;

    DELETE FROM fa.AssetPlacement WHERE SourceDocumentType = 'FixedAssets.AssetTransfer' AND SourceDocumentId = @Id;

    UPDATE p
    SET ValidTo = NULL
    FROM fa.AssetPlacement AS p
    JOIN @Assets AS s ON s.Id = p.AssetId
    WHERE p.ValidTo = @Date
      AND p.ValidFrom = (SELECT MAX(x.ValidFrom) FROM fa.AssetPlacement AS x WHERE x.AssetId = p.AssetId);

    UPDATE fa.AssetTransfer
    SET Status = 8, ReversalDate = @ReversalDate, ReversalReason = @Reason, ReversedAt = SYSUTCDATETIME(), ReversedBy = @UserId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT l.AssetId, a.InventoryNumber, l.LocationId AS FromLocationId, l.ResponsibleEmployeeId AS FromResponsibleEmployeeId,
           l.CostCenterId AS FromCostCenterId, l.DepartmentId AS FromDepartmentId, l.FromLocationId AS LocationId,
           l.FromResponsibleEmployeeId AS ResponsibleEmployeeId, l.FromCostCenterId AS CostCenterId, l.FromDepartmentId AS DepartmentId
    FROM fa.AssetTransferLine AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    WHERE l.AssetTransferId = @Id
    ORDER BY l.LineNumber;

    SELECT RowVersion FROM fa.AssetTransfer WHERE Id = @Id;
END;
