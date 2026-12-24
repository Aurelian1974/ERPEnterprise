CREATE OR ALTER PROCEDURE fa.usp_AssetConservation_Validate
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8),
    @Number      nvarchar(30)
AS
BEGIN
    -- Validarea conservarii (02.15 M4 3.3), in tranzactia aplicatiei (SP-03); fara nota contabila. Punerea (START): fisele trec in starea 3, iar
    -- regimurile din setari (ConservationSuspendsBook pentru BOOK si IFRS, ConservationSuspendsTax pentru TAX) sunt suspendate de la luna efectului.
    -- Repunerea (END): fisele revin in starea dinainte, regimurile se reiau de la luna efectului, iar lunile suspendate raman pe linie (durata se
    -- prelungeste cu ele: planul nou numara numai lunile amortizate). Planul il refac apoi C# (DepreciationPlanService). 65401 starea fisei,
    -- 65402 luna amortizata, 65405 nu e ciorna, 65460 conservare deschisa. Intoarce fisele (regimurile suspendate, lunile), apoi RowVersion.
    -- Cifrele (SP-29): documentul (Status) 1 ciorna, 3 validat; fisa (Asset.Status) 2 in functiune, 3 conservata, 4 amortizata complet;
    -- regimurile suspendate (SuspendedBooks, suma) 1 BOOK, 2 TAX, 4 IFRS, 0 niciunul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Kind varchar(5), @Month date, @Source bigint;
    SELECT @Status = Status, @Current = RowVersion, @Kind = ConservationKind, @Month = EffectiveMonth, @Source = SourceConservationId
    FROM fa.AssetConservation WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Conservarea nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65405, N'Conservarea nu mai este ciornă; a fost deja validată, stornată sau anulată.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Conservarea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

    DECLARE @Assets fa.AssetIdList;
    INSERT INTO @Assets (Id) SELECT AssetId FROM fa.AssetConservationLine WHERE AssetConservationId = @Id;

    IF @Kind = 'START'
    BEGIN
        DECLARE @Open nvarchar(30) = (
            SELECT TOP (1) a.InventoryNumber
            FROM @Assets AS s
            JOIN fa.Asset AS a ON a.Id = s.Id
            WHERE EXISTS (SELECT 1 FROM fa.AssetConservationLine AS l WITH (UPDLOCK, HOLDLOCK) WHERE l.AssetId = s.Id AND l.IsOpen = 1)
            ORDER BY a.InventoryNumber);
        IF @Open IS NOT NULL
        BEGIN
            DECLARE @OpenMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Fișa ', @Open, N' are deja o conservare deschisă.'));
            THROW 65460, @OpenMessage, 1;
        END;
        IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK) JOIN @Assets AS s ON s.Id = a.Id WHERE a.Status NOT IN (2, 4))
            THROW 65401, N'Se pun în conservare numai fișele în funcțiune sau amortizate complet.', 1;

        EXEC fa.usp_AssetOperation_Check @Assets = @Assets, @EffectiveDate = @Month;

        DECLARE @SuspendBook bit, @SuspendTax bit;
        SELECT @SuspendBook = ConservationSuspendsBook, @SuspendTax = ConservationSuspendsTax FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId;
        SET @SuspendBook = ISNULL(@SuspendBook, 0);
        SET @SuspendTax = ISNULL(@SuspendTax, 1);

        UPDATE l
        SET PriorAssetStatus = a.Status, SuspendedFrom = @Month, IsOpen = 1,
            SuspendedBooks = ISNULL((SELECT SUM(DISTINCT CASE b.BookCode WHEN 'BOOK' THEN 1 WHEN 'TAX' THEN 2 WHEN 'IFRS' THEN 4 END)
                                     FROM fa.AssetBook AS b
                                     WHERE b.AssetId = l.AssetId
                                       AND ((b.BookCode IN ('BOOK', 'IFRS') AND @SuspendBook = 1) OR (b.BookCode = 'TAX' AND @SuspendTax = 1))), 0)
        FROM fa.AssetConservationLine AS l
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        WHERE l.AssetConservationId = @Id;

        UPDATE b
        SET IsSuspended = 1, SuspendedFrom = @Month
        FROM fa.AssetBook AS b
        JOIN fa.AssetConservationLine AS l ON l.AssetId = b.AssetId AND l.AssetConservationId = @Id
        WHERE l.SuspendedBooks & CASE b.BookCode WHEN 'BOOK' THEN 1 WHEN 'TAX' THEN 2 WHEN 'IFRS' THEN 4 ELSE 0 END <> 0;

        UPDATE a
        SET Status = 3
        FROM fa.Asset AS a
        JOIN @Assets AS s ON s.Id = a.Id;
    END
    ELSE
    BEGIN
        IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK) JOIN @Assets AS s ON s.Id = a.Id WHERE a.Status <> 3)
            THROW 65401, N'Se repun în funcțiune numai fișele aflate în conservare.', 1;
        IF EXISTS (SELECT 1 FROM @Assets AS s
                   WHERE NOT EXISTS (SELECT 1 FROM fa.AssetConservationLine AS o WITH (UPDLOCK, HOLDLOCK)
                                     WHERE o.AssetConservationId = @Source AND o.AssetId = s.Id AND o.IsOpen = 1))
            THROW 65406, N'O fișă a repunerii nu mai este în conservare prin documentul sursă.', 1;

        EXEC fa.usp_AssetOperation_Check @Assets = @Assets, @EffectiveDate = @Month;

        UPDATE l
        SET PriorAssetStatus = o.PriorAssetStatus, SuspendedBooks = o.SuspendedBooks, SuspendedFrom = o.SuspendedFrom,
            SuspendedMonths = CASE WHEN o.SuspendedBooks = 0 THEN 0 ELSE DATEDIFF(MONTH, o.SuspendedFrom, @Month) END
        FROM fa.AssetConservationLine AS l
        JOIN fa.AssetConservationLine AS o ON o.AssetConservationId = @Source AND o.AssetId = l.AssetId
        WHERE l.AssetConservationId = @Id;

        UPDATE o
        SET IsOpen = 0
        FROM fa.AssetConservationLine AS o
        JOIN @Assets AS s ON s.Id = o.AssetId
        WHERE o.AssetConservationId = @Source;

        UPDATE b
        SET IsSuspended = 0, SuspendedFrom = NULL
        FROM fa.AssetBook AS b
        JOIN fa.AssetConservationLine AS l ON l.AssetId = b.AssetId AND l.AssetConservationId = @Id
        WHERE l.SuspendedBooks & CASE b.BookCode WHEN 'BOOK' THEN 1 WHEN 'TAX' THEN 2 WHEN 'IFRS' THEN 4 ELSE 0 END <> 0;

        UPDATE a
        SET Status = l.PriorAssetStatus
        FROM fa.Asset AS a
        JOIN fa.AssetConservationLine AS l ON l.AssetId = a.Id AND l.AssetConservationId = @Id;
    END;

    UPDATE fa.AssetConservation
    SET Number = @Number, Status = 3, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT l.AssetId, a.InventoryNumber, l.SuspendedBooks, l.SuspendedFrom, ISNULL(l.SuspendedMonths, 0) AS SuspendedMonths
    FROM fa.AssetConservationLine AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    WHERE l.AssetConservationId = @Id
    ORDER BY l.LineNumber;

    SELECT RowVersion FROM fa.AssetConservation WHERE Id = @Id;
END;
