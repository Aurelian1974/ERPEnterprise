CREATE OR ALTER PROCEDURE core.usp_TransactionType_List
    @CompanyId int
AS
BEGIN
    -- Configurare › Documente › Tranzactii (02.01, 3.6; a1-01): tranzactiile firmei curente si cele pentru toate firmele, cu sursele,
    -- drepturile pe roluri si numarul documentelor legate create cu ele (folosirea). Patru seturi de rezultate: tranzactii, surse,
    -- roluri ale tranzactiilor, roluri disponibile.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT t.Id, t.CompanyId, c.Name AS CompanyName, t.Module, t.DocumentType, t.Behavior, t.Code, t.Name, t.Mode, t.ConsumptionGroup,
           t.OverTolerancePct, t.LimitsConsumption, t.AllowManualLines, t.AllowCostCenter, t.PostingFlags, t.DefaultsJson, t.Description,
           t.IsSystem, t.IsActive, t.SortOrder, t.CopiedFromId, f.Code AS CopiedFromCode,
           (SELECT COUNT(DISTINCT CONCAT(l.DestDocumentType, N':', l.DestDocumentId)) FROM core.DocumentLink AS l
            WHERE l.TransactionTypeId = t.Id) AS LinkedDocuments,
           t.CreatedAt, t.ModifiedAt, t.RowVersion
    FROM core.TransactionType AS t
    LEFT JOIN core.Company AS c ON c.Id = t.CompanyId
    LEFT JOIN core.TransactionType AS f ON f.Id = t.CopiedFromId
    WHERE t.CompanyId IS NULL OR t.CompanyId = @CompanyId
    ORDER BY t.Module, t.DocumentType, t.SortOrder, t.Code;

    SELECT s.TransactionTypeId, s.SourceDocumentType, s.IsPrimary, s.[Level], s.Measure, s.AllowedStatuses, s.FilterCode, s.IsRequired
    FROM core.TransactionTypeSource AS s
    JOIN core.TransactionType AS t ON t.Id = s.TransactionTypeId
    WHERE t.CompanyId IS NULL OR t.CompanyId = @CompanyId
    ORDER BY s.TransactionTypeId, s.IsPrimary DESC, s.SourceDocumentType;

    SELECT r.TransactionTypeId, r.RoleId, r.IsDefault
    FROM core.TransactionTypeRole AS r
    JOIN core.TransactionType AS t ON t.Id = r.TransactionTypeId
    WHERE t.CompanyId IS NULL OR t.CompanyId = @CompanyId
    ORDER BY r.TransactionTypeId, r.RoleId;

    SELECT Id, Code, Name FROM core.Role ORDER BY Name;
END;
