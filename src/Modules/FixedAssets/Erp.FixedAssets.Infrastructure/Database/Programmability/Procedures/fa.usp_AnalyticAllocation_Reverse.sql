CREATE OR ALTER PROCEDURE fa.usp_AnalyticAllocation_Reverse
    @CompanyId     int,
    @UserId        int,
    @Id            bigint,
    @RowVersion    binary(8),
    @ReversalDate  date,
    @Reason        nvarchar(500)
AS
BEGIN
    -- Stornarea notei de repartizare (02.15 M4 3.1, pasul M4.1c): aceleasi linii, cu semn opus, la data stornarii (nota o face aplicatia).
    -- 65015 inexistenta, 65016 versiunea, 65405 deja stornata, 65406 data stornarii inaintea repartizarii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Date date;
    SELECT @Status = Status, @Current = RowVersion, @Date = AllocationDate
    FROM fa.AnalyticAllocation WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Repartizarea nu există în firma curentă.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Repartizarea a fost modificată între timp de alt utilizator; reîncărcați lista.', 1;
    IF @Status <> 3
        THROW 65405, N'Repartizarea este deja stornată.', 1;
    IF @ReversalDate < @Date
        THROW 65406, N'Data stornării nu poate fi înaintea datei repartizării.', 1;

    UPDATE fa.AnalyticAllocation
    SET Status = 8, ReversalDate = @ReversalDate, ReversalReason = @Reason, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT Id, RowVersion FROM fa.AnalyticAllocation WHERE Id = @Id;
END;
