CREATE OR ALTER PROCEDURE purch.usp_Rfq_Send
    @CompanyId int,
    @Id        bigint,
    @Number    nvarchar(30) = NULL,
    @Today     date,
    @UserId    int
AS
BEGIN
    -- Trimiterea cererii de oferta (02.04 A2 3.4, 4.4 pasul 2): numarul CO la prima trimitere, furnizorii „De trimis” trec in „Trimisa”. Fara linii sau furnizori:
    -- 53110; termenul in trecut sau dupa livrare: 53117; furnizor blocat: 53010. Intoarce furnizorii trimisi acum (pentru Excel si email).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Due date, @Delivery date, @Existing nvarchar(30);
    SELECT @Status = [Status], @Due = ResponseDueAt, @Delivery = DeliveryDate, @Existing = Number
    FROM purch.Rfq WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Cererea de ofertă nu există.', 1;
    IF @Status NOT IN (1, 3)
        THROW 53102, N'Cererea de ofertă nu mai poate fi trimisă.', 1;
    IF NOT EXISTS (SELECT 1 FROM purch.RfqLine WHERE RfqId = @Id) OR NOT EXISTS (SELECT 1 FROM purch.RfqSupplier WHERE RfqId = @Id)
        THROW 53110, N'Cererea nu are linii sau furnizori invitați.', 1;
    IF NOT EXISTS (SELECT 1 FROM purch.RfqSupplier WHERE RfqId = @Id AND [Status] = 1)
        THROW 53110, N'Toți furnizorii invitați au primit deja cererea.', 1;
    IF @Status = 1 AND (@Due < @Today OR @Due > ISNULL(@Delivery, @Due))
        THROW 53117, N'Termenul de răspuns e în trecut sau după data de livrare dorită.', 1;
    IF EXISTS (SELECT 1 FROM purch.RfqSupplier AS s JOIN purch.SupplierTerms AS t ON t.CompanyId = @CompanyId AND t.PartnerId = s.PartnerId AND t.IsBlocked = 1
               WHERE s.RfqId = @Id AND s.[Status] = 1)
        THROW 53010, N'Un furnizor invitat este blocat.', 1;
    IF @Existing IS NULL AND @Number IS NULL
        THROW 53110, N'Cererea trimisă prima dată are nevoie de număr.', 1;

    UPDATE purch.Rfq
    SET Number = ISNULL(Number, @Number), [Status] = 3, SentAt = ISNULL(SentAt, SYSUTCDATETIME()), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    DECLARE @Sent TABLE (Id bigint PRIMARY KEY);
    UPDATE purch.RfqSupplier SET [Status] = 2, SentAt = SYSUTCDATETIME()
    OUTPUT inserted.Id INTO @Sent
    WHERE RfqId = @Id AND [Status] = 1;
    COMMIT;

    SELECT s.Id AS RfqSupplierId, s.PartnerId, p.Name AS PartnerName, s.ContactEmail, s.[Language]
    FROM purch.RfqSupplier AS s JOIN @Sent AS x ON x.Id = s.Id JOIN core.Partner AS p ON p.Id = s.PartnerId
    ORDER BY p.Name;
END;
GO
