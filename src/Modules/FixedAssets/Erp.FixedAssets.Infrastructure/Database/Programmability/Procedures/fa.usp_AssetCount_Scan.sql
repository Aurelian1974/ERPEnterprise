CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Scan
    @CompanyId     int,
    @AssetCountId  bigint,
    @UserId        int,
    @Scans         fa.AssetCountScanList READONLY
AS
BEGIN
    -- Scanarile comisiei (02.15 M7 3.2; pasul M7.2). 65852 inventarul nu e in desfasurare; 65853 locatia nu e a comisiei utilizatorului (sau
    -- utilizatorul nu e intr-o comisie). Scanarile cu ScanId deja primit nu se mai aplica (retrimitere offline, M7-A2). Eticheta gasita pe o linie:
    -- pe lista locatiei (sau linie fara locatie) = gasit, altfel gasit in alt loc; eticheta necunoscuta = extra; fara cod = bun fara eticheta.
    -- Linia: FoundQuantity = cantitatea numarata, daca s-a dat, altfel +1 la fiecare scanare (mijloacele fixe si bunurile tertilor: 1); locul, starea
    -- (ultima data), comisia si momentul ultimei scanari. Intoarce rezultatul fiecarei scanari din lot (inclusiv a celor primite deja).
    -- Pasul M7.7a: scanarea cu LabelRenewal marcheaza linia „eticheta de reinnoit” (coada etichetelor); o scanare noua intr-o locatie incheiata
    -- o redeschide (sterge randul din fa.AssetCountLocationFinish).
    -- Sesiunea 5, T4: eticheta unei componente (fisa cu parinte) a unui bun de pe lista = „componenta a MF ...” (ResultKind 5): nu e bun extra si
    -- nu marcheaza principalul gasit; raspunsul are eticheta principalului si denumirea componentei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT Status FROM fa.AssetCount WITH (UPDLOCK) WHERE Id = @AssetCountId AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există.', 1;
    IF @Status <> 2
        THROW 65852, N'Inventarul nu este în desfășurare: scanările nu se mai primesc.', 1;

    DECLARE @EmployeeId int = (SELECT EmployeeId FROM core.[User] WHERE Id = @UserId);
    DECLARE @Mine TABLE (LocationId int NOT NULL PRIMARY KEY, CommitteeId int NOT NULL);
    IF @EmployeeId IS NOT NULL
        INSERT INTO @Mine (LocationId, CommitteeId) SELECT LocationId, CommitteeId FROM fa.tvf_AssetCountUserLocations(@AssetCountId, @EmployeeId);

    IF EXISTS (SELECT 1 FROM @Scans AS s WHERE NOT EXISTS (SELECT 1 FROM @Mine AS m WHERE m.LocationId = s.LocationId))
        THROW 65853, N'Locația nu este repartizată comisiei dumneavoastră la acest inventar.', 1;
    IF EXISTS (SELECT 1 FROM @Scans WHERE (Code IS NULL AND NULLIF(LTRIM(RTRIM(Description)), N'') IS NULL) OR Condition NOT IN (1, 2, 3, 4) OR Quantity < 0)
        THROW 65854, N'Scanarea are nevoie de cod sau, pentru bunul fără etichetă, de descriere; cantitatea nu poate fi negativă.', 1;

    DECLARE @New TABLE (
        ScanId uniqueidentifier NOT NULL PRIMARY KEY, LocationId int NOT NULL, CommitteeId int NOT NULL, Code nvarchar(40) NULL,
        Quantity decimal(19,6) NULL, Condition tinyint NULL, Description nvarchar(400) NULL, ScannedAt datetime2(3) NOT NULL, LabelRenewal bit NOT NULL,
        LineId bigint NULL, ExpectedLocationId int NULL, ResultKind tinyint NOT NULL DEFAULT (3), AlreadyFoundCommitteeNo smallint NULL,
        ComponentOfLineId bigint NULL, ComponentAssetId bigint NULL);

    INSERT INTO @New (ScanId, LocationId, CommitteeId, Code, Quantity, Condition, Description, ScannedAt, LabelRenewal)
    SELECT s.ScanId, s.LocationId, m.CommitteeId, NULLIF(LTRIM(RTRIM(s.Code)), N''), s.Quantity, s.Condition, NULLIF(LTRIM(RTRIM(s.Description)), N''),
           s.ScannedAt, s.LabelRenewal
    FROM @Scans AS s
    JOIN @Mine AS m ON m.LocationId = s.LocationId
    WHERE NOT EXISTS (SELECT 1 FROM fa.AssetCountScan AS x WITH (UPDLOCK, HOLDLOCK) WHERE x.ScanId = s.ScanId);

    UPDATE n SET LineId = l.Id, ExpectedLocationId = l.ExpectedLocationId,
                 ResultKind = CASE WHEN l.ExpectedLocationId IS NULL OR l.ExpectedLocationId = n.LocationId THEN 1 ELSE 2 END
    FROM @New AS n
    JOIN fa.AssetCountLine AS l ON l.AssetCountId = @AssetCountId AND l.LabelCodeKey = UPPER(n.Code);
    UPDATE n SET ResultKind = 5, ComponentOfLineId = l.Id, ComponentAssetId = k.Id
    FROM @New AS n
    JOIN fa.Asset AS k ON k.CompanyId = @CompanyId AND k.InventoryNumberKey = UPPER(n.Code) AND k.ParentAssetId IS NOT NULL
    JOIN fa.AssetCountLine AS l ON l.AssetCountId = @AssetCountId AND l.AssetId = k.ParentAssetId
    WHERE n.LineId IS NULL AND n.Code IS NOT NULL;
    UPDATE @New SET ResultKind = 4 WHERE Code IS NULL;

    -- Bunul gasit deja de alta comisie (M7 4.3): scanarea se primeste, cantitatea nu se dubleaza, iar raspunsul spune comisia care l-a gasit.
    UPDATE n SET AlreadyFoundCommitteeNo = c.CommitteeNo
    FROM @New AS n
    JOIN fa.AssetCountLine AS l ON l.Id = n.LineId
    JOIN fa.AssetCountCommittee AS c ON c.Id = l.CommitteeId
    WHERE l.ScannedAt IS NOT NULL AND l.CommitteeId <> n.CommitteeId;

    INSERT INTO fa.AssetCountScan (AssetCountId, AssetCountLineId, ScanId, LocationId, CommitteeId, Code, ResultKind, Quantity, Condition, Description,
                                   ScannedAt, ScannedBy, LabelRenewal, ComponentOfLineId, ComponentAssetId)
    SELECT @AssetCountId, LineId, ScanId, LocationId, CommitteeId, Code, ResultKind, Quantity, Condition, Description, ScannedAt, @UserId,
           CASE WHEN LineId IS NULL THEN 0 ELSE LabelRenewal END, ComponentOfLineId, ComponentAssetId
    FROM @New;

    DELETE f FROM fa.AssetCountLocationFinish AS f
    WHERE f.AssetCountId = @AssetCountId AND EXISTS (SELECT 1 FROM @New AS n WHERE n.LocationId = f.LocationId);

    -- Constatarea pe linie, din scanarile noi in ordinea momentului: ultima cantitate numarata plus scanarile fara cantitate de dupa ea.
    WITH Ordered AS (
        SELECT n.*, MAX(CASE WHEN n.Quantity IS NOT NULL THEN n.ScannedAt END) OVER (PARTITION BY n.LineId) AS LastCountAt,
               ROW_NUMBER() OVER (PARTITION BY n.LineId ORDER BY n.ScannedAt DESC, n.ScanId) AS RnLast,
               ROW_NUMBER() OVER (PARTITION BY n.LineId ORDER BY CASE WHEN n.Condition IS NULL THEN 1 ELSE 0 END, n.ScannedAt DESC, n.ScanId) AS RnCond
        FROM @New AS n
        WHERE n.LineId IS NOT NULL
    ), PerLine AS (
        SELECT o.LineId,
               MAX(CASE WHEN o.Quantity IS NOT NULL AND o.ScannedAt = o.LastCountAt THEN o.Quantity END) AS CountedQuantity,
               SUM(CASE WHEN o.Quantity IS NULL AND (o.LastCountAt IS NULL OR o.ScannedAt > o.LastCountAt) THEN 1 ELSE 0 END) AS Hits,
               MAX(CASE WHEN o.RnLast = 1 THEN o.LocationId END) AS LocationId,
               MAX(CASE WHEN o.RnLast = 1 THEN o.CommitteeId END) AS CommitteeId,
               MAX(CASE WHEN o.RnCond = 1 THEN o.Condition END) AS Condition,
               MAX(o.ScannedAt) AS ScannedAt,
               MAX(CAST(o.LabelRenewal AS tinyint)) AS LabelRenewal
        FROM Ordered AS o
        GROUP BY o.LineId
    )
    UPDATE l SET
        FoundQuantity = CASE WHEN l.LineKind <> 2 THEN 1
                             WHEN p.CountedQuantity IS NOT NULL THEN p.CountedQuantity + p.Hits
                             ELSE ISNULL(l.FoundQuantity, 0) + p.Hits END,
        FoundLocationId = p.LocationId,
        Condition = ISNULL(p.Condition, l.Condition),
        CommitteeId = p.CommitteeId,
        ScannedAt = CASE WHEN l.ScannedAt > p.ScannedAt THEN l.ScannedAt ELSE p.ScannedAt END,
        ScannedBy = @UserId,
        LabelRenewal = CASE WHEN p.LabelRenewal = 1 THEN 1 ELSE l.LabelRenewal END
    FROM fa.AssetCountLine AS l
    JOIN PerLine AS p ON p.LineId = l.Id;

    SELECT x.ScanId, x.ResultKind, x.AssetCountLineId AS LineId, x.Code, l.LabelCode, COALESCE(k.Name, l.Name, x.Description) AS Name, l.LineKind,
           l.ExpectedLocationId, el.Name AS ExpectedLocationName, l.ExpectedQuantity, l.FoundQuantity, l.Condition,
           CAST(CASE WHEN n.ScanId IS NULL THEN 1 ELSE 0 END AS bit) AS Duplicate, n.AlreadyFoundCommitteeNo
    FROM @Scans AS s
    JOIN fa.AssetCountScan AS x ON x.ScanId = s.ScanId AND x.AssetCountId = @AssetCountId
    LEFT JOIN @New AS n ON n.ScanId = s.ScanId
    LEFT JOIN fa.AssetCountLine AS l ON l.Id = ISNULL(x.AssetCountLineId, x.ComponentOfLineId)
    LEFT JOIN fa.Asset AS k ON k.Id = x.ComponentAssetId
    LEFT JOIN core.Location AS el ON el.Id = l.ExpectedLocationId
    ORDER BY x.ScannedAt, x.ScanId;
END;
