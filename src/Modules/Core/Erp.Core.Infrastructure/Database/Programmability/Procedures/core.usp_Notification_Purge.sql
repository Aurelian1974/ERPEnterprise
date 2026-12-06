CREATE OR ALTER PROCEDURE core.usp_Notification_Purge
    @ReadBefore datetime2(3)
AS
BEGIN
    -- Stergerea notificarilor citite inainte de data data (02.01, 5: 90 de zile). Cele necitite si cele care asteapta rezumatul zilnic raman.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE FROM core.Notification WHERE ReadAt < @ReadBefore AND EmailMode <> 2;
    SELECT @@ROWCOUNT AS Deleted;
END;
