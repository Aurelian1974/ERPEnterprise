CREATE OR ALTER PROCEDURE fa.usp_EmployeeHandover_Cancel
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8)
AS
BEGIN
    -- Anularea predarii deschise (02.15 M6 3.5; pasul M6.6), de exemplu cand plecarea nu mai are loc; documentele generate raman ale lor.
    -- 65763 predarea nu e deschisa, 65016 versiunea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.EmployeeHandover WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Predarea la plecare nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65763, N'Predarea la plecare nu mai este deschisă.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Predarea la plecare a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

    UPDATE fa.EmployeeHandover SET Status = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    SELECT RowVersion FROM fa.EmployeeHandover WHERE Id = @Id;
END;
