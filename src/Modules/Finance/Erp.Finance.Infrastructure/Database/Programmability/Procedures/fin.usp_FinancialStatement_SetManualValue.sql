CREATE OR ALTER PROCEDURE fin.usp_FinancialStatement_SetManualValue
    @CompanyId    int,
    @Year         smallint,
    @Kind         tinyint,
    @ElementCode  varchar(20),
    @Amount       decimal(19,2) = NULL,
    @Reason       nvarchar(500) = NULL,
    @UserId       int
AS
BEGIN
    -- Datele informative fara sursa contabila (C5 3.6, decizia 2; C5.2b): valoarea unui element F30, cu motiv; fara suma, elementul se sterge.
    -- Fisierul generat nu mai corespunde: situatiile revin in Ciorna. Depuse nu se mai modifica (51978).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Id int, @Status tinyint;
    SELECT @Id = Id, @Status = Status FROM fin.FinancialStatement WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND Year = @Year AND Kind = @Kind;
    IF @Id IS NULL
        THROW 51971, N'Situațiile financiare nu sunt calculate.', 1;
    IF @Status = 4
        THROW 51978, N'Situațiile financiare au fost depuse; nu se mai modifică.', 1;
    IF @Amount IS NULL
        DELETE FROM fin.FinancialStatementManualValue WHERE StatementId = @Id AND ElementCode = @ElementCode;
    ELSE IF EXISTS (SELECT 1 FROM fin.FinancialStatementManualValue WHERE StatementId = @Id AND ElementCode = @ElementCode)
        UPDATE fin.FinancialStatementManualValue SET Amount = @Amount, Reason = @Reason, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE StatementId = @Id AND ElementCode = @ElementCode;
    ELSE
        INSERT INTO fin.FinancialStatementManualValue (StatementId, ElementCode, Amount, Reason, ModifiedAt, ModifiedBy)
        VALUES (@Id, @ElementCode, @Amount, @Reason, SYSUTCDATETIME(), @UserId);
    UPDATE fin.FinancialStatement SET Status = 1, GeneratedAt = NULL, FileContent = NULL, FileName = NULL WHERE Id = @Id AND Status <> 1;
    COMMIT;
    SELECT RowVersion FROM fin.FinancialStatement WHERE Id = @Id;
END;
