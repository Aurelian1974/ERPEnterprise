CREATE OR ALTER PROCEDURE sales.usp_CreditNote_Sources
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Documentele din care vine o nota de credit, pentru drumul ei in sus (02.03, V7 3.6): facturile pe care le corecteaza (liniile cu OriginalInvoiceId),
    -- apoi returul. Nota de credit nu are legaturi in Nucleu. Orice alt document, ca si nota altei firme: niciun rand.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT x.ParentType, x.ParentId, 'Sales.CreditNote' AS DocType, @Id AS DocId
    FROM (
        SELECT DISTINCT 'Sales.Invoice' AS ParentType, l.OriginalInvoiceId AS ParentId, 0 AS Ord
        FROM sales.SalesInvoice AS c JOIN sales.SalesInvoiceLine AS l ON l.InvoiceId = c.Id
        WHERE c.Id = @Id AND c.CompanyId = @CompanyId AND c.IsReversal = 1 AND l.OriginalInvoiceId IS NOT NULL
        UNION ALL
        SELECT 'Sales.CustomerReturn', c.CustomerReturnId, 1
        FROM sales.SalesInvoice AS c
        WHERE c.Id = @Id AND c.CompanyId = @CompanyId AND c.IsReversal = 1 AND c.CustomerReturnId IS NOT NULL
    ) AS x
    ORDER BY x.Ord, x.ParentId;
END;
