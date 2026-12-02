CREATE OR ALTER PROCEDURE purch.usp_SupplierPriceList_Close
    @CompanyId int,
    @Id        int,
    @ClosedOn  date,
    @ActorId   int
AS
BEGIN
    -- Inchide o lista activa la o data (02.04, A1 3.6): ValidTo = @ClosedOn (nu inaintea inceputului si nu dupa sfarsitul existent), starea 3 (expirata).
    -- Lista ramane valabila pentru datele pana la @ClosedOn. Lista lipseste: 53017; nu e activa sau data nu e valida: 53016.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @From date, @To date;
    SELECT @Status = Status, @From = ValidFrom, @To = ValidTo
    FROM purch.SupplierPriceList WITH (UPDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 53017, N'Lista de prețuri nu există.', 1;
    IF @Status <> 2
        THROW 53016, N'Doar o listă activă se poate închide.', 1;
    IF @ClosedOn < @From OR (@To IS NOT NULL AND @ClosedOn > @To)
        THROW 53016, N'Data închiderii trebuie să fie în perioada de valabilitate a listei.', 1;

    UPDATE purch.SupplierPriceList SET ValidTo = @ClosedOn, Status = 3, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;

    SELECT h.Id AS PriceListId, h.PartnerId, h.CurrencyCode, h.ValidFrom, h.ValidTo, (SELECT COUNT(*) FROM purch.SupplierPriceListLine WHERE PriceListId = h.Id) AS LineCount,
           0 AS ReplacedLists, h.RowVersion
    FROM purch.SupplierPriceList AS h WHERE h.Id = @Id;
END;
