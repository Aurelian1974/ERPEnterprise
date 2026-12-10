CREATE OR ALTER PROCEDURE fa.usp_AssetConservation_Reverse
    @CompanyId     int,
    @UserId        int,
    @Id            bigint,
    @RowVersion    binary(8),
    @ReversalDate  date,
    @Reason        nvarchar(500)
AS
BEGIN
    -- Stornarea conservarii (02.15 M4 2 regula 3), in tranzactia aplicatiei (SP-03), numai daca e ultima operatie pe fise (65490; o repunere
    -- validata din punere o blocheaza). Punerea: fisele revin in starea dinainte si regimurile se reiau. Repunerea: fisele revin in conservare, cu
    -- regimurile suspendate de la luna punerii. Planul il refac apoi C#. Intoarce fisele, apoi RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Date date, @ValidatedAt datetime2(3), @Kind varchar(5), @Month date, @Source bigint;
    SELECT @Status = Status, @Current = RowVersion, @Date = DocumentDate, @ValidatedAt = ValidatedAt, @Kind = ConservationKind, @Month = EffectiveMonth,
           @Source = SourceConservationId
    FROM fa.AssetConservation WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Conservarea nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 65405, N'Se stornează numai o conservare validată.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Conservarea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;
    IF @ReversalDate < @Date
        THROW 65406, N'Data stornării nu poate fi înaintea datei documentului.', 1;

    DECLARE @Assets fa.AssetIdList;
    INSERT INTO @Assets (Id) SELECT AssetId FROM fa.AssetConservationLine WHERE AssetConservationId = @Id;

    EXEC fa.usp_AssetOperation_Check @Assets = @Assets, @EffectiveDate = @Month, @DocumentType = 'FixedAssets.AssetConservation', @DocumentId = @Id,
        @ValidatedAt = @ValidatedAt;

    IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK) JOIN @Assets AS s ON s.Id = a.Id WHERE a.Status <> CASE @Kind WHEN 'START' THEN 3 ELSE a.Status END)
        THROW 65401, N'O fișă a conservării nu mai este în conservare; documentul nu se mai stornează.', 1;

    IF @Kind = 'START'
    BEGIN
        IF EXISTS (SELECT 1 FROM fa.AssetConservationLine WHERE AssetConservationId = @Id AND IsOpen = 0)
            THROW 65490, N'O fișă a fost repusă în funcțiune; stornați întâi repunerea.', 1;

        UPDATE b
        SET IsSuspended = 0, SuspendedFrom = NULL
        FROM fa.AssetBook AS b
        JOIN fa.AssetConservationLine AS l ON l.AssetId = b.AssetId AND l.AssetConservationId = @Id
        WHERE l.SuspendedBooks & CASE b.BookCode WHEN 'BOOK' THEN 1 WHEN 'TAX' THEN 2 WHEN 'IFRS' THEN 4 ELSE 0 END <> 0;

        UPDATE a
        SET Status = l.PriorAssetStatus
        FROM fa.Asset AS a
        JOIN fa.AssetConservationLine AS l ON l.AssetId = a.Id AND l.AssetConservationId = @Id;

        UPDATE fa.AssetConservationLine SET IsOpen = 0 WHERE AssetConservationId = @Id;
    END
    ELSE
    BEGIN
        UPDATE o
        SET IsOpen = 1
        FROM fa.AssetConservationLine AS o
        JOIN @Assets AS s ON s.Id = o.AssetId
        WHERE o.AssetConservationId = @Source;

        UPDATE b
        SET IsSuspended = 1, SuspendedFrom = l.SuspendedFrom
        FROM fa.AssetBook AS b
        JOIN fa.AssetConservationLine AS l ON l.AssetId = b.AssetId AND l.AssetConservationId = @Id
        WHERE l.SuspendedBooks & CASE b.BookCode WHEN 'BOOK' THEN 1 WHEN 'TAX' THEN 2 WHEN 'IFRS' THEN 4 ELSE 0 END <> 0;

        UPDATE a
        SET Status = 3
        FROM fa.Asset AS a
        JOIN @Assets AS s ON s.Id = a.Id;
    END;

    UPDATE fa.AssetConservation
    SET Status = 8, ReversalDate = @ReversalDate, ReversalReason = @Reason, ReversedAt = SYSUTCDATETIME(), ReversedBy = @UserId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT l.AssetId, a.InventoryNumber, l.SuspendedBooks, l.SuspendedFrom, ISNULL(l.SuspendedMonths, 0) AS SuspendedMonths
    FROM fa.AssetConservationLine AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    WHERE l.AssetConservationId = @Id
    ORDER BY l.LineNumber;

    SELECT RowVersion FROM fa.AssetConservation WHERE Id = @Id;
END;
