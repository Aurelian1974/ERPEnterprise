CREATE OR ALTER PROCEDURE core.usp_TransactionType_Get
    @Id int
AS
BEGIN
    -- SP-25, exceptie: intoarce si tranzactia altei firme, cu firma ei: validarea generarii o refuza cu 50041 (02.01, 3.6.5), cod pe care filtrul pe firma l-ar inlocui cu 404; apelantii cu tranzactia din cerere compara firma (GetForCompanyAsync).
    -- O tranzactie cu sursele ei (02.01, 3.6.1); doua seturi de rezultate. Fara rand, tranzactia nu exista.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT t.Id, t.CompanyId, t.Module, t.DocumentType, t.Behavior, t.Code, t.Name, t.Mode, t.ConsumptionGroup, t.OverTolerancePct,
           t.LimitsConsumption, t.AllowManualLines, t.AllowCostCenter, t.PostingFlags, t.DefaultsJson, t.IsActive,
           CAST(0 AS bit) AS IsDefault
    FROM core.TransactionType AS t
    WHERE t.Id = @Id;

    SELECT s.SourceDocumentType, s.IsPrimary, s.[Level], s.Measure, s.AllowedStatuses, s.FilterCode, s.IsRequired
    FROM core.TransactionTypeSource AS s
    WHERE s.TransactionTypeId = @Id
    ORDER BY s.IsPrimary DESC, s.SourceDocumentType;
END;
