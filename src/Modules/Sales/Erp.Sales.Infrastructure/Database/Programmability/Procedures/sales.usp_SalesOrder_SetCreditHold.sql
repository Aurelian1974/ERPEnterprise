CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_SetCreditHold
    @CompanyId int,
    @Id        bigint,
    @Hold      bit,
    @Reason    tinyint = NULL,
    @UserId    int
AS
BEGIN
    -- Pune sau ridica semnul de credit al comenzii confirmate (V3 5.2: reverificarea la FacturaAchitata, revizia cu valoare crescuta). Altfel 52201.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint;
    SELECT @Status = [Status] FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Comanda nu există în firmă.', 1;
    IF @Status <> 3
        THROW 52201, N'Semnul de credit se schimbă doar pe o comandă confirmată.', 1;

    UPDATE sales.SalesOrder SET CreditHold = @Hold, CreditHoldReason = CASE WHEN @Hold = 1 THEN ISNULL(@Reason, 1) END, ModifiedAt = SYSUTCDATETIME(),
        ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesOrder WHERE Id = @Id;
END;
