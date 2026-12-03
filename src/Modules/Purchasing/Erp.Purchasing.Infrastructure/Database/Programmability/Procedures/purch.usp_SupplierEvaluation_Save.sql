CREATE OR ALTER PROCEDURE purch.usp_SupplierEvaluation_Save
    @CompanyId        int,
    @Id               bigint,
    @Criteria         nvarchar(max),
    @Actions          nvarchar(max),
    @ManualScore      decimal(9,2) = NULL,
    @FinalScore       decimal(9,2) = NULL,
    @FinalClass       tinyint,
    @ProposedDecision tinyint = NULL,
    @Decision         tinyint = NULL,
    @DecisionReason   nvarchar(500) = NULL,
    @RowVersion       binary(8) = NULL,
    @UserId           int
AS
BEGIN
    -- Notarea criteriilor, decizia si planul de actiuni (02.04 A7 3.3), doar in ciorna (53807); scorurile le calculeaza aplicatia.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    UPDATE purch.SupplierEvaluation
    SET ManualScore = @ManualScore, FinalScore = @FinalScore, FinalClass = @FinalClass, ProposedDecision = @ProposedDecision, Decision = @Decision,
        DecisionReason = NULLIF(LTRIM(RTRIM(@DecisionReason)), N''), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND CompanyId = @CompanyId AND [Status] = 1 AND (@RowVersion IS NULL OR RowVersion = @RowVersion);
    IF @@ROWCOUNT = 0
        THROW 53807, N'Evaluarea nu există, nu mai e în ciornă sau a fost modificată de alt utilizator.', 1;

    UPDATE c SET Rating = x.Rating, Notes = NULLIF(LTRIM(RTRIM(x.Notes)), N''), ExpiresOn = x.ExpiresOn
    FROM purch.SupplierEvaluationCriterion AS c
    JOIN OPENJSON(@Criteria) WITH (CriterionId int, Rating tinyint, Notes nvarchar(500), ExpiresOn date) AS x ON x.CriterionId = c.CriterionId
    WHERE c.EvaluationId = @Id;

    DELETE FROM purch.SupplierEvaluationAction WHERE EvaluationId = @Id;
    INSERT INTO purch.SupplierEvaluationAction (EvaluationId, Description, ResponsibleSide, Responsible, DueDate, [Status])
    SELECT @Id, Description, ResponsibleSide, NULLIF(LTRIM(RTRIM(Responsible)), N''), DueDate, ISNULL([Status], 1)
    FROM OPENJSON(@Actions) WITH (Description nvarchar(500), ResponsibleSide tinyint, Responsible nvarchar(200), DueDate date, [Status] tinyint);
    COMMIT;
END;
GO
