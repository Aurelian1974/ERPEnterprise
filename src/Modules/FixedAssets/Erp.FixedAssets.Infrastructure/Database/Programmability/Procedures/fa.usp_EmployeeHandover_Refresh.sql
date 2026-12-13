CREATE OR ALTER PROCEDURE fa.usp_EmployeeHandover_Refresh
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8)
AS
BEGIN
    -- Bunurile primite de persoana dupa deschiderea predarii (02.15 M6 3.5; pasul 5.1): se adauga pe predarea deschisa, fara anulare si redeschidere
    -- (fa.usp_EmployeeHandover_AddItems). 65763 predarea nu e deschisa, 65016 versiunea. Intoarce RowVersion si numarul pozitiilor adaugate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @EmployeeId int;
    SELECT @Status = Status, @Current = RowVersion, @EmployeeId = EmployeeId
    FROM fa.EmployeeHandover WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Predarea la plecare nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65763, N'Predarea la plecare nu mai este deschisă.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Predarea la plecare a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

    DECLARE @Added int;
    EXEC fa.usp_EmployeeHandover_AddItems @CompanyId = @CompanyId, @Id = @Id, @EmployeeId = @EmployeeId, @Added = @Added OUTPUT;
    IF @Added > 0
        UPDATE fa.EmployeeHandover SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    SELECT RowVersion, @Added AS Added FROM fa.EmployeeHandover WHERE Id = @Id;
END;
