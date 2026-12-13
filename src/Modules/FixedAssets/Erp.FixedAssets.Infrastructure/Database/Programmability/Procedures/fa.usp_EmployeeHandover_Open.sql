CREATE OR ALTER PROCEDURE fa.usp_EmployeeHandover_Open
    @CompanyId            int,
    @UserId               int,
    @EmployeeId           int,
    @Number               nvarchar(30),
    @OpenedOn             date,
    @LeaveDate            date,
    @SuccessorEmployeeId  int = NULL,
    @Notes                nvarchar(500) = NULL
AS
BEGIN
    -- Deschiderea predarii la plecare (02.15 M6 3.5; pasul M6.6), manual: pozitiile sunt mijloacele fixe active cu persoana responsabila acum
    -- (fa.AssetPlacement curent) si obiectele de inventar cu cantitate in folosinta ei, din jurnal. 65761 predare deschisa deja, 65756 persoana sau
    -- succesorul din alta firma ori data plecarii inaintea deschiderii. Pasul M7.7b: si bunurile tertilor active in grija persoanei (valoarea declarata).
    -- Pozitiile le scrie fa.usp_EmployeeHandover_AddItems (aceeasi regula la adaugarea bunurilor primite dupa deschidere).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Employee WHERE Id = @EmployeeId AND CompanyId = @CompanyId)
       OR (@SuccessorEmployeeId IS NOT NULL AND (@SuccessorEmployeeId = @EmployeeId
           OR NOT EXISTS (SELECT 1 FROM core.Employee WHERE Id = @SuccessorEmployeeId AND CompanyId = @CompanyId AND IsActive = 1)))
        THROW 65756, N'Persoana sau succesorul nu sunt angajați ai firmei curente.', 1;
    IF @LeaveDate < @OpenedOn
        THROW 65756, N'Data plecării este înaintea deschiderii predării.', 1;
    IF EXISTS (SELECT 1 FROM fa.EmployeeHandover WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND EmployeeId = @EmployeeId AND Status = 1)
        THROW 65761, N'Persoana are deja o predare la plecare deschisă.', 1;

    INSERT INTO fa.EmployeeHandover (CompanyId, EmployeeId, Number, OpenedOn, LeaveDate, SuccessorEmployeeId, Notes, CreatedBy)
    VALUES (@CompanyId, @EmployeeId, @Number, @OpenedOn, @LeaveDate, @SuccessorEmployeeId, NULLIF(LTRIM(RTRIM(@Notes)), N''), @UserId);
    DECLARE @Id bigint = SCOPE_IDENTITY();

    EXEC fa.usp_EmployeeHandover_AddItems @CompanyId = @CompanyId, @Id = @Id, @EmployeeId = @EmployeeId;

    SELECT Id, RowVersion FROM fa.EmployeeHandover WHERE Id = @Id;
END;
