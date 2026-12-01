CREATE OR ALTER PROCEDURE inv.usp_Warehouse_SetPublishesAvailability
    @CompanyId             int,
    @Id                    int,
    @PublishesAvailability bit,
    @RowVersion            binary(8),
    @UserId                int
AS
BEGIN
    -- Gestiunea publica disponibilul catre e-commerce, portalul B2B si POS (02.05, S5 5.1, DisponibilModificat). Gestiune inexistenta: 54001;
    -- versiune: 54014.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM inv.Warehouse WHERE Id = @Id AND CompanyId = @CompanyId)
        THROW 54001, N'Gestiunea nu există în firma curentă.', 1;

    UPDATE inv.Warehouse
    SET PublishesAvailability = @PublishesAvailability, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND CompanyId = @CompanyId AND RowVersion = @RowVersion;
    IF @@ROWCOUNT = 0
        THROW 54014, N'Gestiunea a fost modificată de alt utilizator; reîncărcați datele.', 1;

    SELECT Id, RowVersion FROM inv.Warehouse WHERE Id = @Id;
END;
