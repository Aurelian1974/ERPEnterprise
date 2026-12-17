CREATE OR ALTER PROCEDURE core.usp_EmailMessage_SetResult
    @Id      int,
    @Sent    bit,
    @Error   nvarchar(1000) = NULL,
    @Expired bit = 0
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Rezultatul unei incercari de trimitere (02.01, 4.7): trimis, sau inca de trimis cu ultima eroare si numarul de incercari. Cu @Expired mesajul
    -- devine esuat si nu mai pleaca. Textul unui mesaj confidential se sterge la trimitere si la expirare (R14).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE core.EmailMessage
    SET Status = CASE WHEN @Sent = 1 THEN 2 WHEN @Expired = 1 THEN 3 ELSE Status END, SentAt = CASE WHEN @Sent = 1 THEN SYSUTCDATETIME() ELSE SentAt END,
        Body = CASE WHEN BodyProtected = 1 AND (@Sent = 1 OR @Expired = 1) THEN N'' ELSE Body END,
        Attempts = Attempts + 1, LastError = CASE WHEN @Sent = 1 THEN NULL ELSE @Error END
    WHERE Id = @Id;
END;
