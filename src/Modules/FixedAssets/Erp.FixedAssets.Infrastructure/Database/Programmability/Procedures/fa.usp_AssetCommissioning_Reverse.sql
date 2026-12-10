CREATE OR ALTER PROCEDURE fa.usp_AssetCommissioning_Reverse
    @CompanyId     int,
    @UserId        int,
    @Id            bigint,
    @RowVersion    binary(8),
    @ReversalDate  date,
    @Reason        nvarchar(500)
AS
BEGIN
    -- Stornarea PIF-ului (02.15 M2 3.7, M2-A5), in tranzactia aplicatiei (SP-03): permisa numai inainte de prima amortizare a vreunei fise (65108).
    -- Fisele revin in starea 1 „In curs de punere in functiune”, fara data PIF si fara luna de inceput; PIF-ul ramane in registru, stornat.
    -- Intoarce fisele si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Date date;
    SELECT @Status = Status, @Current = RowVersion, @Date = CommissioningDate
    FROM fa.AssetCommissioning WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'PIF-ul nu există în firma curentă.', 1;
    IF @Status <> 2
        THROW 65118, N'Se stornează numai un PIF validat.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'PIF-ul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;
    IF @ReversalDate < @Date
        THROW 65117, N'Data stornării nu poate fi înaintea datei PIF-ului.', 1;

    DECLARE @Assets TABLE (AssetId bigint NOT NULL PRIMARY KEY);
    INSERT INTO @Assets (AssetId) SELECT AssetId FROM fa.AssetCommissioningLine WHERE AssetCommissioningId = @Id;

    IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK) JOIN @Assets AS s ON s.AssetId = a.Id WHERE a.Status <> 2)
        THROW 65118, N'O fișă a PIF-ului nu mai este în funcțiune (conservată, ieșită sau stornată); PIF-ul nu se mai stornează.', 1;
    -- Amortizarea validata (neta: o luna stornata nu mai blocheaza; pasul M3.5).
    IF EXISTS (SELECT 1 FROM fa.AssetLedger AS g JOIN @Assets AS s ON s.AssetId = g.AssetId WHERE g.MovementType = 'DEPRECIATION'
               GROUP BY g.AssetId, g.BookCode, g.PeriodDate HAVING SUM(CAST(g.MonthsDelta AS int)) <> 0 OR SUM(g.DepreciationDelta) <> 0)
        THROW 65108, N'Fișele au deja amortizare calculată; PIF-ul nu se mai stornează.', 1;

    UPDATE fa.AssetCommissioning
    SET Status = 3, ReversalDate = @ReversalDate, ReversalReason = @Reason, ReversedAt = SYSUTCDATETIME(), ReversedBy = @UserId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    UPDATE a
    SET Status = 1, CommissioningDate = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN @Assets AS s ON s.AssetId = a.Id;

    UPDATE b
    SET DepreciationStart = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.AssetBook AS b
    JOIN @Assets AS s ON s.AssetId = b.AssetId;

    SELECT a.Id AS AssetId, a.InventoryNumber
    FROM fa.Asset AS a
    JOIN fa.AssetCommissioningLine AS l ON l.AssetId = a.Id AND l.AssetCommissioningId = @Id
    ORDER BY l.LineNumber;

    SELECT b.AssetId, b.BookCode, b.DepreciationStart
    FROM fa.AssetBook AS b
    JOIN @Assets AS s ON s.AssetId = b.AssetId
    ORDER BY b.AssetId, b.BookCode;

    SELECT RowVersion FROM fa.AssetCommissioning WHERE Id = @Id;
END;
