CREATE OR ALTER PROCEDURE core.usp_IdempotencyKey_Purge
    @Before datetime2(3),
    @Take   int
AS
BEGIN
    -- Retentia (02.01, 4.9): un lot de chei de idempotenta create inainte de @Before (durata din Retention.Policy, implicit 24 de ore).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE TOP (@Take) FROM core.IdempotencyKey WHERE CreatedAt < @Before;
    SELECT @@ROWCOUNT AS Deleted;
END;
