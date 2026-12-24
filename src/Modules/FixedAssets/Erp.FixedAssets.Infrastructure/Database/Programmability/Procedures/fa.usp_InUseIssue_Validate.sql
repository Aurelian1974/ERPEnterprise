CREATE OR ALTER PROCEDURE fa.usp_InUseIssue_Validate
    @CompanyId  int,
    @UserId     int,
    @Id         bigint,
    @RowVersion binary(8),
    @Number     nvarchar(30),
    @Records    fa.InUseRecordValueList READONLY
AS
BEGIN
    -- Validarea darii in folosinta (02.15 M6 2 regulile 1–4, 3.1; pasul M6.1), in tranzactia aplicatiei (SP-03): fiecare linie are persoana sau locatia
    -- (65751); persoana e angajat activ la data darii (65752); articolul e obiect de inventar (65753). Pozitiile vin calculate din C# (@Records): pe bucata
    -- (setarea InUseIndividualNumbers) cate una cu cantitatea 1 si numarul individual din seria OB a firmei (cantitatea liniei intreaga, 65755), altfel una
    -- pe linie; sumele lor sunt cantitatea si valoarea liniei (65756). Fiecare pozitie primeste miscarea ISSUE in jurnal. Intoarce pozitiile si RowVersion.
    -- Cifrele (SP-29): documentul (Status) 1 ciorna, 3 validat; articolul (ItemType) 9 obiect de inventar; seria (InventoryNumberSeries.Kind) 2 obiecte de inventar.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Date date;
    SELECT @Status = Status, @Current = RowVersion, @Date = DocumentDate
    FROM fa.InUseIssue WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Darea în folosință nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65750, N'Darea în folosință nu mai este ciornă; a fost deja validată, stornată sau anulată.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Darea în folosință a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

    DECLARE @Message nvarchar(2048);
    SELECT TOP (1) @Message = core.fn_ThrowMessage(CONCAT(N'Linia ', l.LineNumber, N' (', i.Name, N') nu are persoana primitoare și nici locația.'))
    FROM fa.InUseIssueLine AS l JOIN core.Item AS i ON i.Id = l.ItemId
    WHERE l.InUseIssueId = @Id AND l.EmployeeId IS NULL AND l.LocationId IS NULL
    ORDER BY l.LineNumber;
    IF @Message IS NOT NULL
        THROW 65751, @Message, 1;

    SELECT TOP (1) @Message = core.fn_ThrowMessage(CONCAT(e.LastName, N' ', e.FirstName, N' nu este angajat activ la ', CONVERT(nvarchar(10), @Date, 104), N'.'))
    FROM fa.InUseIssueLine AS l JOIN core.Employee AS e ON e.Id = l.EmployeeId
    WHERE l.InUseIssueId = @Id AND (e.IsActive = 0 OR (e.LeaveDate IS NOT NULL AND e.LeaveDate < @Date) OR (e.HireDate IS NOT NULL AND e.HireDate > @Date))
    ORDER BY l.LineNumber;
    IF @Message IS NOT NULL
        THROW 65752, @Message, 1;

    IF EXISTS (SELECT 1 FROM fa.InUseIssueLine AS l JOIN core.Item AS i ON i.Id = l.ItemId WHERE l.InUseIssueId = @Id AND i.ItemType <> 9)
        THROW 65753, N'Un articol al darii nu mai este de tip obiect de inventar.', 1;

    DECLARE @Individual bit = ISNULL((SELECT InUseIndividualNumbers FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId), 0);
    IF @Individual = 1 AND EXISTS (SELECT 1 FROM fa.InUseIssueLine WHERE InUseIssueId = @Id AND Quantity <> FLOOR(Quantity))
        THROW 65755, N'Cu evidența pe bucată, cantitatea fiecărei linii este un număr întreg.', 1;

    -- Pozitiile primite acopera exact liniile: cantitatea si valoarea pe linie, cu forma ceruta de setare.
    IF EXISTS (SELECT 1 FROM @Records AS r WHERE NOT EXISTS (SELECT 1 FROM fa.InUseIssueLine AS l WHERE l.Id = r.IssueLineId AND l.InUseIssueId = @Id))
        OR EXISTS (SELECT 1 FROM @Records WHERE Quantity <= 0 OR Value < 0 OR (@Individual = 1 AND Quantity <> 1))
        OR EXISTS (SELECT 1 FROM fa.InUseIssueLine AS l
                   OUTER APPLY (SELECT SUM(r.Quantity) AS Quantity, SUM(r.Value) AS Value, COUNT(*) AS Pieces FROM @Records AS r WHERE r.IssueLineId = l.Id) AS s
                   WHERE l.InUseIssueId = @Id
                     AND (s.Quantity IS NULL OR s.Quantity <> l.Quantity OR s.Value <> l.Amount OR (@Individual = 0 AND s.Pieces <> 1)))
        THROW 65756, N'Pozițiile darii nu acoperă exact cantitatea și valoarea liniilor.', 1;

    DECLARE @New TABLE (
        IssueLineId bigint NOT NULL,
        Seq smallint NOT NULL,
        Quantity decimal(19,6) NOT NULL,
        Value decimal(19,2) NOT NULL,
        Number nvarchar(30) NULL,
        RecordId bigint NULL,
        Rn bigint NOT NULL,
        PRIMARY KEY (IssueLineId, Seq));
    INSERT INTO @New (IssueLineId, Seq, Quantity, Value, Rn)
    SELECT r.IssueLineId, r.Seq, r.Quantity, r.Value, ROW_NUMBER() OVER (ORDER BY l.LineNumber, r.Seq)
    FROM @Records AS r JOIN fa.InUseIssueLine AS l ON l.Id = r.IssueLineId;

    IF @Individual = 1
    BEGIN
        -- Numerele individuale din seria implicita OB (fa.InventoryNumberSeries Kind 2), rezervate intr-un singur UPDATE (blocarea seriei).
        DECLARE @SeriesId int = (SELECT Id FROM fa.InventoryNumberSeries WHERE CompanyId = @CompanyId AND Kind = 2 AND IsDefault = 1 AND IsActive = 1);
        IF @SeriesId IS NULL
            THROW 65112, N'Firma nu are o serie activă de numere pentru obiectele de inventar.', 1;
        DECLARE @Count bigint = (SELECT COUNT(*) FROM @New);
        DECLARE @Reserved TABLE (FirstNumber bigint NOT NULL);
        UPDATE fa.InventoryNumberSeries
        SET NextNumber = NextNumber + @Count, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        OUTPUT deleted.NextNumber INTO @Reserved (FirstNumber)
        WHERE Id = @SeriesId;
        DECLARE @First bigint = (SELECT FirstNumber FROM @Reserved);
        UPDATE n
        SET Number = CONCAT(s.Prefix, N' ', CASE WHEN LEN(CAST(@First + n.Rn - 1 AS varchar(20))) >= s.Padding THEN CAST(@First + n.Rn - 1 AS varchar(20))
                                                 ELSE RIGHT(REPLICATE('0', s.Padding) + CAST(@First + n.Rn - 1 AS varchar(20)), s.Padding) END)
        FROM @New AS n
        CROSS JOIN fa.InventoryNumberSeries AS s
        WHERE s.Id = @SeriesId;
        IF EXISTS (SELECT 1 FROM @New AS n JOIN fa.InUseRecord AS x ON x.CompanyId = @CompanyId AND x.IndividualNumberKey = UPPER(n.Number))
            THROW 65756, N'Un număr individual alocat există deja; verificați seria obiectelor de inventar.', 1;
    END;

    DECLARE @Map TABLE (RecordId bigint NOT NULL, IssueLineId bigint NOT NULL, Seq smallint NOT NULL);
    MERGE fa.InUseRecord AS target
    USING (SELECT n.IssueLineId, n.Seq, n.Number, l.ItemId, l.ItemVariantId, l.EmployeeId, l.LocationId, l.CostCenterId, l.UnitValue,
                  ISNULL(l.PlacedOn, @Date) AS PlacedOn
           FROM @New AS n JOIN fa.InUseIssueLine AS l ON l.Id = n.IssueLineId) AS s
    ON 1 = 0
    WHEN NOT MATCHED THEN
        INSERT (CompanyId, ItemId, ItemVariantId, EmployeeId, LocationId, CostCenterId, IssueId, IssueLineId, IndividualNumber, UnitValue, IssuedOn,
            PlacedOn, CreatedBy)
        VALUES (@CompanyId, s.ItemId, s.ItemVariantId, s.EmployeeId, s.LocationId, s.CostCenterId, @Id, s.IssueLineId, s.Number, s.UnitValue, @Date,
            s.PlacedOn, @UserId)
    OUTPUT inserted.Id, s.IssueLineId, s.Seq INTO @Map (RecordId, IssueLineId, Seq);

    UPDATE n SET RecordId = m.RecordId FROM @New AS n JOIN @Map AS m ON m.IssueLineId = n.IssueLineId AND m.Seq = n.Seq;

    INSERT INTO fa.InUseMovement (InUseRecordId, MovementDate, MovementType, DocumentType, DocumentId, QuantityDelta, ValueDelta, CreatedBy)
    SELECT n.RecordId, @Date, 'ISSUE', 'FixedAssets.InUseIssue', @Id, n.Quantity, n.Value, @UserId
    FROM @New AS n;

    UPDATE fa.InUseIssue
    SET Status = 3, Number = @Number, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT n.RecordId, n.IssueLineId, l.ItemId, i.Code AS ItemCode, i.Name AS ItemName, l.EmployeeId, l.LocationId, l.CostCenterId, n.Number AS IndividualNumber,
           n.Quantity, n.Value
    FROM @New AS n
    JOIN fa.InUseIssueLine AS l ON l.Id = n.IssueLineId
    JOIN core.Item AS i ON i.Id = l.ItemId
    ORDER BY n.Rn;

    SELECT RowVersion FROM fa.InUseIssue WHERE Id = @Id;
END;
