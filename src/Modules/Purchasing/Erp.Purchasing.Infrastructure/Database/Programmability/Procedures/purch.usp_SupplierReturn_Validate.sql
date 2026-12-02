CREATE OR ALTER PROCEDURE purch.usp_SupplierReturn_Validate
    @CompanyId int,
    @Id        bigint,
    @Number    nvarchar(30),
    @Today     date,
    @ActorId   int
AS
BEGIN
    -- Validarea returului (02.04, A4 4.11 pasul 4): starea si numarul din seria RT. Stocul (IStockLedger.PostAsync, RETURN_TO_SUPPLIER), legaturile RETURN si evenimentul
    -- sunt ale handlerului, in aceeasi tranzactie (NET-07). Retur care nu e ciorna: 53016; fara motiv: 53320; data in viitor: 53315; lipsa: 53017. Intoarce versiunea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @ReturnDate date, @ReasonId int, @Reason nvarchar(500);
    SELECT @Status = [Status], @ReturnDate = ReturnDate, @ReasonId = ReasonId, @Reason = Reason
    FROM purch.SupplierReturn WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Returul nu există.', 1;
    IF @Status <> 1
        THROW 53016, N'Doar o ciornă de retur se poate valida.', 1;
    IF @ReasonId IS NULL AND @Reason IS NULL
        THROW 53320, N'Returul la furnizor cere un motiv.', 1;
    IF @ReturnDate > @Today
        THROW 53315, N'Data returului nu poate fi în viitor.', 1;
    IF NOT EXISTS (SELECT 1 FROM purch.SupplierReturnLine WHERE ReturnId = @Id)
        THROW 53016, N'Returul nu are linii.', 1;

    UPDATE purch.SupplierReturn
    SET [Status] = 3, Number = @Number, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @ActorId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE Id = @Id;

    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierReturn', @DocumentId = @Id,
        @FromStatus = 1, @ToStatus = 3, @Reason = NULL, @UserId = @ActorId;

    SELECT RowVersion FROM purch.SupplierReturn WHERE Id = @Id;
END;
