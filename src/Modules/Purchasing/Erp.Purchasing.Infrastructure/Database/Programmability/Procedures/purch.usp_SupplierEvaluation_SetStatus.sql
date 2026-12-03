CREATE OR ALTER PROCEDURE purch.usp_SupplierEvaluation_SetStatus
    @CompanyId      int,
    @Id             bigint,
    @FromStatus     tinyint,
    @ToStatus       tinyint,
    @Number         nvarchar(30) = NULL,
    @Comment        nvarchar(500) = NULL,
    @NextEvaluation date = NULL,
    @UserId         int
AS
BEGIN
    -- Trimiterea la aprobare (1 → 2, cu numarul EVF), returnarea (2 → 1, cu observatii), validarea (2 → 3, cu data urmatoarei evaluari) si anularea (02.04 A7 4.2).
    -- La validarea „Neaprobat”, furnizorul se blocheaza in firma (A1 3.4), cu motivul evaluarii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    UPDATE purch.SupplierEvaluation
    SET [Status] = @ToStatus, Number = ISNULL(Number, @Number),
        SubmittedAt = CASE WHEN @ToStatus = 2 THEN SYSUTCDATETIME() ELSE SubmittedAt END,
        ReturnComment = CASE WHEN @ToStatus = 1 THEN @Comment ELSE ReturnComment END,
        ApprovedBy = CASE WHEN @ToStatus = 3 THEN @UserId ELSE ApprovedBy END, ApprovedAt = CASE WHEN @ToStatus = 3 THEN SYSUTCDATETIME() ELSE ApprovedAt END,
        NextEvaluationDate = CASE WHEN @ToStatus = 3 THEN @NextEvaluation ELSE NextEvaluationDate END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND CompanyId = @CompanyId AND [Status] = @FromStatus;
    IF @@ROWCOUNT = 0
        THROW 53807, N'Evaluarea nu există sau nu e în starea cerută.', 1;

    IF @ToStatus = 3
        UPDATE t SET IsBlocked = 1, BlockReason = CONCAT(N'Evaluare ', e.Number, N': neaprobat'), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM purch.SupplierTerms AS t JOIN purch.SupplierEvaluation AS e ON e.PartnerId = t.PartnerId AND e.CompanyId = t.CompanyId
        WHERE e.Id = @Id AND e.Decision = 3;
    COMMIT;
END;
GO
