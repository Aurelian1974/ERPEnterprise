CREATE OR ALTER PROCEDURE fa.usp_InUseOperation_Save
    @Id                   bigint = NULL,
    @CompanyId            int,
    @UserId               int,
    @TransactionTypeId    int,
    @DocumentDate         date,
    @Reason               nvarchar(500) = NULL,
    @Notes                nvarchar(1000) = NULL,
    @RecoveryWarehouseId  int = NULL,
    @RowVersion           binary(8) = NULL,
    @Lines                fa.InUseOperationLineList READONLY,
    @Members              fa.AssetDisposalMemberList READONLY,
    @Recoveries           fa.AssetDisposalRecoveryList READONLY
AS
BEGIN
    -- Ciorna unei miscari sau iesiri din folosinta (02.15 M6 3.2, 3.3; pasul M6.3), in tranzactia aplicatiei (SP-03): felul vine din tranzactie
    -- (InUse.Transfer 1, InUse.Return 2, InUse.WriteOff 3, InUse.Shortage 4). Liniile, comisia si materialele recuperate se inlocuiesc la fiecare
    -- salvare. Pozitiile sunt ale firmei si apar o singura data; primitorii, partenerii si centrele de cost sunt ale firmei; la restituire locatia e de
    -- depozitare a obiectelor folosite; comisia si recuperarile numai la casare; tratamentul numai la lipsa (65756). 65015 inexistenta, 65016
    -- versiunea, 65750 nu e ciorna. Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Behavior varchar(60), @DocType varchar(40);
    SELECT @Behavior = Behavior, @DocType = DocumentType
    FROM core.TransactionType
    WHERE Id = @TransactionTypeId AND (CompanyId IS NULL OR CompanyId = @CompanyId);
    DECLARE @Kind tinyint = CASE @Behavior WHEN 'InUse.Transfer' THEN 1 WHEN 'InUse.Return' THEN 2 WHEN 'InUse.WriteOff' THEN 3 WHEN 'InUse.Shortage' THEN 4 END;
    IF @Kind IS NULL OR @DocType NOT IN ('FixedAssets.InUseTransfer', 'FixedAssets.InUseReturn', 'FixedAssets.InUseWriteOff')
        THROW 65756, N'Tranzacția aleasă nu este un transfer, o restituire, o casare sau o lipsă de obiecte de inventar.', 1;

    IF NOT EXISTS (SELECT 1 FROM @Lines)
        THROW 65756, N'Documentul are cel puțin o linie.', 1;
    IF EXISTS (SELECT 1 FROM @Lines WHERE Quantity <= 0 OR ChargeAmount < 0)
        THROW 65756, N'Cantitatea e pozitivă, iar suma imputată nu poate fi negativă.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS l WHERE NOT EXISTS (SELECT 1 FROM fa.InUseRecord AS r WHERE r.Id = l.InUseRecordId AND r.CompanyId = @CompanyId))
        THROW 65756, N'O poziție a documentului nu există în firma curentă.', 1;
    IF EXISTS (SELECT 1 FROM @Lines GROUP BY InUseRecordId HAVING COUNT(*) > 1)
        THROW 65756, N'O poziție apare de două ori în document.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS l WHERE l.ToEmployeeId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM core.Employee AS e WHERE e.Id = l.ToEmployeeId AND e.CompanyId = @CompanyId))
        OR EXISTS (SELECT 1 FROM @Lines AS l WHERE l.ToLocationId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM core.Location AS x WHERE x.Id = l.ToLocationId AND x.CompanyId = @CompanyId))
        OR EXISTS (SELECT 1 FROM @Lines AS l WHERE l.ToCostCenterId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d WHERE d.Id = l.ToCostCenterId AND d.CompanyId = @CompanyId AND d.DimensionType = 'COST_CENTER'))
        OR EXISTS (SELECT 1 FROM @Lines AS l WHERE l.ChargeEmployeeId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM core.Employee AS e WHERE e.Id = l.ChargeEmployeeId AND e.CompanyId = @CompanyId))
        OR EXISTS (SELECT 1 FROM @Lines AS l WHERE l.ChargePartnerId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Partner AS p WHERE p.Id = l.ChargePartnerId))
        OR EXISTS (SELECT 1 FROM @Members AS m WHERE NOT EXISTS (SELECT 1 FROM core.Employee AS e WHERE e.Id = m.EmployeeId AND e.CompanyId = @CompanyId))
        THROW 65756, N'Persoana, locația, centrul de cost sau partenerul nu sunt ale firmei.', 1;
    IF @Kind IN (1, 2) AND EXISTS (SELECT 1 FROM @Lines WHERE Treatment IS NOT NULL OR ChargeEmployeeId IS NOT NULL OR ChargePartnerId IS NOT NULL OR ChargeAmount IS NOT NULL)
        THROW 65756, N'Transferul și restituirea nu au tratament de lipsă.', 1;
    IF @Kind IN (3, 4) AND EXISTS (SELECT 1 FROM @Lines WHERE ToEmployeeId IS NOT NULL OR ToLocationId IS NOT NULL)
        THROW 65756, N'Casarea și lipsa nu au primitor.', 1;
    -- Centrul de cost pe linia casarii sau lipsei: numai al venitului din imputare (7581) la lipsa imputata (plan 5.1, M6.3).
    IF @Kind IN (3, 4) AND EXISTS (SELECT 1 FROM @Lines WHERE ToCostCenterId IS NOT NULL AND (@Kind = 3 OR ISNULL(Treatment, 0) <> 1))
        THROW 65756, N'Centrul de cost se alege pe linie numai pentru venitul lipsei imputate.', 1;
    IF @Kind <> 4 AND EXISTS (SELECT 1 FROM @Lines WHERE Treatment IS NOT NULL)
        THROW 65756, N'Tratamentul (imputată, neimputabilă, asigurată) este numai al lipsei.', 1;
    IF @Kind <> 2 AND EXISTS (SELECT 1 FROM @Lines WHERE Condition IS NOT NULL)
        THROW 65756, N'Starea obiectului se completează numai la restituire.', 1;
    IF @Kind = 2 AND EXISTS (SELECT 1 FROM @Lines WHERE ToEmployeeId IS NOT NULL)
        THROW 65756, N'Obiectele restituite ajung la o locație de depozitare, fără persoană.', 1;
    IF @Kind = 2 AND EXISTS (SELECT 1 FROM @Lines AS l JOIN core.Location AS x ON x.Id = l.ToLocationId WHERE x.IsInUseStorage = 0)
        THROW 65756, N'Restituirea se face la o locație de depozitare a obiectelor de inventar folosite.', 1;
    IF EXISTS (SELECT 1 FROM @Lines WHERE Treatment IS NOT NULL AND Treatment <> 1
               AND (ChargeEmployeeId IS NOT NULL OR ChargePartnerId IS NOT NULL OR ChargeAmount IS NOT NULL))
        OR EXISTS (SELECT 1 FROM @Lines WHERE ChargeEmployeeId IS NOT NULL AND ChargePartnerId IS NOT NULL)
        THROW 65756, N'Persoana și suma imputată se completează numai la lipsa imputată, către un angajat sau un terț.', 1;
    IF @Kind <> 3 AND (EXISTS (SELECT 1 FROM @Members) OR EXISTS (SELECT 1 FROM @Recoveries) OR @RecoveryWarehouseId IS NOT NULL)
        THROW 65756, N'Comisia și materialele recuperate sunt numai ale casării.', 1;
    IF (SELECT COUNT(*) FROM @Members WHERE IsChairman = 1) > 1
        THROW 65756, N'Comisia are un singur președinte.', 1;
    IF EXISTS (SELECT 1 FROM @Recoveries WHERE Qty <= 0 OR UnitPrice < 0 OR Amount < 0)
        OR (EXISTS (SELECT 1 FROM @Recoveries) AND @RecoveryWarehouseId IS NULL)
        THROW 65756, N'Materialele recuperate au cantitatea pozitivă, prețul cel puțin zero și gestiunea în care intră.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.InUseOperation (CompanyId, TransactionTypeId, Kind, DocumentDate, Status, Reason, Notes, RecoveryWarehouseId, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @Kind, @DocumentDate, 1, @Reason, @Notes, @RecoveryWarehouseId, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @Current binary(8), @Tx int;
        SELECT @Status = Status, @Current = RowVersion, @Tx = TransactionTypeId
        FROM fa.InUseOperation WITH (UPDLOCK, HOLDLOCK)
        WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 65015, N'Documentul nu există în firma curentă.', 1;
        IF @Status <> 1
            THROW 65750, N'Documentul nu mai este ciornă; nu se mai modifică.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 65016, N'Documentul a fost modificat între timp de alt utilizator; reîncărcați-l.', 1;
        IF @Tx <> @TransactionTypeId
            THROW 65756, N'Tranzacția documentului nu se schimbă.', 1;

        UPDATE fa.InUseOperation
        SET DocumentDate = @DocumentDate, Reason = @Reason, Notes = @Notes, RecoveryWarehouseId = @RecoveryWarehouseId, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        WHERE Id = @Id;
        DELETE FROM fa.InUseOperationLine WHERE OperationId = @Id;
        DELETE FROM fa.InUseOperationMember WHERE OperationId = @Id;
        DELETE FROM fa.InUseOperationRecovery WHERE OperationId = @Id;
    END;

    INSERT INTO fa.InUseOperationLine (OperationId, LineNumber, InUseRecordId, Quantity, ToEmployeeId, ToLocationId, ToCostCenterId, Condition, Treatment,
        ChargeEmployeeId, ChargePartnerId, ChargeAmount, DueDate, DecisionRef, Notes)
    SELECT @Id, l.LineNumber, l.InUseRecordId, l.Quantity, l.ToEmployeeId, l.ToLocationId, l.ToCostCenterId, l.Condition, l.Treatment, l.ChargeEmployeeId,
        l.ChargePartnerId, l.ChargeAmount, l.DueDate, l.DecisionRef, l.Notes
    FROM @Lines AS l;

    INSERT INTO fa.InUseOperationMember (OperationId, EmployeeId, IsChairman, [Role])
    SELECT @Id, m.EmployeeId, m.IsChairman, m.[Role] FROM @Members AS m;

    INSERT INTO fa.InUseOperationRecovery (OperationId, LineNumber, ItemVariantId, Qty, UnitPrice, Amount)
    SELECT @Id, ROW_NUMBER() OVER (ORDER BY r.ItemVariantId), r.ItemVariantId, r.Qty, r.UnitPrice, r.Amount FROM @Recoveries AS r;

    SELECT Id, RowVersion FROM fa.InUseOperation WHERE Id = @Id;
END;
