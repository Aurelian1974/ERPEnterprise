CREATE OR ALTER PROCEDURE purch.usp_ReceiptSettings_Save
    @CompanyId                int,
    @BlindReceipt             bit,
    @BlindRecountAllowed      bit,
    @ReceiptCommitteeMode     tinyint,
    @ReceiptCommitteeAboveRon decimal(19,4) = NULL,
    @ReceiptMinShelfLifePct   decimal(9,4),
    @UserId                   int
AS
BEGIN
    -- Setarile recepției (02.04, A4 3.6): recepția oarba pe firma, renumararea, comisia si termenul minim. Firma fara rand de setari (modulul neactivat): 53015; valori
    -- in afara intervalelor: 53008.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ReceiptCommitteeMode NOT IN (0, 1, 2) OR @ReceiptMinShelfLifePct NOT BETWEEN 0 AND 100 OR @ReceiptCommitteeAboveRon < 0
        THROW 53008, N'Setările recepției nu sunt valide: modul comisiei 0, 1 sau 2, termenul minim între 0 și 100%, pragul nenegativ.', 1;

    UPDATE purch.PurchaseSettings
    SET BlindReceipt = @BlindReceipt, BlindRecountAllowed = @BlindRecountAllowed, ReceiptCommitteeMode = @ReceiptCommitteeMode,
        ReceiptCommitteeAboveRon = @ReceiptCommitteeAboveRon, ReceiptMinShelfLifePct = @ReceiptMinShelfLifePct, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId;
    IF @@ROWCOUNT = 0
        THROW 53015, N'Firma nu are setări de achiziții; deschideți mai întâi configurarea modulului.', 1;
END;
