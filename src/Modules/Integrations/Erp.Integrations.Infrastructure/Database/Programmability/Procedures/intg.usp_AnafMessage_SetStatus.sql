CREATE OR ALTER PROCEDURE intg.usp_AnafMessage_SetStatus
    @Id     bigint,
    @Status tinyint,
    @At     datetime2(3)
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Starea mesajului SPV (02.14, 3.4): 3 Predat modulului destinatar (cu momentul) sau 4 Eroare la descarcare (se reia). Un mesaj predat nu se mai schimba.
    -- 55201 mesaj inexistent, 55208 stare invalida.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Status NOT IN (3, 4)
        THROW 55208, N'Starea mesajului SPV este invalidă.', 1;

    UPDATE intg.AnafMessage
    SET Status = @Status, HandedOverAt = CASE WHEN @Status = 3 THEN ISNULL(HandedOverAt, @At) ELSE HandedOverAt END
    WHERE Id = @Id AND Status <> 3;
    IF @@ROWCOUNT = 0 AND NOT EXISTS (SELECT 1 FROM intg.AnafMessage WHERE Id = @Id)
        THROW 55201, N'Mesajul SPV nu există.', 1;
END;
