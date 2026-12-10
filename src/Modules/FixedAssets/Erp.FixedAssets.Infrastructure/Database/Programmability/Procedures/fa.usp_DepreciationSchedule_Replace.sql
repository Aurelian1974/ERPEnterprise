CREATE OR ALTER PROCEDURE fa.usp_DepreciationSchedule_Replace
    @CompanyId           int,
    @UserId              int,
    @Books               fa.DepreciationPlanBookList READONLY,
    @Rows                fa.DepreciationScheduleRowList READONLY,
    @SourceDocumentType  varchar(40) = NULL,
    @SourceDocumentId    bigint = NULL
AS
BEGIN
    -- O versiune noua a planului pe regimurile date (02.15 M3 3.1, regula 4; SP-09), in tranzactia documentului care o produce (M3 5): lunile de la
    -- FromMonth inainte ale versiunii curente trec in istoric si se scriu randurile primite (calculate in C#). Un regim fara randuri ramane fara
    -- plan de la FromMonth (stornarea PIF-ului, metoda fara amortizare, regimul suspendat). Intoarce numarul de randuri scrise.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Locked TABLE (AssetBookId bigint NOT NULL PRIMARY KEY, NextVersion int NOT NULL);
    INSERT INTO @Locked (AssetBookId, NextVersion)
    SELECT b.Id, 1 + ISNULL((SELECT MAX(s.PlanVersion) FROM fa.DepreciationSchedule AS s WHERE s.AssetBookId = b.Id), 0)
    FROM fa.AssetBook AS b WITH (UPDLOCK, HOLDLOCK)
    JOIN fa.Asset AS a ON a.Id = b.AssetId
    JOIN @Books AS k ON k.AssetBookId = b.Id
    WHERE a.CompanyId = @CompanyId;

    IF (SELECT COUNT(*) FROM @Locked) <> (SELECT COUNT(*) FROM @Books)
        THROW 65257, N'Planul privește un regim care nu există în firma curentă.', 1;
    IF EXISTS (SELECT 1 FROM @Books WHERE DAY(FromMonth) <> 1)
        OR EXISTS (SELECT 1 FROM @Rows AS r LEFT JOIN @Books AS k ON k.AssetBookId = r.AssetBookId
                   WHERE k.AssetBookId IS NULL OR r.PeriodMonth < k.FromMonth OR DAY(r.PeriodMonth) <> 1)
        THROW 65257, N'Rândurile planului trebuie să fie pe luni, de la luna versiunii noi, pe regimurile date.', 1;

    UPDATE s
    SET IsCurrent = 0
    FROM fa.DepreciationSchedule AS s
    JOIN @Books AS k ON k.AssetBookId = s.AssetBookId
    WHERE s.IsCurrent = 1 AND s.PeriodMonth >= k.FromMonth;

    INSERT INTO fa.DepreciationSchedule (AssetBookId, PeriodMonth, MonthNo, PlanVersion, IsCurrent, OpeningNet, Amount, ClosingNet, MethodPhase,
        IsSuspended, Units, SourceDocumentType, SourceDocumentId, CreatedBy)
    SELECT r.AssetBookId, r.PeriodMonth, r.MonthNo, l.NextVersion, 1, r.OpeningNet, r.Amount, r.ClosingNet, r.MethodPhase, r.IsSuspended, r.Units,
           @SourceDocumentType, @SourceDocumentId, @UserId
    FROM @Rows AS r
    JOIN @Locked AS l ON l.AssetBookId = r.AssetBookId;

    SELECT @@ROWCOUNT AS RowsWritten;
END;
