CREATE OR ALTER PROCEDURE fin.usp_TaxObligation_Unpay
    @CompanyId     int,
    @DocumentType  varchar(50) = NULL,
    @DocumentId    int
AS
BEGIN
    -- Stornarea unei plati (DocumentTrezorerieStornat, C4.2b): platile obligatiilor facute cu documentul se marcheaza stornate, iar obligatia
    -- redevine deschisa, cu suma planificata in prognoza (F5) reactivata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    DECLARE @Ids TABLE (Id int PRIMARY KEY);
    UPDATE fin.TaxObligationPayment SET ReversedAt = SYSUTCDATETIME()
    OUTPUT inserted.ObligationId INTO @Ids (Id)
    WHERE CompanyId = @CompanyId AND DocumentId = @DocumentId AND (@DocumentType IS NULL OR DocumentType = @DocumentType) AND ReversedAt IS NULL;
    DECLARE @Id int = (SELECT MIN(Id) FROM @Ids);
    WHILE @Id IS NOT NULL
    BEGIN
        EXEC fin.usp_TaxObligation_Refresh @Id = @Id;
        SET @Id = (SELECT MIN(Id) FROM @Ids WHERE Id > @Id);
    END;
    COMMIT TRANSACTION;
END;
