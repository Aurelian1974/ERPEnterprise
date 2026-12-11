CREATE OR ALTER PROCEDURE fa.usp_AssetCount_FinishLocation
    @CompanyId     int,
    @AssetCountId  bigint,
    @UserId        int,
    @LocationId    int
AS
BEGIN
    -- „Incheie locatia” pe telefon (02.15 M7 3.2; pasul M7.7a; macheta m7-02): comisia marcheaza locatia terminata. Informativ: scanarile se primesc
    -- in continuare, iar o scanare noua in locatie o redeschide (fa.usp_AssetCount_Scan). O a doua incheiere actualizeaza momentul. 65852 inventarul
    -- nu e in desfasurare; 65853 locatia nu e a comisiei utilizatorului. Intoarce liniile asteptate, gasite si ramase lipsa la incheiere.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT Status FROM fa.AssetCount WITH (UPDLOCK) WHERE Id = @AssetCountId AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există.', 1;
    IF @Status <> 2
        THROW 65852, N'Inventarul nu este în desfășurare: scanările nu se mai primesc.', 1;

    DECLARE @EmployeeId int = (SELECT EmployeeId FROM core.[User] WHERE Id = @UserId);
    DECLARE @CommitteeId int = (SELECT CommitteeId FROM fa.tvf_AssetCountUserLocations(@AssetCountId, @EmployeeId) WHERE LocationId = @LocationId);
    IF @CommitteeId IS NULL
        THROW 65853, N'Locația nu este repartizată comisiei dumneavoastră la acest inventar.', 1;

    DECLARE @Now datetime2(3) = SYSUTCDATETIME();
    UPDATE fa.AssetCountLocationFinish SET CommitteeId = @CommitteeId, FinishedAt = @Now, FinishedBy = @UserId
    WHERE AssetCountId = @AssetCountId AND LocationId = @LocationId;
    IF @@ROWCOUNT = 0
        INSERT INTO fa.AssetCountLocationFinish (AssetCountId, LocationId, CommitteeId, FinishedAt, FinishedBy)
        VALUES (@AssetCountId, @LocationId, @CommitteeId, @Now, @UserId);

    SELECT @AssetCountId AS AssetCountId, @LocationId AS LocationId, COUNT(*) AS Expected,
           SUM(CASE WHEN l.ScannedAt IS NOT NULL THEN 1 ELSE 0 END) AS Found,
           SUM(CASE WHEN l.ScannedAt IS NULL THEN 1 ELSE 0 END) AS Missing, @Now AS FinishedAt
    FROM fa.AssetCountLine AS l
    WHERE l.AssetCountId = @AssetCountId AND l.ExpectedLocationId = @LocationId;
END;
