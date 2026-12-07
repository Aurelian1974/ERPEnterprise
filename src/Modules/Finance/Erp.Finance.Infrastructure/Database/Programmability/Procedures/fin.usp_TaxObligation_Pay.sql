CREATE OR ALTER PROCEDURE fin.usp_TaxObligation_Pay
    @CompanyId     int,
    @Id            int,
    @DocumentType  varchar(50),
    @DocumentId    int,
    @Amount        decimal(19,2),
    @PaymentDate   date
AS
BEGIN
    -- Plata unei obligatii fiscale (C4 3.7, C4.2b): linia platii cu referinta TAX:<obligatie>. O plata se retine o singura data pe document;
    -- obligatia e stinsa cand platile nestornate ajung la suma ei (data ultimei plati), iar suma planificata din prognoza (F5) se dezactiveaza.
    -- O obligatie a altei firme sau inexistenta se ignora (referinta tastata gresit nu opreste plata).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM fin.TaxObligation WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId) AND @Amount > 0
        AND NOT EXISTS (SELECT 1 FROM fin.TaxObligationPayment WHERE ObligationId = @Id AND DocumentType = @DocumentType AND DocumentId = @DocumentId)
    BEGIN
        INSERT INTO fin.TaxObligationPayment (CompanyId, ObligationId, DocumentType, DocumentId, Amount, PaymentDate)
        VALUES (@CompanyId, @Id, @DocumentType, @DocumentId, @Amount, @PaymentDate);
        EXEC fin.usp_TaxObligation_Refresh @Id = @Id;
    END;
    COMMIT TRANSACTION;
END;
