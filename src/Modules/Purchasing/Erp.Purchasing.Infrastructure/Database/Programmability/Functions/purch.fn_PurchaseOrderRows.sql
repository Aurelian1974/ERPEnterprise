CREATE OR ALTER FUNCTION purch.fn_PurchaseOrderRows
(
    @CompanyId int,
    @Today     date
)
RETURNS TABLE
AS
RETURN
    -- Comenzile firmei, asa cum le arata registrul si raportul „Comenzi deschise” (02.04 A3 4.5, A7 10; R258): un rand pe comanda. Furnizorul e cel efectiv (SP-24).
    -- Pe fiecare comanda: urmatoarea data asteptata (cea mai apropiata livrare cu rest), cantitatea primita si cea facturata, si cat la suta inseamna (din
    -- legaturile RECEIVE si INVOICE, pe cantitatea de baza). Vederile listei: purch.fn_PurchaseOrderViews.
    -- Partenerul se ia cu OUTER APPLY TOP (1): se cauta dupa cheie pentru fiecare comanda si numai cand se cere numele lui; cu JOIN, cautarea in registru compara
    -- fiecare comanda cu toti partenerii.
    -- Starea comenzii (PurchaseOrder.Status): 3 confirmata, 6 trimisa (numai ele mai asteapta livrari). Starea legaturii (DocumentLink.State): 2 activa.
    SELECT o.Id, o.Number, o.NumberKey, o.DocDate, COALESCE(e.EffectivePartnerId, o.PartnerId) AS PartnerId, p.Name AS PartnerName, p.NameSearch AS PartnerNameSearch, o.BuyerUserId,
           o.CurrencyCode, o.[Status], o.Revision, o.ConfirmationRequired, o.NetAmount, o.NetAmountRon, o.TotalAmount, o.SentAt, o.RequiredLevel, o.CurrentLevel,
           n.NextExpectedDate, q.ReceivedBase, q.InvoicedBase,
           CAST(CASE WHEN q.TotalBase > 0 THEN q.ReceivedBase * 100.0 / q.TotalBase ELSE 0 END AS decimal(9,2)) AS ReceivedPct,
           CAST(CASE WHEN q.TotalBase > 0 THEN q.InvoicedBase * 100.0 / q.TotalBase ELSE 0 END AS decimal(9,2)) AS InvoicedPct,
           CAST(CASE WHEN n.NextExpectedDate < @Today THEN 1 ELSE 0 END AS bit) AS IsOverdue,
           o.RowVersion
    FROM purch.PurchaseOrder AS o
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
    OUTER APPLY (SELECT TOP (1) c.Name, c.NameSearch FROM core.Partner AS c WHERE c.Id = COALESCE(e.EffectivePartnerId, o.PartnerId)) AS p
    OUTER APPLY (
        SELECT SUM(x.QtyBase) AS TotalBase, SUM(x.Received) AS ReceivedBase, SUM(x.Invoiced) AS InvoicedBase
        FROM (SELECT l.QtyBase,
                     ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.SourceLineId = l.Id
                               AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 2), 0) AS Received,
                     ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.SourceLineId = l.Id
                               AND d.ConsumptionGroup = 'INVOICE' AND d.State = 2), 0) AS Invoiced
              FROM purch.PurchaseOrderLine AS l WHERE l.OrderId = o.Id) AS x) AS q
    OUTER APPLY (
        SELECT MIN(s.ExpectedDate) AS NextExpectedDate
        FROM purch.PurchaseOrderSchedule AS s
        JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId
        WHERE l.OrderId = o.Id AND s.IsOpen = 1 AND l.IsClosed = 0 AND o.[Status] IN (3, 6) AND q.TotalBase > q.ReceivedBase) AS n
    WHERE o.CompanyId = @CompanyId;
