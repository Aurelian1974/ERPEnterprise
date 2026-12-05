CREATE OR ALTER PROCEDURE sales.usp_Return_SetCredit
    @CompanyId    int,
    @Id           bigint,
    @CreditNoteId bigint = NULL,
    @Close        bit,
    @UserId       int
AS
BEGIN
    -- Legatura returului cu nota lui de credit (02.03, V6 3.1): nota in ciorna se retine pe retur (@Close = 0; goala la stergerea ciornei); la validarea
    -- notei sau cand returul nu are nimic de creditat (marfa nefacturata, V6 regula 6), returul verificat trece in Inchis (@Close = 1). Returul neverificat
    -- nu se inchide (52711). Intoarce versiunea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM sales.CustomerReturn WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 52020, N'Returul nu există în firmă.', 1;
    IF @Status NOT IN (4, 5)
        THROW 52711, N'Returul are linii fără decizie de calitate; nota de credit se emite după decizii.', 1;

    UPDATE sales.CustomerReturn
    SET CreditNoteId = @CreditNoteId, [Status] = CASE WHEN @Close = 1 THEN 4 ELSE [Status] END,
        ClosedAt = CASE WHEN @Close = 1 AND ClosedAt IS NULL THEN SYSUTCDATETIME() ELSE ClosedAt END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT RowVersion FROM sales.CustomerReturn WHERE Id = @Id;
END;
