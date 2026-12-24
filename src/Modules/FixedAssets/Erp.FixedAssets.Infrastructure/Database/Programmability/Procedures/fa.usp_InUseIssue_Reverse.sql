CREATE OR ALTER PROCEDURE fa.usp_InUseIssue_Reverse
    @CompanyId    int,
    @UserId       int,
    @Id           bigint,
    @ReversalDate date,
    @Reason       nvarchar(500)
AS
BEGIN
    -- Stornarea darii in folosinta validate (02.15 M6 4.4; pasul M6.2), apelata la stornarea bonului de consum, in tranzactia aplicatiei: refuzata daca o
    -- pozitie are alta miscare decat darea (transfer, restituire, casare; 65780) sau daca data stornarii e inaintea darii (65756). Fiecare pozitie primeste
    -- miscarea REVERSAL cu cantitatea si valoarea opuse, documentul trece in starea 8. Intoarce pozitiile cu valoarea stornata, apoi RowVersion.
    -- Cifrele (SP-29): darea (Status) 3 validata, 8 stornata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Date date;
    SELECT @Status = Status, @Date = DocumentDate FROM fa.InUseIssue WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Darea în folosință nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 65750, N'Se stornează numai darea în folosință validată.', 1;
    IF @ReversalDate < @Date
        THROW 65756, N'Stornarea nu poate fi înaintea dării în folosință.', 1;

    DECLARE @Moved nvarchar(2048) = core.fn_ThrowMessage((
        SELECT TOP (1) CONCAT(N'Obiectul ', i.Name, ISNULL(N' ' + r.IndividualNumber, N''), N' a fost mutat după dare (', m.MovementType,
                              N'); stornați întâi mișcarea lui.')
        FROM fa.InUseRecord AS r
        -- Documentele ulterioare stornate (efect net zero pe pozitie) nu mai blocheaza.
        JOIN (SELECT InUseRecordId, DocumentType, DocumentId, MIN(Id) AS FirstId, MIN(CASE WHEN MovementType <> 'REVERSAL' THEN MovementType END) AS MovementType
              FROM fa.InUseMovement
              GROUP BY InUseRecordId, DocumentType, DocumentId
              HAVING SUM(QuantityDelta) <> 0 OR SUM(ValueDelta) <> 0) AS m ON m.InUseRecordId = r.Id
        JOIN core.Item AS i ON i.Id = r.ItemId
        WHERE r.IssueId = @Id AND r.CompanyId = @CompanyId AND NOT (m.DocumentType = 'FixedAssets.InUseIssue' AND m.DocumentId = @Id)
        ORDER BY m.FirstId));
    IF @Moved IS NOT NULL
        THROW 65780, @Moved, 1;

    DECLARE @Positions TABLE (RecordId bigint NOT NULL PRIMARY KEY, Quantity decimal(19,6) NOT NULL, Value decimal(19,2) NOT NULL);
    INSERT INTO @Positions (RecordId, Quantity, Value)
    SELECT r.Id, SUM(m.QuantityDelta), SUM(m.ValueDelta)
    FROM fa.InUseRecord AS r
    JOIN fa.InUseMovement AS m ON m.InUseRecordId = r.Id
    WHERE r.IssueId = @Id AND r.CompanyId = @CompanyId
    GROUP BY r.Id
    HAVING SUM(m.QuantityDelta) <> 0 OR SUM(m.ValueDelta) <> 0;

    INSERT INTO fa.InUseMovement (InUseRecordId, MovementDate, MovementType, DocumentType, DocumentId, QuantityDelta, ValueDelta, CreatedBy)
    SELECT p.RecordId, @ReversalDate, 'REVERSAL', 'FixedAssets.InUseIssue', @Id, -p.Quantity, -p.Value, @UserId
    FROM @Positions AS p;

    UPDATE fa.InUseIssue
    SET Status = 8, ReversalDate = @ReversalDate, ReversalReason = @Reason, ReversedAt = SYSUTCDATETIME(), ReversedBy = @UserId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT r.Id AS RecordId, r.IssueLineId, r.ItemId, i.Code AS ItemCode, i.Name AS ItemName, r.EmployeeId, r.LocationId, r.CostCenterId, r.IndividualNumber,
           p.Quantity, p.Value
    FROM @Positions AS p
    JOIN fa.InUseRecord AS r ON r.Id = p.RecordId
    JOIN core.Item AS i ON i.Id = r.ItemId
    ORDER BY r.Id;

    SELECT RowVersion FROM fa.InUseIssue WHERE Id = @Id;
END;
