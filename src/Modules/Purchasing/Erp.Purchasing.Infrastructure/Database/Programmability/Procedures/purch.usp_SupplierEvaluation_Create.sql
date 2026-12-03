CREATE OR ALTER PROCEDURE purch.usp_SupplierEvaluation_Create
    @CompanyId  int,
    @CampaignId int = NULL,
    @PartnerId  int,
    @PeriodFrom date,
    @PeriodTo   date,
    @Indicators nvarchar(max),
    @UserId     int
AS
BEGIN
    -- Evaluarea in ciorna (02.04 A7 3.3) cu indicatorii copiati si criteriile active ale firmei (livrate la prima evaluare). Achizitorul e cel al furnizorului
    -- (SupplierTerms.BuyerUserId). A doua evaluare activa pe acelasi furnizor si aceeasi perioada: 53802.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId AND IsSupplier = 1)
        THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;

    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM purch.SupplierEvaluation WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND PeriodFrom = @PeriodFrom
               AND PeriodTo = @PeriodTo AND [Status] IN (1, 2, 3))
        THROW 53802, N'Furnizorul are deja o evaluare activă pe această perioadă.', 1;

    IF NOT EXISTS (SELECT 1 FROM purch.EvaluationCriterionDef WHERE CompanyId = @CompanyId)
        INSERT INTO purch.EvaluationCriterionDef (CompanyId, Code, Name, IsRequired, HasExpiry, SortOrder) VALUES
            (@CompanyId, 'CERTIFICATES', N'Certificări valabile (ISO 9001, siguranța alimentară etc.)', 1, 1, 1),
            (@CompanyId, 'COMMUNICATION', N'Comunicare și suport', 1, 0, 2),
            (@CompanyId, 'COMMERCIAL', N'Condiții comerciale', 1, 0, 3),
            (@CompanyId, 'FLEXIBILITY', N'Flexibilitate', 1, 0, 4),
            (@CompanyId, 'COMPLIANCE_DOCS', N'Documente de conformitate', 1, 0, 5);

    INSERT INTO purch.SupplierEvaluation (CompanyId, CampaignId, PartnerId, BuyerUserId, PeriodFrom, PeriodTo, Deliveries, OtdPct, InFullPct, OtifPct, QualityIssuePct,
        PriceDeviationPct, InvoiceMatchPct, RfqResponsePct, ActualLeadTimeDays, SpendRon, CalculatedScore, CalculatedClass, CreatedBy)
    SELECT @CompanyId, @CampaignId, @PartnerId, (SELECT BuyerUserId FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId), @PeriodFrom, @PeriodTo,
           i.Deliveries, i.OtdPct, i.InFullPct, i.OtifPct, i.QualityIssuePct, i.PriceDeviationPct, i.InvoiceMatchPct, i.RfqResponsePct, i.ActualLeadTimeDays, i.SpendRon,
           i.CalculatedScore, i.CalculatedClass, @UserId
    FROM OPENJSON(@Indicators) WITH (Deliveries int, OtdPct decimal(9,2), InFullPct decimal(9,2), OtifPct decimal(9,2), QualityIssuePct decimal(9,4),
        PriceDeviationPct decimal(9,4), InvoiceMatchPct decimal(9,2), RfqResponsePct decimal(9,2), ActualLeadTimeDays decimal(9,2), SpendRon decimal(19,4),
        CalculatedScore decimal(9,2), CalculatedClass tinyint) AS i;
    DECLARE @Id bigint = SCOPE_IDENTITY();

    INSERT INTO purch.SupplierEvaluationCriterion (EvaluationId, CriterionId)
    SELECT @Id, Id FROM purch.EvaluationCriterionDef WHERE CompanyId = @CompanyId AND IsActive = 1;
    COMMIT;

    SELECT @Id;
END;
GO
