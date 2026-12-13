CREATE OR ALTER PROCEDURE fa.usp_AssetCount_ScanSearch
    @CompanyId     int,
    @AssetCountId  bigint,
    @UserId        int,
    @Text          nvarchar(100)
AS
BEGIN
    -- Cautarea bunului cu eticheta deteriorata in tot inventarul, nu numai in locatia deschisa (02.15 M7 4.3; plan 5.1, sesiunea 6 E9): prefixul
    -- etichetei, al denumirii (NameSearch, fara diacritice) sau al seriei mijlocului fix; toate felurile de linii (mijloace fixe, obiecte de inventar,
    -- bunuri ale tertilor), cel mult 20, cu locatia asteptata. 65852 inventarul nu e in desfasurare; 65853 utilizatorul nu e in nicio comisie.
    SET NOCOUNT ON;

    DECLARE @Status tinyint = (SELECT Status FROM fa.AssetCount WHERE Id = @AssetCountId AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există.', 1;
    IF @Status <> 2
        THROW 65852, N'Inventarul nu este în desfășurare: scanările nu se mai primesc.', 1;

    DECLARE @EmployeeId int = (SELECT EmployeeId FROM core.[User] WHERE Id = @UserId);
    IF NOT EXISTS (SELECT 1 FROM fa.tvf_AssetCountUserLocations(@AssetCountId, @EmployeeId))
        THROW 65853, N'Nu faceți parte din comisiile acestui inventar.', 1;

    DECLARE @Prefix nvarchar(101) = LTRIM(RTRIM(@Text)) + N'%';

    SELECT TOP (20) l.Id AS LineId, l.LineKind, l.LabelCode, l.Name, a.SerialNumber, l.ExpectedLocationId, el.Name AS ExpectedLocationName,
           CAST(CASE WHEN l.ScannedAt IS NULL THEN 0 ELSE 1 END AS bit) AS Scanned
    FROM fa.AssetCountLine AS l
    LEFT JOIN fa.Asset AS a ON a.Id = l.AssetId
    LEFT JOIN core.Location AS el ON el.Id = l.ExpectedLocationId
    WHERE l.AssetCountId = @AssetCountId
      AND (l.LabelCodeKey LIKE UPPER(@Prefix) OR l.NameSearch LIKE @Prefix OR a.SerialNumber LIKE @Prefix)
    ORDER BY l.LabelCodeKey;
END;
