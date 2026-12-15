CREATE OR ALTER PROCEDURE intg.usp_AnafCompany_InboxDue
    @CompanyId int = NULL
AS
BEGIN
    -- Firmele de sincronizat (02.14, 4.4): descarcarea facturilor primite pornita si conexiunea activa sau „Expira curand”; @CompanyId pentru
    -- „Sincronizeaza acum” pe firma curenta.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ac.CompanyId, ac.ConnectionId, ac.Cif, ac.InboxSyncedUntil, ac.InboxFailures
    FROM intg.AnafCompany AS ac
    JOIN intg.AnafConnection AS c ON c.Id = ac.ConnectionId
    WHERE ac.EInvoiceInboxEnabled = 1 AND c.Status IN (2, 3) AND (@CompanyId IS NULL OR ac.CompanyId = @CompanyId)
    ORDER BY ac.CompanyId;
END;
