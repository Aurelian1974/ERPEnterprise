CREATE OR ALTER PROCEDURE sales.usp_Credit_Check
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Verificarile notei de credit (02.03, V6 3.3, regulile 3 si 4), in tranzactia apelantului, la salvarea ciornei si la validare, sub blocarea facturilor
    -- initiale (doua note concurente pe aceeasi linie se asteapta, V6-A5). Nota are o factura sau o perioada de referinta (52725), iar nota garantiei SGR
    -- (CreditKind 7) returul de ambalaje din care s-a facut; facturile creditate
    -- sunt facturi validate ale aceluiasi client, in moneda notei (52721); linia pastreaza cota si categoria de TVA a liniei initiale (52722); cantitatea
    -- creditata pe o linie (storno si retur, CreditKind 1–3) si valoarea creditata pe linie si pe factura, cu ciornele altor note, nu trec de cele
    -- facturate (52720).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PartnerId int, @Currency char(3), @Reversed bigint, @PeriodFrom date, @Kind tinyint, @ReturnId bigint;
    SELECT @PartnerId = PartnerId, @Currency = CurrencyCode, @Reversed = ReversedInvoiceId, @PeriodFrom = CreditPeriodFrom, @Kind = CreditKind,
        @ReturnId = CustomerReturnId
    FROM sales.SalesInvoice WHERE Id = @Id AND CompanyId = @CompanyId AND IsReversal = 1;
    IF @PartnerId IS NULL
        RETURN;

    DECLARE @Originals TABLE (Id bigint PRIMARY KEY);
    INSERT INTO @Originals (Id)
    SELECT OriginalInvoiceId FROM sales.SalesInvoiceLine WHERE InvoiceId = @Id AND OriginalInvoiceId IS NOT NULL
    UNION SELECT @Reversed WHERE @Reversed IS NOT NULL;

    IF NOT EXISTS (SELECT 1 FROM @Originals) AND @PeriodFrom IS NULL AND NOT (@Kind = 7 AND @ReturnId IS NOT NULL)
        THROW 52725, N'Nota de credit are o factură sau o perioadă de referință.', 1;
    IF EXISTS (SELECT 1 FROM sales.SalesInvoiceLine WHERE InvoiceId = @Id AND SourceKind NOT IN (7, 8, 9))
        THROW 52725, N'Liniile notei de credit creditează o linie de factură, o linie de retur sau o valoare.', 1;
    IF EXISTS (SELECT 1 FROM sales.SalesInvoiceLine AS l LEFT JOIN sales.SalesInvoiceLine AS ol ON ol.Id = l.OriginalInvoiceLineId
               WHERE l.InvoiceId = @Id AND l.OriginalInvoiceLineId IS NOT NULL AND (l.OriginalInvoiceId IS NULL OR ol.InvoiceId <> l.OriginalInvoiceId))
        THROW 52725, N'Linia creditată nu aparține facturii de referință.', 1;

    DECLARE @Locked TABLE (Id bigint PRIMARY KEY, CompanyId int, PartnerId int, CurrencyCode char(3), [Status] tinyint, IsReversal bit, NetAmount decimal(19,4));
    INSERT INTO @Locked (Id, CompanyId, PartnerId, CurrencyCode, [Status], IsReversal, NetAmount)
    SELECT i.Id, i.CompanyId, i.PartnerId, i.CurrencyCode, i.[Status], i.IsReversal, i.NetAmount
    FROM sales.SalesInvoice AS i WITH (UPDLOCK, HOLDLOCK) WHERE i.Id IN (SELECT Id FROM @Originals);

    IF EXISTS (SELECT 1 FROM @Originals AS o LEFT JOIN @Locked AS k ON k.Id = o.Id
               WHERE k.Id IS NULL OR k.CompanyId <> @CompanyId OR k.PartnerId <> @PartnerId OR k.CurrencyCode <> @Currency OR k.IsReversal = 1
                  OR k.[Status] NOT IN (3, 4))
        THROW 52721, N'Nota de credit stinge doar facturi validate ale aceluiași client, în aceeași monedă.', 1;

    IF EXISTS (SELECT 1 FROM sales.SalesInvoiceLine AS l JOIN sales.SalesInvoiceLine AS ol ON ol.Id = l.OriginalInvoiceLineId
               WHERE l.InvoiceId = @Id AND (l.VatPercent <> ol.VatPercent OR l.VatCategoryCode <> ol.VatCategoryCode OR l.VatRateId <> ol.VatRateId))
        THROW 52722, N'Nota de credit păstrează cota și categoria de TVA a facturii inițiale.', 1;

    IF EXISTS (
        SELECT 1
        FROM sales.SalesInvoiceLine AS ol
        CROSS APPLY (SELECT ISNULL(-SUM(CASE WHEN c.CreditKind IN (1, 2, 3) THEN cl.QtyBase ELSE 0 END), 0) AS Qty, ISNULL(-SUM(cl.NetAmount), 0) AS Net
                     FROM sales.SalesInvoiceLine AS cl JOIN sales.SalesInvoice AS c ON c.Id = cl.InvoiceId
                     WHERE cl.OriginalInvoiceLineId = ol.Id AND c.[Status] IN (1, 3, 4)) AS x
        WHERE ol.Id IN (SELECT OriginalInvoiceLineId FROM sales.SalesInvoiceLine WHERE InvoiceId = @Id AND OriginalInvoiceLineId IS NOT NULL)
          AND (x.Qty > ol.QtyBase OR x.Net > ol.NetAmount))
        THROW 52720, N'Creditarea depășește cantitatea sau valoarea rămasă a liniei de factură.', 1;

    IF EXISTS (
        SELECT 1 FROM @Locked AS k
        CROSS APPLY (SELECT ISNULL(-SUM(cl.NetAmount), 0) AS Net
                     FROM sales.SalesInvoiceLine AS cl JOIN sales.SalesInvoice AS c ON c.Id = cl.InvoiceId
                     WHERE cl.OriginalInvoiceId = k.Id AND c.[Status] IN (1, 3, 4)) AS x
        WHERE x.Net > k.NetAmount)
        THROW 52720, N'Creditarea depășește valoarea rămasă a facturii.', 1;
END;
