CREATE OR ALTER PROCEDURE intg.usp_AnafCompany_Service
    @CompanyId int
AS
BEGIN
    -- Serviciile ANAF ale unei firme si starea conexiunii ei (02.14, 6), pentru porturile Vanzarilor; niciun rand daca firma nu e deservita.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ac.CompanyId, ac.ConnectionId, ac.Cif, ac.EInvoiceSendEnabled, ac.EInvoiceInboxEnabled, ac.ETransportEnabled, c.Status AS ConnectionStatus
    FROM intg.AnafCompany AS ac
    JOIN intg.AnafConnection AS c ON c.Id = ac.ConnectionId
    WHERE ac.CompanyId = @CompanyId;
END;
