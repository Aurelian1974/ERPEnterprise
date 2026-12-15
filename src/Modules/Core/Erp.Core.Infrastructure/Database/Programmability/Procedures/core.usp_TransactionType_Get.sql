CREATE OR ALTER PROCEDURE core.usp_TransactionType_Get
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- O tranzactie cu sursele ei (02.01, 3.6.1); doua seturi de rezultate. Fara rand, tranzactia nu exista; tranzactiile comune (fara firma) se vad din orice firma, ale altei firme nu.
    SET NOCOUNT ON;

    SELECT t.Id, t.CompanyId, t.Module, t.DocumentType, t.Behavior, t.Code, t.Name, t.Mode, t.ConsumptionGroup, t.OverTolerancePct,
           t.LimitsConsumption, t.AllowManualLines, t.AllowCostCenter, t.PostingFlags, t.DefaultsJson, t.IsActive,
           CAST(0 AS bit) AS IsDefault
    FROM core.TransactionType AS t
    WHERE t.Id = @Id AND (t.CompanyId IS NULL OR t.CompanyId = @CompanyId);

    SELECT s.SourceDocumentType, s.IsPrimary, s.[Level], s.Measure, s.AllowedStatuses, s.FilterCode, s.IsRequired
    FROM core.TransactionTypeSource AS s
    WHERE s.TransactionTypeId = @Id AND EXISTS (SELECT 1 FROM core.TransactionType AS t WHERE t.Id = @Id AND (t.CompanyId IS NULL OR t.CompanyId = @CompanyId))
    ORDER BY s.IsPrimary DESC, s.SourceDocumentType;
END;
