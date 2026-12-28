CREATE OR ALTER PROCEDURE purch.usp_ImportShipment_List
    @CompanyId int,
    @Id        bigint = NULL,
    @OpenOnly  bit = 1,
    @AfterEta  date = NULL,
    @AfterId   bigint = NULL,
    @Take      int = 500
AS
BEGIN
    -- Dosarele de import (02.04 A6 4.6, „Importuri deschise”): pana la „Costuri complete”, cu documentele (numarul si starea lor) si costurile asteptate.
    -- Pe pagini (SP-10): @Take dosare, in ordinea sosirii estimate (cele fara data, la sfarsit), de dupa ultimul citit (@AfterEta, @AfterId; @AfterId NULL =
    -- prima pagina). Starea dosarului (ImportShipment.Status): 1 comandat, 2 expediat, 3 in vama, 4 sosit, 5 receptionat, 6 costuri complete.
    -- SP-09, exceptie: pagina continua dupa expresia de sortare (ISNULL pe Eta): dosarele fara data stau la sfarsit, iar randurile se cauta dupa firma si stare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @S TABLE (Id bigint PRIMARY KEY);
    INSERT INTO @S
    SELECT TOP (@Take) Id FROM purch.ImportShipment
    WHERE CompanyId = @CompanyId AND (@Id IS NULL OR Id = @Id) AND (@OpenOnly = 0 OR [Status] < 6)
      AND (@AfterId IS NULL OR ISNULL(Eta, '99991231') > ISNULL(@AfterEta, '99991231') OR (ISNULL(Eta, '99991231') = ISNULL(@AfterEta, '99991231') AND Id > @AfterId))
    ORDER BY ISNULL(Eta, '99991231'), Id
    OPTION (RECOMPILE);

    SELECT s.Id, s.Number, s.PartnerId, p.Name AS PartnerName, s.Incoterm, s.IncotermPlace, s.TransportModeCode, s.ContainerOrVehicleNo, s.Uit, s.Etd, s.Eta,
           s.ArrivedAt, s.[Status], s.Notes, s.RowVersion
    FROM purch.ImportShipment AS s JOIN @S AS x ON x.Id = s.Id JOIN core.Partner AS p ON p.Id = s.PartnerId
    ORDER BY ISNULL(s.Eta, '99991231'), s.Id;

    SELECT d.ShipmentId, d.DocumentType, d.DocumentId,
           COALESCE(o.Number, i.Number, c.Number, r.Number) AS Number, COALESCE(o.[Status], i.[Status], c.[Status], r.[Status]) AS [Status]
    FROM purch.ImportShipmentDocument AS d
    JOIN @S AS x ON x.Id = d.ShipmentId
    LEFT JOIN purch.PurchaseOrder AS o ON d.DocumentType = 'Purchasing.PurchaseOrder' AND o.Id = d.DocumentId
    LEFT JOIN purch.SupplierInvoice AS i ON d.DocumentType = 'Purchasing.SupplierInvoice' AND i.Id = d.DocumentId
    LEFT JOIN purch.ImportCustomsDeclaration AS c ON d.DocumentType = 'Purchasing.ImportCustomsDeclaration' AND c.Id = d.DocumentId
    LEFT JOIN purch.GoodsReceipt AS r ON d.DocumentType = 'Purchasing.GoodsReceipt' AND r.Id = d.DocumentId;

    SELECT e.ShipmentId, e.Id, e.Component, e.Description, e.EstimatedRon, e.InvoiceId
    FROM purch.ImportShipmentExpectedCost AS e JOIN @S AS x ON x.Id = e.ShipmentId;
END;
