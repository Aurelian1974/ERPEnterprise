CREATE OR ALTER PROCEDURE purch.usp_RfqAward_Save
    @CompanyId int,
    @RfqId     bigint,
    @Awards    nvarchar(max),
    @AwardedValueRon   decimal(19,4) = NULL,
    @IncumbentValueRon decimal(19,4) = NULL,
    @UserId    int
AS
BEGIN
    -- Atribuirea (02.04 A2 3.5.1, 4.5 pasul 3): instantaneul se rescrie cat timp nicio comanda nu a fost generata din el (53118); liniile atribuite devin
    -- Acceptate, restul Respinse; ofertele cu cel putin o linie acceptata devin Acceptate, celelalte Respinse; cererea devine Atribuita.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    DECLARE @Status tinyint = (SELECT [Status] FROM purch.Rfq WITH (UPDLOCK, HOLDLOCK) WHERE Id = @RfqId AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'Cererea de ofertă nu există.', 1;
    IF @Status NOT IN (3, 5)
        THROW 53102, N'Atribuirea se face pe o cerere trimisă sau deja atribuită.', 1;
    IF EXISTS (SELECT 1 FROM core.DocumentLink AS d JOIN purch.SupplierQuotation AS q ON q.Id = d.SourceDocumentId
               WHERE d.SourceDocumentType = 'Purchasing.SupplierQuotation' AND d.ConsumptionGroup = 'ORDER' AND d.State IN (1, 2) AND q.RfqId = @RfqId)
        THROW 53118, N'Din atribuire s-a generat deja o comandă.', 1;

    DELETE FROM purch.RfqAward WHERE RfqId = @RfqId;
    INSERT INTO purch.RfqAward (RfqId, RfqLineId, QuotationLineId, AwardedQty, ComparablePriceRon, BestComparablePriceRon, BestQuotationLineId, QuotesReceived, IsBest,
        Reason, DecidedBy)
    SELECT @RfqId, RfqLineId, QuotationLineId, AwardedQty, ComparablePriceRon, BestComparablePriceRon, BestQuotationLineId, QuotesReceived, IsBest,
           NULLIF(LTRIM(RTRIM(Reason)), N''), @UserId
    FROM OPENJSON(@Awards) WITH (RfqLineId bigint, QuotationLineId bigint, AwardedQty decimal(19,6), ComparablePriceRon decimal(19,6),
        BestComparablePriceRon decimal(19,6), BestQuotationLineId bigint, QuotesReceived tinyint, IsBest bit, Reason nvarchar(500));

    IF EXISTS (SELECT 1 FROM purch.RfqAward AS a JOIN purch.SupplierQuotationLine AS l ON l.Id = a.QuotationLineId
               JOIN purch.SupplierQuotation AS q ON q.Id = l.QuotationId
               WHERE a.RfqId = @RfqId AND (q.RfqId <> @RfqId OR l.RfqLineId <> a.RfqLineId OR q.[Status] NOT IN (3, 5, 6)))
        THROW 53102, N'O linie atribuită nu aparține unei oferte active a cererii.', 1;

    UPDATE l SET Decision = CASE WHEN EXISTS (SELECT 1 FROM purch.RfqAward AS a WHERE a.QuotationLineId = l.Id) THEN 1 ELSE 2 END
    FROM purch.SupplierQuotationLine AS l JOIN purch.SupplierQuotation AS q ON q.Id = l.QuotationId
    WHERE q.RfqId = @RfqId AND q.[Status] IN (3, 5, 6);

    UPDATE q SET [Status] = CASE WHEN EXISTS (SELECT 1 FROM purch.SupplierQuotationLine AS l WHERE l.QuotationId = q.Id AND l.Decision = 1) THEN 5 ELSE 6 END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM purch.SupplierQuotation AS q
    WHERE q.RfqId = @RfqId AND q.[Status] IN (3, 5, 6);

    UPDATE purch.Rfq SET [Status] = 5, AwardedAt = SYSUTCDATETIME(), AwardedBy = @UserId, AwardedValueRon = @AwardedValueRon, IncumbentValueRon = @IncumbentValueRon, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @RfqId;
    COMMIT;
END;
GO
