CREATE OR ALTER PROCEDURE fa.usp_AssetTransfer_Validate
    @CompanyId        int,
    @UserId           int,
    @Id               bigint,
    @RowVersion       binary(8),
    @Number           nvarchar(30),
    @RequiresReceipt  bit
AS
BEGIN
    -- Validarea bonului de miscare (02.15 M4 3.1, 2 regula 4), in tranzactia aplicatiei (SP-03): fixeaza locul vechi pe linii, inchide randul curent
    -- din fa.AssetPlacement la data bonului si deschide locul nou de la aceeasi data (amortizarea lunii ia centrul de cost de la sfarsitul lunii).
    -- Fara nota contabila. 65401 starea fisei, 65402 luna amortizata, 65404 loc identic, 65405 nu e ciorna, 65406 data inaintea locului curent.
    -- Intoarce fisele cu locul vechi si nou, apoi RowVersion.
    -- Cifrele (SP-29): documentul (Status) 1 ciorna, 3 validat; fisa (Asset.Status) 1 asteapta punerea in functiune, 2 in functiune, 3 conservata, 4 amortizata complet.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Date date;
    SELECT @Status = Status, @Current = RowVersion, @Date = DocumentDate
    FROM fa.AssetTransfer WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Bonul de mișcare nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65405, N'Bonul de mișcare nu mai este ciornă; a fost deja validat, stornat sau anulat.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Bonul de mișcare a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

    DECLARE @Assets fa.AssetIdList;
    INSERT INTO @Assets (Id) SELECT AssetId FROM fa.AssetTransferLine WHERE AssetTransferId = @Id;

    -- Fisele se blocheaza: doua bonuri pe aceeasi fisa nu se valideaza in acelasi timp.
    IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK) JOIN @Assets AS s ON s.Id = a.Id WHERE a.Status NOT IN (1, 2, 3, 4))
        THROW 65401, N'O fișă a bonului nu mai poate fi mutată (ieșită, compusă sau anulată).', 1;

    EXEC fa.usp_AssetOperation_Check @Assets = @Assets, @EffectiveDate = @Date;

    UPDATE l
    SET FromLocationId = p.LocationId, FromResponsibleEmployeeId = p.ResponsibleEmployeeId, FromCostCenterId = p.CostCenterId,
        FromDepartmentId = p.DepartmentId, FromCustodyId = p.CustodyId
    FROM fa.AssetTransferLine AS l
    LEFT JOIN fa.AssetPlacement AS p ON p.AssetId = l.AssetId AND p.ValidTo IS NULL
    WHERE l.AssetTransferId = @Id;

    DECLARE @Early nvarchar(30) = (
        SELECT TOP (1) a.InventoryNumber
        FROM fa.AssetTransferLine AS l
        JOIN fa.AssetPlacement AS p ON p.AssetId = l.AssetId AND p.ValidTo IS NULL
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        WHERE l.AssetTransferId = @Id AND p.ValidFrom >= @Date
        ORDER BY a.InventoryNumber);
    IF @Early IS NOT NULL
    BEGIN
        DECLARE @EarlyMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Locul curent al fișei ', @Early, N' începe la data bonului sau după ea; bonul trebuie să fie ulterior.'));
        THROW 65406, @EarlyMessage, 1;
    END;

    DECLARE @Same nvarchar(30) = (
        SELECT TOP (1) a.InventoryNumber
        FROM fa.AssetTransferLine AS l
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        WHERE l.AssetTransferId = @Id
          AND EXISTS (SELECT l.LocationId, l.ResponsibleEmployeeId, l.CostCenterId, l.DepartmentId, l.CustodyId
                      INTERSECT SELECT l.FromLocationId, l.FromResponsibleEmployeeId, l.FromCostCenterId, l.FromDepartmentId, l.FromCustodyId)
        ORDER BY a.InventoryNumber);
    IF @Same IS NOT NULL
    BEGIN
        DECLARE @SameMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Locul nou al fișei ', @Same, N' este identic cu cel actual pe toate câmpurile.'));
        THROW 65404, @SameMessage, 1;
    END;

    UPDATE p
    SET ValidTo = @Date
    FROM fa.AssetPlacement AS p
    JOIN @Assets AS s ON s.Id = p.AssetId
    WHERE p.ValidTo IS NULL;

    INSERT INTO fa.AssetPlacement (AssetId, ValidFrom, LocationId, ResponsibleEmployeeId, CostCenterId, DepartmentId, CustodyId, SourceDocumentType,
        SourceDocumentId, CreatedBy)
    SELECT l.AssetId, @Date, l.LocationId, l.ResponsibleEmployeeId, l.CostCenterId, l.DepartmentId, l.CustodyId, 'FixedAssets.AssetTransfer', @Id, @UserId
    FROM fa.AssetTransferLine AS l
    WHERE l.AssetTransferId = @Id;

    UPDATE fa.AssetTransfer
    SET Number = @Number, Status = 3, RequiresReceipt = @RequiresReceipt, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT l.AssetId, a.InventoryNumber, l.FromLocationId, l.FromResponsibleEmployeeId, l.FromCostCenterId, l.FromDepartmentId, l.LocationId,
           l.ResponsibleEmployeeId, l.CostCenterId, l.DepartmentId
    FROM fa.AssetTransferLine AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    WHERE l.AssetTransferId = @Id
    ORDER BY l.LineNumber;

    SELECT RowVersion FROM fa.AssetTransfer WHERE Id = @Id;
END;
