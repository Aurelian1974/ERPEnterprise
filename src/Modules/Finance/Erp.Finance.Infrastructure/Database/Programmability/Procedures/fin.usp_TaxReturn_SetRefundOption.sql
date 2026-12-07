CREATE OR ALTER PROCEDURE fin.usp_TaxReturn_SetRefundOption
    @CompanyId      int,
    @Id             int,
    @RowVersion     binary(8),
    @RequestRefund  bit,
    @UserId         int
AS
BEGIN
    -- Optiunea de rambursare a soldului negativ al D300 (C4 3.3, 3.4; C4.3b): ceruta, soldul nu se mai reporteaza in decontul urmator. Pe o
    -- declaratie generata, fisierul trebuie refacut, deci revine in Verificata; depusa nu se mai modifica (51947). Intoarce noul RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Version binary(8);
    SELECT @Status = Status, @Version = RowVersion FROM fin.TaxReturn WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId AND FormCode = 'D300';
    IF @Status IS NULL
        THROW 51941, N'Declarația nu există.', 1;
    IF @Version <> @RowVersion
        THROW 51942, N'Declarația a fost modificată între timp.', 1;
    IF @Status >= 4
        THROW 51947, N'Declarația e depusă; o corecție se face prin rectificativă.', 1;

    UPDATE fin.TaxReturn
    SET RefundRequested = @RequestRefund, Status = CASE WHEN Status = 3 THEN 2 ELSE Status END, GeneratedAt = CASE WHEN Status = 3 THEN NULL ELSE GeneratedAt END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT TRANSACTION;

    SELECT RowVersion FROM fin.TaxReturn WHERE Id = @Id;
END;
