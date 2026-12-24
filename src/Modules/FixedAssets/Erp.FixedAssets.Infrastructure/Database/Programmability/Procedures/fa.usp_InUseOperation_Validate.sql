CREATE OR ALTER PROCEDURE fa.usp_InUseOperation_Validate
    @CompanyId  int,
    @UserId     int,
    @Id         bigint,
    @RowVersion binary(8),
    @Number     nvarchar(30),
    @Values     fa.InUseOperationValueList READONLY
AS
BEGIN
    -- Validarea unei miscari sau iesiri din folosinta (02.15 M6 2, 3.2, 3.3; pasul M6.3), in tranzactia aplicatiei (SP-03). Transferul cere primitorul
    -- (65751), angajat activ la data (65752); restituirea o locatie de depozitare a obiectelor folosite; casarea comisia (65770); lipsa tratamentul,
    -- iar cea imputata persoana si suma (65756). Cantitatea fiecarei linii nu depaseste cantitatea pozitiei, nici la data documentului, nici azi (65754).
    -- Valorile liniilor vin din C# (@Values, din soldul pozitiei). Transferul si restituirea creeaza pozitia noua (ParentRecordId = sursa, cu valoarea
    -- unitara, data darii si numarul individual ale sursei) cu miscarile TRANSFER_OUT/IN sau RETURN_OUT/IN; casarea si lipsa scad pozitia (WRITE_OFF).
    -- Intoarce liniile cu pozitiile si RowVersion.
    -- Cifrele (SP-29): documentul (Status) 1 ciorna, 3 validat, (Kind) 1 transfer, 2 restituire, 3 casare, 4 lipsa; tratamentul lipsei (Treatment) 1 imputata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Date date, @Kind tinyint;
    SELECT @Status = Status, @Current = RowVersion, @Date = DocumentDate, @Kind = Kind
    FROM fa.InUseOperation WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Documentul nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65750, N'Documentul nu mai este ciornă; a fost deja validat, stornat sau anulat.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Documentul a fost modificat între timp de alt utilizator; reîncărcați-l.', 1;

    DECLARE @DocType varchar(40) = CASE @Kind WHEN 1 THEN 'FixedAssets.InUseTransfer' WHEN 2 THEN 'FixedAssets.InUseReturn' ELSE 'FixedAssets.InUseWriteOff' END;
    DECLARE @Message nvarchar(2048);

    IF @Kind = 1
    BEGIN
        SELECT TOP (1) @Message = core.fn_ThrowMessage(CONCAT(N'Linia ', l.LineNumber, N' nu are persoana primitoare și nici locația.'))
        FROM fa.InUseOperationLine AS l WHERE l.OperationId = @Id AND l.ToEmployeeId IS NULL AND l.ToLocationId IS NULL ORDER BY l.LineNumber;
        IF @Message IS NOT NULL
            THROW 65751, @Message, 1;
        SELECT TOP (1) @Message = core.fn_ThrowMessage(CONCAT(e.LastName, N' ', e.FirstName, N' nu este angajat activ la ', CONVERT(nvarchar(10), @Date, 104), N'.'))
        FROM fa.InUseOperationLine AS l JOIN core.Employee AS e ON e.Id = l.ToEmployeeId
        WHERE l.OperationId = @Id AND (e.IsActive = 0 OR (e.LeaveDate IS NOT NULL AND e.LeaveDate < @Date) OR (e.HireDate IS NOT NULL AND e.HireDate > @Date))
        ORDER BY l.LineNumber;
        IF @Message IS NOT NULL
            THROW 65752, @Message, 1;
        IF EXISTS (SELECT 1 FROM fa.InUseOperationLine AS l JOIN fa.InUseRecord AS r ON r.Id = l.InUseRecordId
                   WHERE l.OperationId = @Id AND ISNULL(l.ToEmployeeId, 0) = ISNULL(r.EmployeeId, 0) AND ISNULL(l.ToLocationId, 0) = ISNULL(r.LocationId, 0)
                     AND (l.ToCostCenterId IS NULL OR l.ToCostCenterId = ISNULL(r.CostCenterId, 0)))
            THROW 65756, N'Primitorul unei linii este chiar deținătorul poziției.', 1;
    END;

    IF @Kind = 2 AND EXISTS (SELECT 1 FROM fa.InUseOperationLine AS l LEFT JOIN core.Location AS x ON x.Id = l.ToLocationId
                             WHERE l.OperationId = @Id AND (x.Id IS NULL OR x.IsInUseStorage = 0 OR l.ToEmployeeId IS NOT NULL))
        THROW 65756, N'Restituirea se face la o locație de depozitare a obiectelor de inventar folosite, fără persoană.', 1;

    IF @Kind = 3 AND NOT EXISTS (SELECT 1 FROM fa.InUseOperationMember WHERE OperationId = @Id)
        THROW 65770, N'Casarea cere comisia de casare.', 1;

    IF @Kind = 4 AND EXISTS (SELECT 1 FROM fa.InUseOperationLine WHERE OperationId = @Id
                             AND (Treatment IS NULL OR (Treatment = 1 AND ((ChargeEmployeeId IS NULL AND ChargePartnerId IS NULL) OR ISNULL(ChargeAmount, 0) <= 0))))
        THROW 65756, N'Fiecare linie a lipsei are tratamentul; lipsa imputată are angajatul sau terțul și suma imputată.', 1;

    -- Pozitiile blocate pe durata validarii; cantitatea la data documentului si cea curenta (miscarile ulterioare datei nu pot fi depasite).
    DECLARE @Balance TABLE (RecordId bigint PRIMARY KEY, AtDate decimal(19,6) NOT NULL, Total decimal(19,6) NOT NULL, ValueAtDate decimal(19,2) NOT NULL);
    INSERT INTO @Balance (RecordId, AtDate, Total, ValueAtDate)
    SELECT r.Id,
           ISNULL((SELECT SUM(m.QuantityDelta) FROM fa.InUseMovement AS m WHERE m.InUseRecordId = r.Id AND m.MovementDate <= @Date), 0),
           ISNULL((SELECT SUM(m.QuantityDelta) FROM fa.InUseMovement AS m WHERE m.InUseRecordId = r.Id), 0),
           ISNULL((SELECT SUM(m.ValueDelta) FROM fa.InUseMovement AS m WHERE m.InUseRecordId = r.Id AND m.MovementDate <= @Date), 0)
    FROM fa.InUseRecord AS r WITH (UPDLOCK, HOLDLOCK)
    WHERE r.CompanyId = @CompanyId AND r.Id IN (SELECT InUseRecordId FROM fa.InUseOperationLine WHERE OperationId = @Id);

    SELECT TOP (1) @Message = core.fn_ThrowMessage(CONCAT(N'Linia ', l.LineNumber, N' (', i.Name, ISNULL(N' ' + r.IndividualNumber, N''), N') cere ', FORMAT(l.Quantity, 'G29'),
        N', dar poziția are ', FORMAT(CASE WHEN b.AtDate < b.Total THEN b.AtDate ELSE b.Total END, 'G29'), N'.'))
    FROM fa.InUseOperationLine AS l
    JOIN fa.InUseRecord AS r ON r.Id = l.InUseRecordId
    JOIN core.Item AS i ON i.Id = r.ItemId
    LEFT JOIN @Balance AS b ON b.RecordId = l.InUseRecordId
    WHERE l.OperationId = @Id AND (b.RecordId IS NULL OR l.Quantity > b.AtDate OR l.Quantity > b.Total)
    ORDER BY l.LineNumber;
    IF @Message IS NOT NULL
        THROW 65754, @Message, 1;

    IF EXISTS (SELECT 1 FROM fa.InUseOperationLine AS l LEFT JOIN @Values AS v ON v.LineId = l.Id JOIN @Balance AS b ON b.RecordId = l.InUseRecordId
               WHERE l.OperationId = @Id AND (v.LineId IS NULL OR v.Value < 0 OR v.Value > b.ValueAtDate))
        OR EXISTS (SELECT 1 FROM @Values AS v WHERE NOT EXISTS (SELECT 1 FROM fa.InUseOperationLine AS l WHERE l.Id = v.LineId AND l.OperationId = @Id))
        THROW 65756, N'Valorile liniilor nu corespund pozițiilor documentului.', 1;

    UPDATE l SET Value = v.Value FROM fa.InUseOperationLine AS l JOIN @Values AS v ON v.LineId = l.Id WHERE l.OperationId = @Id;

    IF @Kind IN (1, 2)
    BEGIN
        DECLARE @Map TABLE (LineId bigint NOT NULL PRIMARY KEY, RecordId bigint NOT NULL);
        MERGE fa.InUseRecord AS target
        USING (SELECT l.Id AS LineId, r.ItemId, r.ItemVariantId, l.ToEmployeeId, l.ToLocationId, ISNULL(l.ToCostCenterId, r.CostCenterId) AS CostCenterId,
                      r.IssueId, r.IssueLineId, r.Id AS ParentRecordId, r.IndividualNumber, r.UnitValue, r.IssuedOn,
                      r.SerialNumber
               FROM fa.InUseOperationLine AS l JOIN fa.InUseRecord AS r ON r.Id = l.InUseRecordId
               WHERE l.OperationId = @Id) AS s
        ON 1 = 0
        WHEN NOT MATCHED THEN
            INSERT (CompanyId, ItemId, ItemVariantId, EmployeeId, LocationId, CostCenterId, IssueId, IssueLineId, ParentRecordId, IndividualNumber, UnitValue,
                IssuedOn, PlacedOn, CreatedBy, SerialNumber)
            VALUES (@CompanyId, s.ItemId, s.ItemVariantId, s.ToEmployeeId, s.ToLocationId, s.CostCenterId, s.IssueId, s.IssueLineId, s.ParentRecordId,
                s.IndividualNumber, s.UnitValue, s.IssuedOn, @Date, @UserId, s.SerialNumber)
        OUTPUT s.LineId, inserted.Id INTO @Map (LineId, RecordId);

        UPDATE l SET NewRecordId = m.RecordId FROM fa.InUseOperationLine AS l JOIN @Map AS m ON m.LineId = l.Id;

        INSERT INTO fa.InUseMovement (InUseRecordId, MovementDate, MovementType, DocumentType, DocumentId, QuantityDelta, ValueDelta, CreatedBy)
        SELECT x.RecordId, @Date, x.MovementType, @DocType, @Id, x.Quantity, x.Value, @UserId
        FROM fa.InUseOperationLine AS l
        CROSS APPLY (VALUES (l.InUseRecordId, CASE @Kind WHEN 1 THEN 'TRANSFER_OUT' ELSE 'RETURN_OUT' END, -l.Quantity, -l.Value),
                            (l.NewRecordId, CASE @Kind WHEN 1 THEN 'TRANSFER_IN' ELSE 'RETURN_IN' END, l.Quantity, l.Value))
            AS x (RecordId, MovementType, Quantity, Value)
        WHERE l.OperationId = @Id;
    END
    ELSE
    BEGIN
        INSERT INTO fa.InUseMovement (InUseRecordId, MovementDate, MovementType, DocumentType, DocumentId, QuantityDelta, ValueDelta, CreatedBy)
        SELECT l.InUseRecordId, @Date, 'WRITE_OFF', @DocType, @Id, -l.Quantity, -l.Value, @UserId
        FROM fa.InUseOperationLine AS l
        WHERE l.OperationId = @Id;
    END;

    UPDATE fa.InUseOperation
    SET Status = 3, Number = @Number, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    EXEC fa.usp_InUseOperation_Positions @CompanyId = @CompanyId, @Id = @Id;

    SELECT RowVersion FROM fa.InUseOperation WHERE Id = @Id;
END;
