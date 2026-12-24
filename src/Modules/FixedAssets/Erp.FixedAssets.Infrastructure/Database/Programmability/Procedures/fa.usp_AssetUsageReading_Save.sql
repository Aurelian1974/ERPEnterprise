CREATE OR ALTER PROCEDURE fa.usp_AssetUsageReading_Save
    @CompanyId  int,
    @UserId     int,
    @Source     tinyint,
    @Readings   fa.AssetUsageReadingList READONLY
AS
BEGIN
    -- Citirile pentru unitati produse (02.15 M3 3.3; pasul M3.3), in tranzactia aplicatiei (SP-03): fisa (dupa Id sau numarul de inventar) are un
    -- regim pe unitati produse si e in functiune sau in conservare (65258); luna e de la inceputul amortizarii si nu e deja amortizata (65259);
    -- suma citirilor nu depaseste totalul estimat pe niciun regim pe unitati (65254). Citirea existenta a lunii se inlocuieste.
    -- Intoarce fisele atinse (planul lor pe unitati se recalculeaza in C#).
    -- Cifrele (SP-29): fisa (Asset.Status) 2 in functiune, 3 conservata; profilul (Method) 4 unitati produse; amortizarea lunii (DepreciationRun.Status) 3 validata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Rows TABLE (RowNo int NOT NULL PRIMARY KEY, AssetId bigint NULL, InventoryNumber nvarchar(30) NULL, PeriodMonth date NOT NULL,
        Units decimal(19,4) NOT NULL, MeterValue decimal(19,4) NULL);
    INSERT INTO @Rows (RowNo, AssetId, InventoryNumber, PeriodMonth, Units, MeterValue)
    SELECT r.RowNo, COALESCE(r.AssetId, a.Id), r.InventoryNumber, r.PeriodMonth, r.Units, r.MeterValue
    FROM @Readings AS r
    LEFT JOIN fa.Asset AS a ON r.AssetId IS NULL AND a.CompanyId = @CompanyId AND a.InventoryNumber = r.InventoryNumber;

    DECLARE @Message nvarchar(2048);
    SELECT TOP (1) @Message = core.fn_ThrowMessage(CONCAT(N'Rândul ', r.RowNo, N': fișa ', COALESCE(r.InventoryNumber, CAST(r.AssetId AS nvarchar(20)), N'—'),
        N' nu există în firmă, nu e în funcțiune sau nu se amortizează pe unități produse.'))
    FROM @Rows AS r
    WHERE NOT EXISTS (
        SELECT 1
        FROM fa.Asset AS a
        JOIN fa.AssetBook AS b ON b.AssetId = a.Id
        JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId AND p.Method = 4
        WHERE a.Id = r.AssetId AND a.CompanyId = @CompanyId AND a.Status IN (2, 3))
    ORDER BY r.RowNo;
    IF @Message IS NOT NULL
        THROW 65258, @Message, 1;

    SELECT TOP (1) @Message = core.fn_ThrowMessage(CONCAT(N'Rândul ', r.RowNo, N': fișa are două citiri pe aceeași lună sau o lună care nu e prima zi.'))
    FROM @Rows AS r
    WHERE DAY(r.PeriodMonth) <> 1 OR EXISTS (SELECT 1 FROM @Rows AS x WHERE x.AssetId = r.AssetId AND x.PeriodMonth = r.PeriodMonth AND x.RowNo <> r.RowNo)
    ORDER BY r.RowNo;
    IF @Message IS NOT NULL
        THROW 65258, @Message, 1;

    SELECT TOP (1) @Message = core.fn_ThrowMessage(CONCAT(N'Rândul ', r.RowNo, N': luna e înaintea începutului amortizării fișei.'))
    FROM @Rows AS r
    JOIN fa.AssetBook AS b ON b.AssetId = r.AssetId
    JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId AND p.Method = 4
    WHERE b.DepreciationStart IS NULL OR r.PeriodMonth < b.DepreciationStart
    ORDER BY r.RowNo;
    IF @Message IS NOT NULL
        THROW 65258, @Message, 1;

    -- Luna amortizata (fisa lunara a firmei validata pentru ea sau dupa ea, ori amortizare pe fisa) nu se mai schimba: unitatile lunii fara citire
    -- se cumuleaza in citirile urmatoare (M3 4.1).
    SELECT TOP (1) @Message = core.fn_ThrowMessage(CONCAT(N'Rândul ', r.RowNo, N': amortizarea lunii ', FORMAT(r.PeriodMonth, 'MM.yyyy'),
        N' e deja validată; citirea nu se mai schimbă.'))
    FROM @Rows AS r
    WHERE EXISTS (SELECT 1 FROM fa.DepreciationRun AS d WHERE d.CompanyId = @CompanyId AND d.Status = 3 AND d.PeriodMonth >= r.PeriodMonth)
       OR EXISTS (
        SELECT 1
        FROM fa.AssetLedger AS g WITH (UPDLOCK, HOLDLOCK)
        WHERE g.AssetId = r.AssetId AND g.MovementType = 'DEPRECIATION' AND g.PeriodDate >= r.PeriodMonth
        GROUP BY g.PeriodDate, g.BookCode
        HAVING SUM(CAST(g.MonthsDelta AS int)) > 0 OR SUM(g.DepreciationDelta) <> 0)
    ORDER BY r.RowNo;
    IF @Message IS NOT NULL
        THROW 65259, @Message, 1;

    MERGE fa.AssetUsageReading AS target
    USING @Rows AS source ON target.AssetId = source.AssetId AND target.PeriodMonth = source.PeriodMonth
    WHEN MATCHED THEN
        UPDATE SET Units = source.Units, MeterValue = source.MeterValue, Source = @Source, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHEN NOT MATCHED BY TARGET THEN
        INSERT (AssetId, PeriodMonth, Units, MeterValue, Source, CreatedBy)
        VALUES (source.AssetId, source.PeriodMonth, source.Units, source.MeterValue, @Source, @UserId);

    -- Totalul estimat (M3 3.3): unitatile din amortizarea deja validata (jurnal) plus citirile lunilor neamortizate.
    SELECT TOP (1) @Message = core.fn_ThrowMessage(CONCAT(N'Fișa ', a.InventoryNumber, N': citirile (', FORMAT(u.Total, 'N0', 'ro-RO'), N') depășesc totalul estimat (',
        FORMAT(b.UnitsTotal, 'N0', 'ro-RO'), N'); schimbați estimarea printr-un document de modificare (M4).'))
    FROM (SELECT DISTINCT AssetId FROM @Rows) AS s
    JOIN fa.Asset AS a ON a.Id = s.AssetId
    JOIN fa.AssetBook AS b ON b.AssetId = s.AssetId
    JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId AND p.Method = 4
    CROSS APPLY (
        SELECT ISNULL(SUM(x.Units), 0) AS Total
        FROM fa.AssetUsageReading AS x
        WHERE x.AssetId = s.AssetId AND x.PeriodMonth >= b.DepreciationStart
    ) AS u
    WHERE u.Total > b.UnitsTotal;
    IF @Message IS NOT NULL
        THROW 65254, @Message, 1;

    SELECT DISTINCT AssetId FROM @Rows;
END;
