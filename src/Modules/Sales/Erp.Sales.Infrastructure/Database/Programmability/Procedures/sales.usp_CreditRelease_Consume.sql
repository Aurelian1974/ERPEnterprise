CREATE OR ALTER PROCEDURE sales.usp_CreditRelease_Consume
    @CompanyId    int,
    @PartnerId    int,
    @DocumentType varchar(50),
    @DocumentId   bigint,
    @Amount       decimal(19,4),
    @Now          datetime2(0),
    @Consume      bit
AS
BEGIN
    -- Gaseste (si, cu @Consume = 1, consuma) deblocarea care acopera documentul (02.03, V1 4.3): intai cea data pentru documentul insusi, apoi cea pe
    -- client, cu suma cel putin cat valoarea documentului, valabila acum, neconsumata si nerevocata; cea mai apropiata de expirare intai.
    -- Consumul se face in tranzactia documentului, cu UPDLOCK pe rand (SP-03). Intoarce Id-ul sau NULL.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Id bigint;
    SELECT TOP (1) @Id = Id
    FROM sales.CreditRelease WITH (UPDLOCK, ROWLOCK)
    WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND ConsumedAt IS NULL AND RevokedAt IS NULL AND ValidUntil >= @Now AND Amount >= @Amount
      AND (DocumentType IS NULL OR (DocumentType = @DocumentType AND DocumentId = @DocumentId))
    ORDER BY CASE WHEN DocumentType IS NULL THEN 1 ELSE 0 END, ValidUntil, Id;

    IF @Id IS NOT NULL AND @Consume = 1
        UPDATE sales.CreditRelease SET ConsumedAt = SYSUTCDATETIME(), ConsumedDocumentType = @DocumentType, ConsumedDocumentId = @DocumentId WHERE Id = @Id;

    SELECT @Id AS Id;
END;
