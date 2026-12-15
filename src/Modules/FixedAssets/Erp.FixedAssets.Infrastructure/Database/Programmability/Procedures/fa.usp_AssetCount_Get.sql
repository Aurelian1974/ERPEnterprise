CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Get
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Inventarul (02.15 M7 3.1; pasul M7.1; ecranul m7-01): antetul cu totalurile si avertismentul „evidenta s-a schimbat dupa instantaneu”
    -- (ChangedLines: diferentele intre liniile nescanate si instantaneul recalculat, numai in desfasurare), perimetrul, comisiile cu membrii si
    -- locatiile lor si progresul pe locatii. Pasul 5.1: decizia atasata (Id-ul si numele fisierului); valoarea componentelor (fise cu parinte, la
    -- data inventarului) intra in totaluri odata cu bunul principal (sesiunea 5, T4).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Components TABLE (LineId bigint NOT NULL PRIMARY KEY, BookValue decimal(19,2) NOT NULL);
    INSERT INTO @Components (LineId, BookValue)
    SELECT l.Id, SUM(k.BookValue)
    FROM fa.AssetCountLine AS l
    JOIN fa.AssetCount AS c ON c.Id = l.AssetCountId AND c.CompanyId = @CompanyId
    CROSS APPLY fa.tvf_AssetComponentsAt(l.AssetId, c.CountDate) AS k
    WHERE l.AssetCountId = @Id AND l.LineKind = 1
    GROUP BY l.Id;

    DECLARE @Changed int = 0;
    IF EXISTS (SELECT 1 FROM fa.AssetCount WHERE Id = @Id AND CompanyId = @CompanyId AND Status = 2)
        SELECT @Changed = COUNT(*)
        FROM fa.tvf_AssetCountSnapshot(@Id) AS s
        FULL JOIN (SELECT * FROM fa.AssetCountLine WHERE AssetCountId = @Id) AS l
            ON l.AssetId = s.AssetId OR l.InUseRecordId = s.InUseRecordId OR l.ThirdPartyAssetId = s.ThirdPartyAssetId
        WHERE (l.Id IS NULL)
           OR (l.ScannedAt IS NULL AND l.FoundQuantity IS NULL
               AND (s.LineKind IS NULL OR ISNULL(l.ExpectedLocationId, 0) <> ISNULL(s.ExpectedLocationId, 0)
                    OR ISNULL(l.ExpectedEmployeeId, 0) <> ISNULL(s.ExpectedEmployeeId, 0) OR l.ExpectedQuantity <> s.ExpectedQuantity
                    OR l.BookValue <> s.BookValue));

    SELECT c.Id, c.Number, c.TransactionTypeId, t.Code AS TransactionCode, c.CountDate, c.DueDate, c.IncludeAssets, c.IncludeInUse, c.IncludeThirdParty,
           c.DecisionReference, c.Status, c.Notes, c.StartedAt,
           (SELECT COUNT(*) FROM fa.AssetCountLine WHERE AssetCountId = c.Id) AS Lines,
           (SELECT COUNT(*) FROM fa.AssetCountLine WHERE AssetCountId = c.Id AND (ScannedAt IS NOT NULL OR FoundQuantity IS NOT NULL)) AS Checked,
           (SELECT ISNULL(SUM(BookValue), 0) FROM fa.AssetCountLine WHERE AssetCountId = c.Id AND LineKind IN (1, 2))
               + (SELECT ISNULL(SUM(BookValue), 0) FROM @Components) AS BookValue,
           @Changed AS ChangedLines, c.RowVersion, c.DecisionAttachmentId, da.FileName AS DecisionFileName
    FROM fa.AssetCount AS c
    JOIN core.TransactionType AS t ON t.Id = c.TransactionTypeId
    LEFT JOIN core.Attachment AS da ON da.Id = c.DecisionAttachmentId
    WHERE c.Id = @Id AND c.CompanyId = @CompanyId;

    SELECT l.Id, l.Code, l.Name
    FROM fa.AssetCountLocation AS x JOIN core.Location AS l ON l.Id = x.LocationId
    WHERE x.AssetCountId = @Id AND EXISTS (SELECT 1 FROM fa.AssetCount WHERE Id = @Id AND CompanyId = @CompanyId)
    ORDER BY l.Name;

    SELECT g.Id, g.Code, g.Name
    FROM fa.AssetCountGroup AS x JOIN fa.AssetGroup AS g ON g.Id = x.AssetGroupId
    WHERE x.AssetCountId = @Id AND g.CompanyId = @CompanyId
    ORDER BY g.Code;

    SELECT m.Id AS CommitteeId, m.CommitteeNo, m.Name, m.IsCentral
    FROM fa.AssetCountCommittee AS m
    WHERE m.AssetCountId = @Id AND EXISTS (SELECT 1 FROM fa.AssetCount WHERE Id = @Id AND CompanyId = @CompanyId)
    ORDER BY m.IsCentral DESC, m.CommitteeNo;

    SELECT c.CommitteeNo, x.EmployeeId, CONCAT(e.LastName, N' ', e.FirstName) AS EmployeeName, x.IsChair
    FROM fa.AssetCountCommitteeMember AS x
    JOIN fa.AssetCountCommittee AS c ON c.Id = x.CommitteeId
    JOIN core.Employee AS e ON e.Id = x.EmployeeId AND e.CompanyId = @CompanyId
    WHERE c.AssetCountId = @Id
    ORDER BY c.CommitteeNo, x.IsChair DESC, e.LastName, e.FirstName;

    SELECT c.CommitteeNo, x.LocationId, l.Name AS LocationName
    FROM fa.AssetCountCommitteeLocation AS x
    JOIN fa.AssetCountCommittee AS c ON c.Id = x.CommitteeId
    JOIN core.Location AS l ON l.Id = x.LocationId AND l.CompanyId = @CompanyId
    WHERE c.AssetCountId = @Id
    ORDER BY c.CommitteeNo, l.Name;

    SELECT l.ExpectedLocationId AS LocationId, loc.Name AS LocationName, COUNT(*) AS Lines,
           SUM(CASE WHEN l.ScannedAt IS NOT NULL OR l.FoundQuantity IS NOT NULL THEN 1 ELSE 0 END) AS Checked,
           SUM(CASE WHEN l.LineKind = 1 THEN 1 ELSE 0 END) AS Assets, SUM(CASE WHEN l.LineKind = 2 THEN 1 ELSE 0 END) AS InUseRecords,
           SUM(CASE WHEN l.LineKind = 3 THEN 1 ELSE 0 END) AS ThirdParty,
           SUM(CASE WHEN l.CheckMode = 2 THEN 1 ELSE 0 END) AS Documentary,
           SUM(CASE WHEN l.LineKind IN (1, 2) THEN l.BookValue + ISNULL(k.BookValue, 0) ELSE 0 END) AS BookValue,
           (SELECT f.FinishedAt FROM fa.AssetCountLocationFinish AS f WHERE f.AssetCountId = @Id AND f.LocationId = l.ExpectedLocationId) AS FinishedAt
    FROM fa.AssetCountLine AS l
    LEFT JOIN core.Location AS loc ON loc.Id = l.ExpectedLocationId
    LEFT JOIN @Components AS k ON k.LineId = l.Id
    WHERE l.AssetCountId = @Id AND EXISTS (SELECT 1 FROM fa.AssetCount WHERE Id = @Id AND CompanyId = @CompanyId)
    GROUP BY l.ExpectedLocationId, loc.Name
    ORDER BY CASE WHEN loc.Name IS NULL THEN 1 ELSE 0 END, loc.Name;
END;
