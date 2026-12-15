CREATE OR ALTER PROCEDURE core.usp_TransactionType_ListForUser
    @CompanyId    int,
    @UserId       int,
    @DocumentType varchar(40)
AS
BEGIN
    -- Tranzactiile active pe care utilizatorul le poate folosi pe un tip de document, in firma curenta (02.01, 3.6.1 „Drepturi”):
    -- reuniunea tranzactiilor rolurilor lui; o tranzactie fara randuri de drepturi e a tuturor; ADMIN le vede pe toate.
    -- Implicita e cea a primului rol, in ordinea atribuirilor (Id).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Roles TABLE (AssignmentId int NOT NULL, RoleId int NOT NULL, IsAdmin bit NOT NULL);
    INSERT INTO @Roles (AssignmentId, RoleId, IsAdmin)
    SELECT a.Id, a.RoleId, CASE WHEN r.Code = N'ADMIN' THEN 1 ELSE 0 END
    FROM core.UserRoleAssignment AS a
    JOIN core.Role AS r ON r.Id = a.RoleId
    WHERE a.UserId = @UserId AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId);

    DECLARE @IsAdmin bit = CASE WHEN EXISTS (SELECT 1 FROM @Roles WHERE IsAdmin = 1) THEN 1 ELSE 0 END;

    DECLARE @Visible TABLE (Id int NOT NULL PRIMARY KEY);
    INSERT INTO @Visible (Id)
    SELECT t.Id
    FROM core.TransactionType AS t
    WHERE t.DocumentType = @DocumentType AND t.IsActive = 1 AND (t.CompanyId IS NULL OR t.CompanyId = @CompanyId)
      AND (@IsAdmin = 1
           OR NOT EXISTS (SELECT 1 FROM core.TransactionTypeRole AS tr WHERE tr.TransactionTypeId = t.Id)
           OR EXISTS (SELECT 1 FROM core.TransactionTypeRole AS tr JOIN @Roles AS ur ON ur.RoleId = tr.RoleId WHERE tr.TransactionTypeId = t.Id));

    DECLARE @DefaultId int = (
        SELECT TOP (1) tr.TransactionTypeId
        FROM @Roles AS ur
        JOIN core.TransactionTypeRole AS tr ON tr.RoleId = ur.RoleId AND tr.IsDefault = 1
        JOIN @Visible AS v ON v.Id = tr.TransactionTypeId
        ORDER BY ur.AssignmentId, tr.TransactionTypeId);

    SELECT t.Id, t.CompanyId, t.Module, t.DocumentType, t.Behavior, t.Code, t.Name, t.Mode, t.ConsumptionGroup, t.OverTolerancePct,
           t.LimitsConsumption, t.AllowManualLines, t.AllowCostCenter, t.PostingFlags, t.DefaultsJson, t.IsActive,
           CAST(CASE WHEN t.Id = @DefaultId THEN 1 ELSE 0 END AS bit) AS IsDefault
    FROM core.TransactionType AS t
    JOIN @Visible AS v ON v.Id = t.Id
    ORDER BY t.SortOrder, t.Code;
END;
