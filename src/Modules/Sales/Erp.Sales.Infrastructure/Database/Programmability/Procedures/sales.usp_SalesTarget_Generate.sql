CREATE OR ALTER PROCEDURE sales.usp_SalesTarget_Generate
    @CompanyId int,
    @Year      smallint,
    @Month     tinyint,
    @Dimension tinyint,
    @GrowthPct decimal(9,4),
    @UserId    int
AS
BEGIN
    -- Tintele de vanzare neta ale unei luni, din aceeasi luna a anului trecut cu un procent de crestere (02.03, V7 3.3), pe agent (1), zona (2), grupa de
    -- articole (4), canal (5) sau client (6). Tintele deja scrise nu se schimba. Intoarce cate s-au creat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);

    IF ISNULL(@Month, 0) NOT BETWEEN 1 AND 12 OR ISNULL(@Dimension, 0) NOT IN (1, 2, 4, 5, 6) OR ISNULL(@GrowthPct, -101) < -100
        THROW 52811, N'Ținta are date invalide.', 1;

    INSERT INTO sales.SalesTarget (CompanyId, [Year], [Month], Dimension, DimensionId, Measure, TargetValue, CreatedBy)
    SELECT @CompanyId, @Year, @Month, @Dimension, k.KeyId, 1, CONVERT(decimal(19,4), (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(SUM(f.NetAmountRon) AS decimal(19,4)) * (1 + @GrowthPct / 100), @AmountDecimals, @RoundingMode) AS rnd)), @UserId
    FROM sales.SalesFactLine AS f
    CROSS APPLY (SELECT CASE @Dimension WHEN 1 THEN f.AgentId WHEN 2 THEN f.SalesZoneId WHEN 4 THEN f.ItemGroupId WHEN 5 THEN f.SalesChannelId ELSE f.PartnerId END AS KeyId) AS k
    WHERE f.CompanyId = @CompanyId AND f.PeriodMonth = DATEFROMPARTS(@Year - 1, @Month, 1) AND k.KeyId IS NOT NULL
      AND NOT EXISTS (SELECT 1 FROM sales.SalesTarget AS x WHERE x.CompanyId = @CompanyId AND x.[Year] = @Year AND x.[Month] = @Month AND x.Dimension = @Dimension
                        AND x.DimensionId = k.KeyId AND x.Measure = 1)
    GROUP BY k.KeyId
    HAVING SUM(f.NetAmountRon) > 0;
    SELECT @@ROWCOUNT AS Created;
END;
GO
