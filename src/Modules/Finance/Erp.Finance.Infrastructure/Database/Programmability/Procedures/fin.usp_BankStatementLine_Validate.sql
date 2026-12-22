CREATE OR ALTER PROCEDURE fin.usp_BankStatementLine_Validate
    @CompanyId int,
    @Lines     fin.BankLineVersionList READONLY,
    @UserId    int,
    @CardFeeTolerancePercent decimal(5,2) = 3
AS
BEGIN
    -- Validarea unui grup de linii de extras, pe seturi (02.02, F2 7; SP-08), in tranzactia apelantului (SP-03). Handler-ul a verificat
    -- perioadele si construieste evenimentele. Blocare in ordinea Id-urilor (SP-16). Liniile sunt ale firmei (51201), cu versiunea vazuta
    -- (51202), explicate (51203), pe un extras fara gol neacceptat (51204), cu partile egale cu suma (51205); o plata catre partener se
    -- face prin ordin de plata (51223). Extrasul cu toate liniile validate se inchide.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);

    DECLARE @Locked TABLE (Id bigint PRIMARY KEY, BankStatementId int, MatchStatus tinyint, Amount decimal(19,2), RowVersion binary(8),
                           ContinuityStatus tinyint);
    INSERT INTO @Locked (Id, BankStatementId, MatchStatus, Amount, RowVersion, ContinuityStatus)
    SELECT l.Id, l.BankStatementId, l.MatchStatus, l.Amount, l.RowVersion, s.ContinuityStatus
    FROM fin.BankStatementLine AS l WITH (UPDLOCK, ROWLOCK)
    JOIN fin.BankStatement AS s ON s.Id = l.BankStatementId AND s.CompanyId = @CompanyId
    WHERE l.Id IN (SELECT Id FROM @Lines)
    ORDER BY l.Id;

    IF (SELECT COUNT(*) FROM @Locked) <> (SELECT COUNT(*) FROM @Lines)
        THROW 51201, N'Una sau mai multe linii de extras nu există.', 1;
    IF EXISTS (SELECT 1 FROM @Locked AS k JOIN @Lines AS p ON p.Id = k.Id WHERE p.RowVersion IS NULL OR k.RowVersion <> p.RowVersion)
        THROW 51202, N'O linie de extras a fost modificată de alt utilizator; reîncărcați datele.', 1;
    IF EXISTS (SELECT 1 FROM @Locked WHERE MatchStatus <> 3)
        THROW 51203, N'Doar liniile explicate pot fi validate.', 1;
    IF EXISTS (SELECT 1 FROM @Locked WHERE ContinuityStatus = 2)
        THROW 51204, N'Extrasul are un gol față de extrasul anterior; importați extrasul lipsă sau acceptați golul.', 1;
    IF EXISTS (SELECT 1 FROM @Locked AS k
               OUTER APPLY (SELECT SUM(p.Amount) AS PartsTotal FROM fin.BankStatementLinePart AS p WHERE p.BankStatementLineId = k.Id) AS t
               WHERE ISNULL(t.PartsTotal, 0) <> k.Amount)
        THROW 51205, N'Suma părților nu este egală cu suma liniei.', 1;
    IF EXISTS (SELECT 1 FROM fin.BankStatementLinePart AS p
               JOIN @Locked AS k ON k.Id = p.BankStatementLineId
               JOIN fin.TreasuryOperationType AS t ON t.Id = p.TreasuryOperationTypeId
               WHERE p.Amount < 0 AND t.RequiresPartner = 1 AND p.PaymentOrderId IS NULL)
        THROW 51223, N'O plată către partener se validează prin ordin de plată („OP nou” din linia de extras).', 1;

    UPDATE l
    SET MatchStatus = 4, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ReversedAt = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fin.BankStatementLine AS l
    JOIN @Locked AS k ON k.Id = l.Id;

    -- Decontarile de card explicate: Decontata, sau Decontata cu diferenta cand comisionul depaseste toleranta (F2 4.6 pasul 3).
    UPDATE c
    SET SettledAmount = l.Amount, FeeAmount = c.GrossAmount - l.Amount, BankStatementLineId = l.Id,
        Status = CASE WHEN c.GrossAmount - l.Amount BETWEEN 0 AND (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(c.GrossAmount * @CardFeeTolerancePercent / 100, @AmountDecimals, @RoundingMode) AS rnd) THEN 2 ELSE 3 END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fin.CardSettlementExpected AS c
    JOIN fin.BankStatementLinePart AS p ON p.CardSettlementExpectedId = c.Id
    JOIN fin.BankStatementLine AS l ON l.Id = p.BankStatementLineId
    JOIN @Locked AS k ON k.Id = l.Id;

    -- Efectele comerciale explicate (EF:<id>): devin Incasate (F3 4.5 pasul 3); un efect care nu mai e in portofoliu / depus se refuza (51413).
    DECLARE @Collected TABLE (PaperId int PRIMARY KEY, LineId bigint, AccountId int, BookingDate date);
    INSERT INTO @Collected (PaperId, LineId, AccountId, BookingDate)
    SELECT TRY_CAST(SUBSTRING(p.SettlementRef, 4, 18) AS int), p.BankStatementLineId, l.TreasuryAccountId, l.BookingDate
    FROM fin.BankStatementLinePart AS p
    JOIN @Locked AS k ON k.Id = p.BankStatementLineId
    JOIN fin.BankStatementLine AS l ON l.Id = p.BankStatementLineId
    JOIN fin.TreasuryOperationType AS t ON t.Id = p.TreasuryOperationTypeId AND t.Code = N'BANK-INCASARE-EFECT'
    WHERE p.SettlementRef LIKE N'EF:%';
    IF EXISTS (SELECT 1 FROM @Collected AS c LEFT JOIN fin.CommercialPaper AS cp ON cp.Id = c.PaperId AND cp.CompanyId = @CompanyId AND cp.Direction = 1 AND cp.Status IN (1, 2)
               WHERE cp.Id IS NULL)
        THROW 51413, N'Efectul comercial nu mai poate fi încasat din această linie (nu este în portofoliu sau depus).', 1;
    UPDATE cp SET Status = 3, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fin.CommercialPaper AS cp JOIN @Collected AS c ON c.PaperId = cp.Id;
    INSERT INTO fin.CommercialPaperEvent (CommercialPaperId, Status, EventDate, TreasuryAccountId, BankStatementLineId, Note, CreatedBy)
    SELECT PaperId, 3, BookingDate, AccountId, LineId, N'Încasat prin extras de cont', @UserId FROM @Collected;

    DELETE FROM fin.MatchSuggestion WHERE BankStatementLineId IN (SELECT Id FROM @Locked);

    UPDATE s
    SET Status = CASE WHEN NOT EXISTS (SELECT 1 FROM fin.BankStatementLine AS x WHERE x.BankStatementId = s.Id AND x.MatchStatus <> 4) THEN 3 ELSE 2 END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fin.BankStatement AS s
    WHERE s.Id IN (SELECT BankStatementId FROM @Locked);

    -- Confirmarea OP-urilor: Confirmat cand liniile validate legate de OP acopera suma lui (si in transe); linia de confirmare e ultima.
    DECLARE @Confirmed TABLE (PaymentOrderId int PRIMARY KEY, BankStatementLineId bigint, Amount decimal(19,2));
    UPDATE po
    SET ConfirmationStatus = 2, BankStatementLineId = c.LastLineId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    OUTPUT inserted.Id, inserted.BankStatementLineId, inserted.Amount INTO @Confirmed (PaymentOrderId, BankStatementLineId, Amount)
    FROM fin.PaymentOrder AS po
    JOIN (SELECT p.PaymentOrderId, -SUM(p.Amount) AS ConfirmedAmount, MAX(p.BankStatementLineId) AS LastLineId
          FROM fin.BankStatementLinePart AS p
          JOIN fin.BankStatementLine AS l ON l.Id = p.BankStatementLineId AND l.MatchStatus = 4
          WHERE p.PaymentOrderId IN (SELECT x.PaymentOrderId FROM fin.BankStatementLinePart AS x JOIN @Locked AS k ON k.Id = x.BankStatementLineId
                                     WHERE x.PaymentOrderId IS NOT NULL)
            AND p.Amount < 0
          GROUP BY p.PaymentOrderId) AS c ON c.PaymentOrderId = po.Id
    WHERE po.Status = 2 AND po.ConfirmationStatus = 1 AND c.ConfirmedAmount = po.Amount;

    -- Restituirea bancii (parte BANK-RESTITUIRE pe OP) il trece in Respins (F2 4.2 pasul 8); storno-ul il face utilizatorul.
    DECLARE @Rejected TABLE (PaymentOrderId int PRIMARY KEY, BankStatementLineId bigint);
    UPDATE po
    SET ConfirmationStatus = 3, BankStatementLineId = r.LineId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    OUTPUT inserted.Id, inserted.BankStatementLineId INTO @Rejected (PaymentOrderId, BankStatementLineId)
    FROM fin.PaymentOrder AS po
    JOIN (SELECT p.PaymentOrderId, MAX(p.BankStatementLineId) AS LineId
          FROM fin.BankStatementLinePart AS p
          JOIN @Locked AS k ON k.Id = p.BankStatementLineId
          JOIN fin.TreasuryOperationType AS t ON t.Id = p.TreasuryOperationTypeId AND t.Code = N'BANK-RESTITUIRE'
          WHERE p.PaymentOrderId IS NOT NULL AND p.Amount > 0
          GROUP BY p.PaymentOrderId) AS r ON r.PaymentOrderId = po.Id
    WHERE po.Status = 2 AND po.ConfirmationStatus IN (1, 2);

    SELECT l.Id, l.RowVersion FROM fin.BankStatementLine AS l JOIN @Locked AS k ON k.Id = l.Id;
    SELECT c.PaymentOrderId, c.BankStatementLineId, c.Amount, l.BookingDate
    FROM @Confirmed AS c JOIN fin.BankStatementLine AS l ON l.Id = c.BankStatementLineId
    WHERE c.PaymentOrderId NOT IN (SELECT PaymentOrderId FROM @Rejected);
    SELECT PaymentOrderId, BankStatementLineId FROM @Rejected;
END;
