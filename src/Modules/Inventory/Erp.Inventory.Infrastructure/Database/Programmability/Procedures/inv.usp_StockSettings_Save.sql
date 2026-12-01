CREATE OR ALTER PROCEDURE inv.usp_StockSettings_Save
    @CompanyId                  int,
    @DefaultValuationMethod     tinyint,
    @DefaultNegativeStockPolicy tinyint,
    @RequireCountOnHandover     bit,
    @BackdatingDays             smallint,
    @BackdatingWithRight        bit,
    @TransferMode               tinyint,
    @CostRecalcScope            tinyint,
    @LandedCostAllocation       tinyint,
    @ExpiryPickRule             tinyint,
    @ExpiryWarningDays          smallint,
    @ReservationExpiryDays      smallint,
    @CountFreezeMode            tinyint,
    @RowVersion                 binary(8),
    @UserId                     int,
    @AutoAllocateWaiting        bit = 1,
    @ReservationWarnDays        tinyint = 2,
    @HasExtras                  bit = 0,
    @CountBlind                 bit = NULL,
    @CountRecountPct            decimal(5,2) = NULL,
    @CountRecountValue          decimal(19,2) = NULL,
    @CountApprovalThreshold     decimal(19,2) = NULL,
    @UnidentifiedLotCloseCheck  tinyint = NULL,
    @ReconciliationTime         time(0) = NULL,
    @NoMovementDays             smallint = NULL
AS
BEGIN
    -- Setarile de stoc ale firmei (02.05, S1 3.3; Configurare › Stocuri, S7). Nivelul de evidenta se schimba separat (inv.usp_StockLevel_Set,
    -- cu verificarea stocului zero), metoda de descarcare la amanunt prin inv.usp_RetailDischargeMethod_Set. Cu @HasExtras = 1 se scriu si setarile
    -- S4, S6, S7 (numararea oarba, pragurile inventarului, loturile neidentificate, ora concordantei, zilele fara miscare). Versiune diferita: 54014.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE inv.StockSettings
    SET DefaultValuationMethod = @DefaultValuationMethod, DefaultNegativeStockPolicy = @DefaultNegativeStockPolicy,
        RequireCountOnHandover = @RequireCountOnHandover, BackdatingDays = @BackdatingDays, BackdatingWithRight = @BackdatingWithRight,
        TransferMode = @TransferMode, CostRecalcScope = @CostRecalcScope, LandedCostAllocation = @LandedCostAllocation,
        ExpiryPickRule = @ExpiryPickRule, ExpiryWarningDays = @ExpiryWarningDays, ReservationExpiryDays = @ReservationExpiryDays,
        CountFreezeMode = @CountFreezeMode, AutoAllocateWaiting = @AutoAllocateWaiting, ReservationWarnDays = @ReservationWarnDays,
        CountBlind = CASE WHEN @HasExtras = 1 THEN @CountBlind ELSE CountBlind END,
        CountRecountPct = CASE WHEN @HasExtras = 1 THEN @CountRecountPct ELSE CountRecountPct END,
        CountRecountValue = CASE WHEN @HasExtras = 1 THEN @CountRecountValue ELSE CountRecountValue END,
        CountApprovalThreshold = CASE WHEN @HasExtras = 1 THEN @CountApprovalThreshold ELSE CountApprovalThreshold END,
        UnidentifiedLotCloseCheck = CASE WHEN @HasExtras = 1 THEN @UnidentifiedLotCloseCheck ELSE UnidentifiedLotCloseCheck END,
        ReconciliationTime = CASE WHEN @HasExtras = 1 THEN @ReconciliationTime ELSE ReconciliationTime END,
        NoMovementDays = CASE WHEN @HasExtras = 1 THEN @NoMovementDays ELSE NoMovementDays END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND RowVersion = @RowVersion;

    IF @@ROWCOUNT = 0
        THROW 54014, N'Setările de stoc au fost modificate de alt utilizator; reîncărcați datele.', 1;

    SELECT Id, RowVersion FROM inv.StockSettings WHERE CompanyId = @CompanyId;
END;
