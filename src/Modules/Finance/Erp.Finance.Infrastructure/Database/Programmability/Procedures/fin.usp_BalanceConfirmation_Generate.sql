CREATE OR ALTER PROCEDURE fin.usp_BalanceConfirmation_Generate
    @CompanyId   int,
    @Number      nvarchar(40),
    @AsOf        date,
    @Role        tinyint = NULL,
    @MinBalance  decimal(19,2),
    @PartnerIds  nvarchar(max) = NULL,
    @UserId      int
AS
BEGIN
    -- Un lot de confirmari de sold (02.02, F3 3.9, 4.6 pasul 1), in tranzactia apelantului: pentru fiecare partener si rol (optional doar
    -- partenerii dati) cu soldul in lei la @AsOf, in valoare absoluta, de cel putin @MinBalance, o confirmare numerotata Lot/nnnn. PDF-urile
    -- le genereaza apelantul. Pe partenerul efectiv (N5.6, SP-24): o singura confirmare pentru cel pastrat si cei uniti in el. Intoarce lotul si confirmarile lui (fin.usp_BalanceConfirmation_Get).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Suma x curs: operanzii adusi la decimal(19,2) si decimal(18,8), ca produsul sa ajunga intreg (10 zecimale) la core.fn_RoundMagnitude.

    INSERT INTO fin.BalanceConfirmationBatch (CompanyId, Number, AsOfDate, Role, MinBalance, CreatedBy)
    VALUES (@CompanyId, @Number, @AsOf, @Role, @MinBalance, @UserId);
    DECLARE @BatchId int = SCOPE_IDENTITY();

    WITH Items AS (
        SELECT COALESCE(e.EffectivePartnerId, o.PartnerId) AS PartnerId, o.Role, (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(CAST((o.Amount - ISNULL(d.Allocated, 0) + ISNULL(c.Allocated, 0)) AS decimal(19,2)) * CAST(o.ExchangeRate AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd) AS OpenRon
        FROM fin.OpenItem AS o
        LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
        OUTER APPLY (SELECT SUM(a.DebitAmount) AS Allocated FROM fin.Allocation AS a
                     WHERE a.DebitOpenItemId = o.Id AND a.AllocationDate <= @AsOf AND (a.Status = 1 OR CAST(a.UndoneAt AS date) > @AsOf)) AS d
        OUTER APPLY (SELECT SUM(a.CreditAmount) AS Allocated FROM fin.Allocation AS a
                     WHERE a.CreditOpenItemId = o.Id AND a.AllocationDate <= @AsOf AND (a.Status = 1 OR CAST(a.UndoneAt AS date) > @AsOf)) AS c
        WHERE o.CompanyId = @CompanyId AND o.DocumentDate <= @AsOf AND (@Role IS NULL OR o.Role = @Role)
          AND (@PartnerIds IS NULL OR COALESCE(e.EffectivePartnerId, o.PartnerId) IN (
              SELECT COALESCE(x.EffectivePartnerId, CAST(j.value AS int))
              FROM OPENJSON(@PartnerIds) AS j LEFT JOIN core.v_PartnerEffective AS x ON x.PartnerId = CAST(j.value AS int)))),
    Balances AS (
        SELECT PartnerId, Role, SUM(OpenRon) AS Balance FROM Items GROUP BY PartnerId, Role HAVING ABS(SUM(OpenRon)) >= @MinBalance AND SUM(OpenRon) <> 0)
    INSERT INTO fin.BalanceConfirmation (CompanyId, BatchId, PartnerId, Role, AsOfDate, Number, OurBalance)
    SELECT @CompanyId, @BatchId, b.PartnerId, b.Role, @AsOf,
        CONCAT(@Number, N'/', RIGHT(CONCAT(N'0000', ROW_NUMBER() OVER (ORDER BY p.Name, b.Role)), 4)), b.Balance
    FROM Balances AS b JOIN core.Partner AS p ON p.Id = b.PartnerId;

    SELECT @BatchId AS BatchId;
    EXEC fin.usp_BalanceConfirmation_Get @CompanyId = @CompanyId, @BatchId = @BatchId;
END;
