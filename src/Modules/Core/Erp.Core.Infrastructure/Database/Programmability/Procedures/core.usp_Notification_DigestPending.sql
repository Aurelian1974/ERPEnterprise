CREATE OR ALTER PROCEDURE core.usp_Notification_DigestPending
    @Take int = 5000
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Notificarile din rezumatul zilnic in asteptare (02.01, 4.7: EmailMode 2), cu adresa utilizatorului activ; cele mai vechi intai.
    -- Utilizatorul dezactivat sau fara adresa nu primeste rezumat: randurile lui raman in asteptare pana la stergere.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (@Take) n.Id, n.UserId, u.Email, n.Title, n.Body, n.CreatedAt
    FROM core.Notification AS n
    JOIN core.[User] AS u ON u.Id = n.UserId
    WHERE n.EmailMode = 2 AND u.IsActive = 1 AND u.Email IS NOT NULL
    ORDER BY n.UserId, n.Id;
END;
