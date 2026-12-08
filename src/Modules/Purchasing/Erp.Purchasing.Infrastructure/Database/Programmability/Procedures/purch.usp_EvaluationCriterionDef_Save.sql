CREATE OR ALTER PROCEDURE purch.usp_EvaluationCriterionDef_Save
    @CompanyId int,
    @Criteria  nvarchar(max)
AS
BEGIN
    -- Lista completa a criteriilor manuale (02.04 A7 3.3, SaveEvaluationCriteria): @Criteria = [{Id, Code, Name, IsRequired, HasExpiry, SortOrder, IsActive}].
    -- Randurile cu Id se actualizeaza, cele fara Id se adauga; un criteriu nu se sterge (evaluarile il pastreaza), lipsa lui din lista il dezactiveaza. Codul
    -- unui criteriu existent nu se schimba. Cod repetat: 53811; Id strain firmei: 53015. Evaluarile deja create isi pastreaza criteriile; cele noi le iau pe cele active.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Rows TABLE (Id int NULL, Code varchar(30) COLLATE DATABASE_DEFAULT NOT NULL, Name nvarchar(200) COLLATE DATABASE_DEFAULT NOT NULL, IsRequired bit NOT NULL,
        HasExpiry bit NOT NULL, SortOrder smallint NOT NULL, IsActive bit NOT NULL);
    INSERT INTO @Rows (Id, Code, Name, IsRequired, HasExpiry, SortOrder, IsActive)
    SELECT Id, UPPER(LTRIM(RTRIM(Code))), LTRIM(RTRIM(Name)), ISNULL(IsRequired, 1), ISNULL(HasExpiry, 0), ISNULL(SortOrder, 0), ISNULL(IsActive, 1)
    FROM OPENJSON(@Criteria) WITH (Id int, Code varchar(30), Name nvarchar(200), IsRequired bit, HasExpiry bit, SortOrder smallint, IsActive bit);

    IF EXISTS (SELECT 1 FROM @Rows WHERE Code = '' OR Name = '')
        THROW 53008, N'Fiecare criteriu are cod și nume.', 1;

    IF EXISTS (SELECT 1 FROM @Rows AS r WHERE r.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM purch.EvaluationCriterionDef AS d WHERE d.Id = r.Id AND d.CompanyId = @CompanyId))
        THROW 53015, N'Un criteriu din listă nu aparține firmei.', 1;

    -- Codul ramane al criteriului existent; duplicatele se cauta pe codul final (existent sau nou).
    UPDATE r SET Code = d.Code FROM @Rows AS r JOIN purch.EvaluationCriterionDef AS d ON d.Id = r.Id;
    IF EXISTS (SELECT Code FROM @Rows GROUP BY Code HAVING COUNT(*) > 1)
       OR EXISTS (SELECT 1 FROM @Rows AS r JOIN purch.EvaluationCriterionDef AS d ON d.CompanyId = @CompanyId AND d.Code = r.Code
                  WHERE r.Id IS NULL OR r.Id <> d.Id)
        THROW 53811, N'Codul unui criteriu de evaluare apare de două ori.', 1;

    BEGIN TRANSACTION;
    UPDATE d SET Name = r.Name, IsRequired = r.IsRequired, HasExpiry = r.HasExpiry, SortOrder = r.SortOrder, IsActive = r.IsActive
    FROM purch.EvaluationCriterionDef AS d JOIN @Rows AS r ON r.Id = d.Id;

    UPDATE d SET IsActive = 0
    FROM purch.EvaluationCriterionDef AS d
    WHERE d.CompanyId = @CompanyId AND d.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM @Rows AS r WHERE r.Id = d.Id);

    INSERT INTO purch.EvaluationCriterionDef (CompanyId, Code, Name, IsRequired, HasExpiry, SortOrder, IsActive)
    SELECT @CompanyId, Code, Name, IsRequired, HasExpiry, SortOrder, IsActive FROM @Rows WHERE Id IS NULL;
    COMMIT;

    SELECT COUNT(*) FROM purch.EvaluationCriterionDef WHERE CompanyId = @CompanyId AND IsActive = 1;
END;
GO
