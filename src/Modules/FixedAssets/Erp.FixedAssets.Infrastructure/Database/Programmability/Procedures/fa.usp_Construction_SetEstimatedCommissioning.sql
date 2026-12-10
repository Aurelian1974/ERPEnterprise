CREATE OR ALTER PROCEDURE fa.usp_Construction_SetEstimatedCommissioning
    @CompanyId                   int,
    @UserId                      int,
    @Id                          bigint,
    @EstimatedCommissioningDate  date NULL
AS
BEGIN
    -- Data PIF estimata a investitiei in curs (02.15 M3 3.7; pasul M3.8), folosita numai de proiectie; nu schimba documentele investitiei.
    -- Investitia trebuie sa fie deschisa (activa sau decontata partial).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint;
    SELECT @Status = Status FROM fa.ConstructionInProgress WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Investiția nu există în firma curentă.', 1;
    IF @Status NOT IN (1, 2)
        THROW 65120, N'Investiția nu mai este deschisă.', 1;

    UPDATE fa.ConstructionInProgress
    SET EstimatedCommissioningDate = @EstimatedCommissioningDate, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
END;
