CREATE OR ALTER PROCEDURE sales.usp_SalesDeliverySettings_Save
    @CompanyId             int,
    @PickingDocument       tinyint,
    @ShortPickAction       tinyint,
    @TrackDispatchAndPod   bit,
    @PodRequiredForInvoice bit,
    @ETransportCheck       tinyint,
    @ETransportRequestAt   tinyint,
    @RowVersion            binary(8),
    @UserId                int
AS
BEGIN
    -- Salveaza setarile livrarii (V4 3.11). Valori in afara listelor: 52011; versiune diferita: 52017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF ISNULL(@PickingDocument, 0) NOT IN (1, 2) OR ISNULL(@ShortPickAction, 0) NOT IN (1, 2) OR ISNULL(@ETransportCheck, 0) NOT IN (1, 2)
       OR ISNULL(@ETransportRequestAt, 0) NOT IN (1, 2) OR @TrackDispatchAndPod IS NULL OR @PodRequiredForInvoice IS NULL
        THROW 52011, N'Setările livrării nu sunt valide.', 1;
    UPDATE sales.SalesSettings
    SET PickingDocument = @PickingDocument, ShortPickAction = @ShortPickAction, TrackDispatchAndPod = @TrackDispatchAndPod,
        PodRequiredForInvoice = @PodRequiredForInvoice, ETransportCheck = @ETransportCheck, ETransportRequestAt = @ETransportRequestAt,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND RowVersion = @RowVersion;
    IF @@ROWCOUNT = 0
        THROW 52017, N'Setările de vânzări au fost modificate de alt utilizator; reîncărcați datele.', 1;
    SELECT Id, RowVersion FROM sales.SalesSettings WHERE CompanyId = @CompanyId;
END;
