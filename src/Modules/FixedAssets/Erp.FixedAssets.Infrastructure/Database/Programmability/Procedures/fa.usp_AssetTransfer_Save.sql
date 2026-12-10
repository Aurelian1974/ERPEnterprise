CREATE OR ALTER PROCEDURE fa.usp_AssetTransfer_Save
    @Id                 bigint = NULL,
    @CompanyId          int,
    @UserId             int,
    @TransactionTypeId  int,
    @DocumentDate       date,
    @ReasonId           int = NULL,
    @FromEmployeeId     int = NULL,
    @ToEmployeeId       int = NULL,
    @Notes              nvarchar(1000) = NULL,
    @RowVersion         binary(8) = NULL,
    @Lines              fa.AssetTransferLineList READONLY
AS
BEGIN
    -- Ciorna bonului de miscare (02.15 M4 3.1), in tranzactia aplicatiei (SP-03): antetul si liniile (fisa si locul nou), inlocuite la fiecare
    -- salvare. Fisele firmei, numerotate, neiesite (starile 1-4); locul nou cu valorile firmei. 65015 inexistenta, 65016 versiunea, 65401 starea fisei,
    -- 65405 documentul nu e ciorna, 65406 date invalide. Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM @Lines)
        THROW 65406, N'Bonul de mișcare are cel puțin o fișă.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.TransactionType WHERE Id = @TransactionTypeId AND DocumentType = 'FixedAssets.AssetTransfer'
                   AND (CompanyId IS NULL OR CompanyId = @CompanyId))
        THROW 65406, N'Tranzacția aleasă nu creează un bon de mișcare.', 1;
    IF @ReasonId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fa.AssetReason WHERE Id = @ReasonId AND Kind = 7)
        THROW 65406, N'Motivul ales nu este un motiv de mișcare.', 1;
    IF EXISTS (SELECT 1 FROM (VALUES (@FromEmployeeId), (@ToEmployeeId)) AS v (EmployeeId)
               WHERE v.EmployeeId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Employee AS e WHERE e.Id = v.EmployeeId AND e.CompanyId = @CompanyId))
        THROW 65406, N'Predătorul sau primitorul nu este angajat al firmei.', 1;
    IF (SELECT COUNT(DISTINCT AssetId) FROM @Lines) <> (SELECT COUNT(*) FROM @Lines)
        THROW 65406, N'O fișă apare de două ori în bon.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS l WHERE NOT EXISTS (SELECT 1 FROM fa.Asset AS a WHERE a.Id = l.AssetId AND a.CompanyId = @CompanyId))
        THROW 65015, N'O fișă aleasă nu există în firma curentă.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS l JOIN fa.Asset AS a ON a.Id = l.AssetId WHERE a.Status NOT IN (1, 2, 3, 4))
        THROW 65401, N'Se mută numai fișele în curs de punere în funcțiune, în funcțiune, în conservare sau amortizate complet.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS l
               WHERE (l.LocationId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Location AS x WHERE x.Id = l.LocationId AND x.CompanyId = @CompanyId))
                  OR (l.ResponsibleEmployeeId IS NOT NULL
                      AND NOT EXISTS (SELECT 1 FROM core.Employee AS x WHERE x.Id = l.ResponsibleEmployeeId AND x.CompanyId = @CompanyId))
                  OR (l.CostCenterId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS x WHERE x.Id = l.CostCenterId
                      AND x.CompanyId = @CompanyId AND x.DimensionType = 'COST_CENTER'))
                  OR (l.DepartmentId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS x WHERE x.Id = l.DepartmentId
                      AND x.CompanyId = @CompanyId))
                  OR (l.CustodyId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fa.AssetCustody AS x WHERE x.Id = l.CustodyId AND x.CompanyId = @CompanyId)))
        THROW 65406, N'Locul nou are o locație, un responsabil, un centru de cost, un departament sau o gestiune care nu sunt ale firmei.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.AssetTransfer (CompanyId, TransactionTypeId, DocumentDate, ReasonId, FromEmployeeId, ToEmployeeId, Status, Notes, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @DocumentDate, @ReasonId, @FromEmployeeId, @ToEmployeeId, 1, @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = Status, @Current = RowVersion FROM fa.AssetTransfer WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 65015, N'Bonul de mișcare nu există în firma curentă.', 1;
        IF @Status <> 1
            THROW 65405, N'Bonul de mișcare nu mai este ciornă; nu se mai modifică.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 65016, N'Bonul de mișcare a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

        UPDATE fa.AssetTransfer
        SET DocumentDate = @DocumentDate, ReasonId = @ReasonId, FromEmployeeId = @FromEmployeeId, ToEmployeeId = @ToEmployeeId, Notes = @Notes,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        DELETE FROM fa.AssetTransferLine WHERE AssetTransferId = @Id;
    END

    INSERT INTO fa.AssetTransferLine (AssetTransferId, LineNumber, AssetId, LocationId, ResponsibleEmployeeId, CostCenterId, DepartmentId, CustodyId)
    SELECT @Id, LineNumber, AssetId, LocationId, ResponsibleEmployeeId, CostCenterId, DepartmentId, CustodyId
    FROM @Lines;

    SELECT Id, RowVersion FROM fa.AssetTransfer WHERE Id = @Id;
END;
