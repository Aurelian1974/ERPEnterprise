CREATE OR ALTER PROCEDURE fa.usp_InUseIssue_Save
    @Id                  bigint = NULL,
    @CompanyId           int,
    @UserId              int,
    @TransactionTypeId   int,
    @DocumentDate        date,
    @SourceStockIssueId  bigint = NULL,
    @SourceNumber        nvarchar(30) = NULL,
    @PostsOffBalance     bit,
    @Notes               nvarchar(1000) = NULL,
    @RowVersion          binary(8) = NULL,
    @Lines               fa.InUseIssueLineList READONLY
AS
BEGIN
    -- Ciorna darii in folosinta (02.15 M6 3.1; pasul M6.1), in tranzactia aplicatiei (SP-03): antetul si liniile, inlocuite la fiecare salvare. Linia fara
    -- persoana si fara locatie e permisa in ciorna (lista „De dat in folosinta”); validarea o refuza (65751). Articolul e obiect de inventar (65753);
    -- persoana, locatia si centrul de cost sunt ale firmei (65756). 65015 inexistenta, 65016 versiunea, 65750 nu e ciorna. Intoarce Id si RowVersion.
    -- Cifrele (SP-29): documentul (Status) 1 ciorna; articolul (ItemType) 9 obiect de inventar.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM @Lines)
        THROW 65756, N'Darea în folosință are cel puțin o linie.', 1;
    -- Data darii pe rand (preluarea initiala, plan 5.1): cel mult data documentului.
    IF EXISTS (SELECT 1 FROM @Lines WHERE PlacedOn > @DocumentDate)
        THROW 65756, N'Data dării de pe un rând este după data documentului.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.TransactionType WHERE Id = @TransactionTypeId AND DocumentType = 'FixedAssets.InUseIssue'
                   AND (CompanyId IS NULL OR CompanyId = @CompanyId))
        THROW 65756, N'Tranzacția aleasă nu este o dare în folosință.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS l WHERE NOT EXISTS (SELECT 1 FROM core.Item AS i WHERE i.Id = l.ItemId AND i.ItemType = 9))
    BEGIN
        DECLARE @NotOb nvarchar(2048) = core.fn_ThrowMessage((SELECT TOP (1) CONCAT(N'Articolul ', ISNULL(i.Code, CAST(l.ItemId AS nvarchar(20))), N' nu este de tip obiect de inventar.')
                                        FROM @Lines AS l LEFT JOIN core.Item AS i ON i.Id = l.ItemId
                                        WHERE ISNULL(i.ItemType, 0) <> 9 ORDER BY l.LineNumber));
        THROW 65753, @NotOb, 1;
    END;
    IF EXISTS (SELECT 1 FROM @Lines AS l WHERE l.ItemVariantId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.Id = l.ItemVariantId AND v.ItemId = l.ItemId))
        THROW 65756, N'Varianta liniei nu este a articolului.', 1;
    IF EXISTS (SELECT 1 FROM @Lines WHERE Quantity <= 0 OR UnitValue < 0 OR Amount < 0)
        THROW 65756, N'Cantitatea e pozitivă, iar valoarea unitară și valoarea liniei sunt cel puțin zero.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS l WHERE l.EmployeeId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM core.Employee AS e WHERE e.Id = l.EmployeeId AND e.CompanyId = @CompanyId))
        OR EXISTS (SELECT 1 FROM @Lines AS l WHERE l.LocationId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM core.Location AS x WHERE x.Id = l.LocationId AND x.CompanyId = @CompanyId))
        OR EXISTS (SELECT 1 FROM @Lines AS l WHERE l.CostCenterId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d WHERE d.Id = l.CostCenterId AND d.CompanyId = @CompanyId AND d.DimensionType = 'COST_CENTER'))
        THROW 65756, N'Persoana, locația sau centrul de cost nu sunt ale firmei.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.InUseIssue (CompanyId, TransactionTypeId, DocumentDate, SourceStockIssueId, SourceNumber, PostsOffBalance, Status, Notes, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @DocumentDate, @SourceStockIssueId, @SourceNumber, @PostsOffBalance, 1, @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @Current binary(8), @Tx int;
        SELECT @Status = Status, @Current = RowVersion, @Tx = TransactionTypeId
        FROM fa.InUseIssue WITH (UPDLOCK, HOLDLOCK)
        WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 65015, N'Darea în folosință nu există în firma curentă.', 1;
        IF @Status <> 1
            THROW 65750, N'Darea în folosință nu mai este ciornă; nu se mai modifică.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 65016, N'Darea în folosință a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;
        IF @Tx <> @TransactionTypeId
            THROW 65756, N'Tranzacția darii în folosință nu se schimbă.', 1;

        UPDATE fa.InUseIssue
        SET DocumentDate = @DocumentDate, Notes = @Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
        DELETE FROM fa.InUseIssueLine WHERE InUseIssueId = @Id;
    END;

    INSERT INTO fa.InUseIssueLine (InUseIssueId, LineNumber, SourceLineId, ItemId, ItemVariantId, Quantity, UnitValue, Amount, EmployeeId, LocationId,
        CostCenterId, Notes, PlacedOn)
    SELECT @Id, l.LineNumber, l.SourceLineId, l.ItemId, l.ItemVariantId, l.Quantity, l.UnitValue, l.Amount, l.EmployeeId, l.LocationId, l.CostCenterId,
        l.Notes, l.PlacedOn
    FROM @Lines AS l;

    SELECT Id, RowVersion FROM fa.InUseIssue WHERE Id = @Id;
END;
