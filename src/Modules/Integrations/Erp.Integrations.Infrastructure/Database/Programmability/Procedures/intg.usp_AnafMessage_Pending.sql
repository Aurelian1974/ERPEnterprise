CREATE OR ALTER PROCEDURE intg.usp_AnafMessage_Pending
    @CompanyId int
AS
BEGIN
    -- Mesajele primite (P) si ale cumparatorului (R) ale firmei inca nepredate (02.14, 4.4 pasii 2–3): listate, descarcate dar nepredate sau cu eroare la
    -- descarcare; se reiau la fiecare sincronizare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT m.Id, m.ConnectionId, m.AnafId, m.Kind, m.UploadIndex, m.IssuerCif, m.CreatedAtAnaf, m.ZipAttachmentId
    FROM intg.AnafMessage AS m
    WHERE m.CompanyId = @CompanyId AND m.Kind IN ('P', 'R') AND m.Status IN (1, 2, 4)
    ORDER BY m.CreatedAtAnaf, m.Id;
END;
