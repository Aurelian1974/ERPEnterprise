CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_SetTransport
    @CompanyId          int,
    @Id                 bigint,
    @CarrierPartnerId   int = NULL,
    @VehicleNo          nvarchar(15) = NULL,
    @TrailerNo          nvarchar(15) = NULL,
    @DriverName         nvarchar(100) = NULL,
    @DelegateName       nvarchar(100) = NULL,
    @DelegateIdDocument nvarchar(30) = NULL,
    @RowVersion         binary(8),
    @UserId             int
AS
BEGIN
    -- Datele de expeditie ale avizului in ciorna (inclusiv AV-DL, generat din dispozitie) sau validat, inainte de plecare (02.03, V4 3.2, 3.7): vehiculul, remorca, soferul, delegatul, transportatorul. Valorile si
    -- marfa nu se schimba. Doar Ciorna sau Validat, nestornare (52359); cu UIT obtinut, aplicatia trimite corectia (CorrectAsync). Intoarce RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Current binary(8), @IsReversal bit;
    SELECT @Status = [Status], @Current = RowVersion, @IsReversal = IsReversal FROM sales.SalesDeliveryNote WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Avizul nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Avizul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (1, 3) OR @IsReversal = 1
        THROW 52359, N'Datele de transport se schimbă pe ciornă sau pe avizul validat, înainte de plecare.', 1;
    UPDATE sales.SalesDeliveryNote SET CarrierPartnerId = @CarrierPartnerId, VehicleNo = @VehicleNo, TrailerNo = @TrailerNo, DriverName = @DriverName,
        DelegateName = @DelegateName, DelegateIdDocument = @DelegateIdDocument, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT RowVersion FROM sales.SalesDeliveryNote WHERE Id = @Id;
END;
