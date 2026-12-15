CREATE OR ALTER PROCEDURE sales.usp_EInvoice_Document
    @CompanyId int,
    @InvoiceId bigint
AS
BEGIN
    -- Datele e-Factura ale facturii (02.03, V5 3.7, 6): antetul cu modalitatea de plata (UNCL 4461) si contul implicit al firmei in moneda facturii (altfel in
    -- lei), vanzatorul (firma), cumparatorul (adresa de facturare a facturii sau adresa partenerului), liniile cu codul UN/ECE, rezumatul TVA cu motivele de
    -- scutire si facturile de avans regularizate (BG-3). V6: nota de credit vine cu tipul documentului din setari (381 sau 380) si cu facturile
    -- initiale pe care le crediteaza, ca referinte (BT-25); perioada de referinta a notei pe valoare tine loc de perioada de facturare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT i.Id, i.InvoiceKind, i.Number, i.DocDate, i.TaxPointDate, i.DueDate, i.CurrencyCode, i.ExchangeRate, i.VatAmountRon, i.BuyerReference,
           i.CustomerOrderRef, i.ContractRef, i.BillingPeriodFrom, i.BillingPeriodTo, i.Notes, i.LegalMentions, ISNULL(pm.PaymentMeansCode, '1') AS PaymentMeansCode,
           (SELECT TOP (1) b.Iban FROM core.CompanyBankAccount AS b WHERE b.CompanyId = i.CompanyId AND b.IsActive = 1
            ORDER BY CASE WHEN b.Currency = i.CurrencyCode THEN 0 ELSE 1 END, b.IsDefault DESC, CASE WHEN b.Currency = 'RON' THEN 0 ELSE 1 END, b.Id) AS PayeeIban,
           i.[Status], i.EInvoiceStatus, i.PartnerId, i.RowVersion, i.IsReversal, ISNULL(st.EInvoiceCreditNoteFormat, 381) AS CreditNoteFormat,
           i.CreditPeriodFrom, i.CreditPeriodTo, ISNULL(st.DefaultDiscountPresentation, 2) AS DiscountPresentation
    FROM sales.SalesInvoice AS i
    LEFT JOIN core.PaymentMethod AS pm ON pm.Id = i.PaymentMethodId
    LEFT JOIN sales.SalesSettings AS st ON st.CompanyId = i.CompanyId
    WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId;

    SELECT c.Name, c.FiscalCode, c.VatPayer, c.TradeRegisterNo, c.Address, c.City, c.PostalCode, c.CountyCode, c.CountryCode
    FROM core.Company AS c JOIN sales.SalesInvoice AS i ON i.CompanyId = c.Id
    WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId;

    SELECT p.Name, p.FiscalCode, p.VatPayer, p.PartnerType, ISNULL(a.Address, p.Address) AS Address, ISNULL(a.City, p.City) AS City,
           CASE WHEN a.Id IS NULL THEN p.PostalCode ELSE a.PostalCode END AS PostalCode, CASE WHEN a.Id IS NULL THEN p.CountyCode ELSE a.CountyCode END AS CountyCode,
           ISNULL(a.CountryCode, p.CountryCode) AS CountryCode, ISNULL(a.Email, p.Email) AS Email, ISNULL(a.Phone, p.Phone) AS Phone
    FROM sales.SalesInvoice AS i
    JOIN core.Partner AS p ON p.Id = i.PartnerId
    LEFT JOIN core.PartnerAddress AS a ON a.Id = i.BillingAddressId
    WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId;

    -- Liniile, cu codul NC (BT-158, schema TSP) si codul CPV al articolului (BT-158, schema STI) si daca UM-ul e in lista EN 16931 (V5.5).
    SELECT l.[LineNo], COALESCE(l.ServiceText, v.Name) AS Name, v.Code AS SellerItemCode, l.CustomerItemCode, uom.UneceCode, l.Qty, l.UnitPrice, l.NetAmount,
           l.VatCategoryCode, l.VatPercent, l.CnCode, it.CpvCode,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM core.UneceUnit AS u WHERE u.Code = uom.UneceCode) THEN 1 ELSE 0 END AS bit) AS UneceKnown,
           -- Pretul de lista, pentru prezentarea discounturilor regulilor (V2 3.7): pretul brut pe linie (2) sau reducerile pe document (3).
           l.ListPrice
    FROM sales.SalesInvoiceLine AS l
    JOIN sales.SalesInvoice AS i ON i.Id = l.InvoiceId
    JOIN core.UnitOfMeasure AS uom ON uom.Id = l.UomId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS it ON it.Id = v.ItemId
    WHERE l.InvoiceId = @InvoiceId AND i.CompanyId = @CompanyId
    ORDER BY l.[LineNo];

    SELECT s.VatCategoryCode, s.VatRate, s.TaxableAmount, s.VatAmount, s.ExemptionReasonCode, s.ExemptionReasonText
    FROM sales.SalesInvoiceVatSummary AS s JOIN sales.SalesInvoice AS i ON i.Id = s.InvoiceId
    WHERE s.InvoiceId = @InvoiceId AND i.CompanyId = @CompanyId
    ORDER BY s.VatCategoryCode, s.VatRate DESC;

    SELECT a.Number, a.DocDate
    FROM sales.SalesInvoice AS a
    WHERE a.CompanyId = @CompanyId AND a.Number IS NOT NULL
      AND (a.Id IN (SELECT l.AdvanceInvoiceId FROM sales.SalesInvoiceLine AS l WHERE l.InvoiceId = @InvoiceId AND l.AdvanceInvoiceId IS NOT NULL)
           OR a.Id IN (SELECT l.OriginalInvoiceId FROM sales.SalesInvoiceLine AS l WHERE l.InvoiceId = @InvoiceId AND l.OriginalInvoiceId IS NOT NULL)
           OR a.Id = (SELECT c.ReversedInvoiceId FROM sales.SalesInvoice AS c WHERE c.Id = @InvoiceId))
    ORDER BY a.DocDate, a.Id;
END;
