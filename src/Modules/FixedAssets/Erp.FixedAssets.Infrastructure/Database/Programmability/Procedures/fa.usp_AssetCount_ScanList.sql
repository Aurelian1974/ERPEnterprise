CREATE OR ALTER PROCEDURE fa.usp_AssetCount_ScanList
    @CompanyId     int,
    @AssetCountId  bigint,
    @UserId        int,
    @LocationId    int
AS
BEGIN
    -- Lista locatiei pe telefon (02.15 M7 3.2; pasul M7.2), descarcata si pentru lucrul offline: antetul (inventarul, locatia, comisia), liniile
    -- asteptate in locatie sau gasite in ea, si scanarile extra / fara eticheta facute in locatie. 65852 inventarul nu e in desfasurare;
    -- 65853 locatia nu e a comisiei utilizatorului. Pasul M7.7a: seria mijlocului fix (cautarea bunului cu eticheta deteriorata) si marcajul
    -- „eticheta de reinnoit”.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Number nvarchar(30), @CountDate date;
    SELECT @Status = Status, @Number = Number, @CountDate = CountDate FROM fa.AssetCount WHERE Id = @AssetCountId AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există.', 1;
    IF @Status <> 2
        THROW 65852, N'Inventarul nu este în desfășurare: scanările nu se mai primesc.', 1;

    DECLARE @EmployeeId int = (SELECT EmployeeId FROM core.[User] WHERE Id = @UserId);
    DECLARE @CommitteeNo smallint, @CommitteeName nvarchar(100);
    SELECT @CommitteeNo = CommitteeNo, @CommitteeName = CommitteeName
    FROM fa.tvf_AssetCountUserLocations(@AssetCountId, @EmployeeId) WHERE LocationId = @LocationId;
    IF @CommitteeNo IS NULL
        THROW 65853, N'Locația nu este repartizată comisiei dumneavoastră la acest inventar.', 1;

    SELECT @AssetCountId AS AssetCountId, @Number AS Number, @CountDate AS CountDate, loc.Id AS LocationId, loc.Code AS LocationCode,
           loc.Name AS LocationName, @CommitteeNo AS CommitteeNo, @CommitteeName AS CommitteeName
    FROM core.Location AS loc WHERE loc.Id = @LocationId AND loc.CompanyId = @CompanyId;

    SELECT l.Id, l.LineKind, l.LabelCode, l.Name, l.ExpectedLocationId, el.Name AS ExpectedLocationName, l.ExpectedQuantity, l.CheckMode, l.IsConserved,
           l.FoundQuantity, l.FoundLocationId, l.Condition, l.ScannedAt, COALESCE(a.SerialNumber, r.SerialNumber) AS SerialNumber, l.LabelRenewal
    FROM fa.AssetCountLine AS l
    LEFT JOIN core.Location AS el ON el.Id = l.ExpectedLocationId
    LEFT JOIN fa.Asset AS a ON a.Id = l.AssetId
    LEFT JOIN fa.InUseRecord AS r ON r.Id = l.InUseRecordId
    WHERE l.AssetCountId = @AssetCountId AND (l.ExpectedLocationId = @LocationId OR l.FoundLocationId = @LocationId)
    ORDER BY CASE WHEN l.ExpectedLocationId = @LocationId THEN 0 ELSE 1 END, l.LineKind, l.LabelCodeKey;

    SELECT s.ScanId, s.ResultKind, s.Code, s.Description, s.Quantity, s.Condition, s.ScannedAt, s.PhotoAttachmentId
    FROM fa.AssetCountScan AS s
    WHERE s.AssetCountId = @AssetCountId AND s.LocationId = @LocationId AND s.ResultKind IN (3, 4)
    ORDER BY s.ScannedAt, s.Id;
END;
