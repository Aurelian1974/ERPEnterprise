CREATE OR ALTER PROCEDURE intg.usp_AnafCompany_List
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem sau operatie a instalarii: prelucreaza randurile tuturor firmelor.
    -- Firmele instalarii si serviciile ANAF pornite pe fiecare (02.14, 3.2); fara rand = fluxul manual.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT co.Id AS CompanyId, co.Name AS CompanyName, co.FiscalCode, ac.ConnectionId, c.Name AS ConnectionName,
        ISNULL(ac.EInvoiceSendEnabled, 0) AS EInvoiceSendEnabled, ISNULL(ac.EInvoiceInboxEnabled, 0) AS EInvoiceInboxEnabled,
        ISNULL(ac.ETransportEnabled, 0) AS ETransportEnabled, ac.InboxSyncedUntil, ac.RowVersion
    FROM core.Company AS co
    LEFT JOIN intg.AnafCompany AS ac ON ac.CompanyId = co.Id
    LEFT JOIN intg.AnafConnection AS c ON c.Id = ac.ConnectionId
    WHERE co.IsActive = 1 OR ac.Id IS NOT NULL
    ORDER BY co.Name;
END;
