CREATE OR ALTER PROCEDURE fin.usp_OpeningBalanceImport_Validate
    @CompanyId  int,
    @Id         int,
    @UserId     int
AS
BEGIN
    -- Validarea importului (C3 3.7 pasii 3–4), intr-o tranzactie: nota de deschidere cu soldurile initiale ale anului (prima zi a anului) si nota
    -- de deschidere cu rulajele cumulate (ultima zi a lunii dinaintea startului, cand startul nu e in ianuarie); lunile anului de dinaintea
    -- startului se inchid ca importate; soldurile clientilor, furnizorilor si caselor trebuie sa fie egale cu evidenta operativa preluata
    -- (aceleasi concordante ca la inchidere, la ziua dinaintea startului; 51915). Anul financiar al startului trebuie sa existe (51901).
    -- Cifrele (SP-29): importul (Status) 1 ciorna, 2 validat; luna (AccountingPeriod.Status) 3 inchisa; linia (Side) 1 debit, 2 credit; nota (SourceKind) 5 deschidere;
    -- zona concordantei (Area) 1 clienti, 2 furnizori, 3 casa, 4 stocuri, 5 marfuri nefacturate, 6 banci, 7 avansuri spre decontare, 8 TVA neexigibila.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Start date, @Status tinyint;
    SELECT @Start = StartDate, @Status = Status FROM fin.OpeningBalanceImport WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL OR @Status <> 1
        THROW 51916, N'Importul nu există sau nu e o ciornă.', 1;
    DECLARE @YearId int, @YearStart date;
    SELECT @YearId = Id, @YearStart = StartDate FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND StartDate <= @Start AND EndDate >= @Start;
    IF @YearId IS NULL
        THROW 51901, N'Creați întâi anul financiar al lunii de start.', 1;

    DECLARE @Opening nvarchar(max) = (
        SELECT AccountId AS accountId, CASE WHEN OpeningDebit - OpeningCredit > 0 THEN 1 ELSE 2 END AS side, ABS(OpeningDebit - OpeningCredit) AS amountRon,
            PartnerId AS partnerId, CurrencyCode AS currencyCode, CASE WHEN CurrencyCode IS NOT NULL THEN ABS(AmountCurrency) END AS amountCurrency
        FROM fin.OpeningBalanceImportRow WHERE ImportId = @Id AND OpeningDebit <> OpeningCredit ORDER BY RowNumber FOR JSON PATH);
    DECLARE @Turnover nvarchar(max) = (
        SELECT x.AccountId AS accountId, x.Side AS side, x.Amount AS amountRon, x.PartnerId AS partnerId
        FROM (SELECT RowNumber, AccountId, PartnerId, 1 AS Side, TurnoverDebit AS Amount FROM fin.OpeningBalanceImportRow WHERE ImportId = @Id AND TurnoverDebit <> 0
              UNION ALL
              SELECT RowNumber, AccountId, PartnerId, 2, TurnoverCredit FROM fin.OpeningBalanceImportRow WHERE ImportId = @Id AND TurnoverCredit <> 0) AS x
        ORDER BY x.RowNumber, x.Side FOR JSON PATH);

    BEGIN TRANSACTION;
    DECLARE @Written TABLE (EntryId bigint, IsNew bit, OldVersion int, OldTotal decimal(19,2));
    DECLARE @OpeningEntry bigint, @TurnoverEntry bigint, @Before date = DATEADD(DAY, -1, @Start);
    IF @Opening IS NOT NULL
    BEGIN
        INSERT INTO @Written EXEC fin.usp_SystemEntry_Write @CompanyId = @CompanyId, @AccountingDate = @YearStart, @SourceKind = 5,
            @SourceDocumentType = 'Finance.OpeningBalanceImport', @SourceDocumentId = @Id, @Description = N'Solduri inițiale preluate', @Lines = @Opening,
            @Reason = N'', @UserId = @UserId;
        SET @OpeningEntry = (SELECT TOP (1) EntryId FROM @Written);
        DELETE FROM @Written;
    END;
    IF @Turnover IS NOT NULL AND @Start > @YearStart
    BEGIN
        INSERT INTO @Written EXEC fin.usp_SystemEntry_Write @CompanyId = @CompanyId, @AccountingDate = @Before, @SourceKind = 5,
            @SourceDocumentType = 'Finance.OpeningBalanceImport', @SourceDocumentId = @Id, @Description = N'Rulaje cumulate preluate', @Lines = @Turnover,
            @Reason = N'', @UserId = @UserId;
        SET @TurnoverEntry = (SELECT TOP (1) EntryId FROM @Written);
    END;

    UPDATE fin.AccountingPeriod SET Status = 3, IsImported = 1, ClosedAt = SYSUTCDATETIME(), ClosedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE FiscalYearId = @YearId AND EndDate < @Start AND Status < 3;

    -- Zona diferentei, cu denumirile ecranului concordantelor (recon.area.1-8; R132), si moneda sumelor: a contului la banci (zona 6), lei la celelalte (R166).
    DECLARE @Differences TABLE (Area tinyint, KeyId int, KeyName nvarchar(200), Ledger decimal(19,2), Subledger decimal(19,2), Difference decimal(19,2));
    INSERT INTO @Differences EXEC fin.usp_Reconciliation_Get @CompanyId = @CompanyId, @AsOf = @Before, @Explain = 0;
    DECLARE @Mismatch nvarchar(2048) = core.fn_ThrowMessage((SELECT TOP (1) CONCAT(CASE d.Area WHEN 1 THEN N'Clienți' WHEN 2 THEN N'Furnizori' WHEN 3 THEN N'Casă'
        WHEN 4 THEN N'Stocuri' WHEN 5 THEN N'Mărfuri nefacturate (408)' WHEN 6 THEN N'Bănci' WHEN 7 THEN N'Avansuri spre decontare (542)'
        WHEN 8 THEN N'TVA neexigibilă (4428)' ELSE CONCAT(N'Zona ', d.Area) END, N' · ', ISNULL(d.KeyName, N'—'),
        N': soldul importat ', d.Ledger, N' ', x.Currency, N', evidența preluată ', d.Subledger, N' ', x.Currency, N'.')
        FROM @Differences AS d
        LEFT JOIN fin.TreasuryAccount AS t ON d.Area = 6 AND t.Id = d.KeyId AND t.CompanyId = @CompanyId
        CROSS APPLY (SELECT ISNULL(t.CurrencyCode, 'RON') AS Currency) AS x
        ORDER BY d.Area, d.KeyName));
    IF @Mismatch IS NOT NULL
        THROW 51915, @Mismatch, 1;

    UPDATE fin.OpeningBalanceImport
    SET Status = 2, OpeningEntryId = @OpeningEntry, TurnoverEntryId = @TurnoverEntry, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT TRANSACTION;
END;
