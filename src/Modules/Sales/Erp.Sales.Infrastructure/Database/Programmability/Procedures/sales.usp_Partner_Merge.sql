CREATE OR ALTER PROCEDURE sales.usp_Partner_Merge
    @KeptPartnerId   int,
    @MergedPartnerId int,
    @UserId          int
AS
BEGIN
    -- SP-25, exceptie: unificarea unui nomenclator comun muta randurile din toate firmele.
    -- Consumatorul PartenerUnificat in Vanzari (02.01, 5, decizia D6; N5.4): ciornele si documentele deschise ale partenerului unit trec pe cel
    -- pastrat (client, platitor, transportator), la fel datele proprii ale modulului; la conflict raman cele ale pastratului (in afara
    -- blocarii pe firma, care trece pe pastrat, R204), iar ale celui unit
    -- raman pe el (inactiv). Documentele validate nu se ating. Idempotent: a doua rulare nu mai gaseste nimic de mutat.
    -- Cifrele (SP-29), Status: 1 ciorna peste tot (la planul de livrare 1 = planificat). Oferta: 2 de aprobat, 5 aprobata, 6 trimisa, 7 acceptata.
    -- Comanda: 2 de aprobat, 3 confirmata. Proforma: 3 emisa. Returul: 2 aprobat. Planul de facturare: 3 activ, 5 suspendat. Dispozitia de livrare:
    -- 3 lansata, 5 in pregatire, 6 pregatita. Planul de livrare: 3 incarcat. Acordul de rabat: 2 activ.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Filtrul pe firme (core.Company, cateva randuri) lasa cautarea pe indecsii (CompanyId, partener, ...) (SQL-16c, migrarea 2026.12.287). Nu-l
    -- primesc liniile si opririle (n-au CompanyId) si codurile clientului (CompanyId NULL = toate firmele; filtrul le-ar sari).
    DECLARE @K int = @KeptPartnerId, @M int = @MergedPartnerId, @Now datetime2(3) = SYSUTCDATETIME();

    -- Documentele: ciorne si deschise (oferta pana la acceptare, comanda pana la inchidere, proforma emisa neplatita, returul neprimit).
    UPDATE sales.SalesQuote SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] IN (1, 2, 5, 6, 7);
    UPDATE sales.SalesOrder SET PartnerId = @K, PayerPartnerId = NULLIF(PayerPartnerId, @K) WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] IN (1, 2, 3);
    UPDATE sales.SalesOrder SET PayerPartnerId = CASE WHEN PartnerId = @K THEN NULL ELSE @K END WHERE CompanyId IN (SELECT Id FROM core.Company) AND PayerPartnerId = @M AND [Status] IN (1, 2, 3);
    UPDATE sales.SalesProforma SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] IN (1, 3);
    UPDATE sales.SalesDeliveryNote SET PartnerId = @K, PayerPartnerId = NULLIF(PayerPartnerId, @K) WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] = 1;
    UPDATE sales.SalesDeliveryNote SET PayerPartnerId = CASE WHEN PartnerId = @K THEN NULL ELSE @K END WHERE CompanyId IN (SELECT Id FROM core.Company) AND PayerPartnerId = @M AND [Status] = 1;
    UPDATE sales.SalesDeliveryNote SET CarrierPartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND CarrierPartnerId = @M AND [Status] = 1;
    UPDATE sales.SalesInvoice SET PartnerId = @K, PayerPartnerId = NULLIF(PayerPartnerId, @K) WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] = 1;
    UPDATE sales.SalesInvoice SET PayerPartnerId = CASE WHEN PartnerId = @K THEN NULL ELSE @K END WHERE CompanyId IN (SELECT Id FROM core.Company) AND PayerPartnerId = @M AND [Status] = 1;
    UPDATE sales.CustomerReturn SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] IN (1, 2);
    UPDATE sales.ConsignmentReport SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] = 1;
    UPDATE sales.BillingPlan SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] IN (1, 3, 5);
    UPDATE l SET PartnerId = @K
    FROM sales.DeliveryOrderLine AS l
    JOIN sales.DeliveryOrder AS o ON o.Id = l.DeliveryOrderId
    WHERE l.PartnerId = @M AND o.[Status] IN (1, 3, 5, 6);
    UPDATE s SET PartnerId = @K
    FROM sales.DeliveryPlanStop AS s
    JOIN sales.DeliveryPlan AS p ON p.Id = s.PlanId
    WHERE s.PartnerId = @M AND p.[Status] IN (1, 3);
    UPDATE sales.DeliveryPlan SET CarrierPartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND CarrierPartnerId = @M AND [Status] IN (1, 3);

    -- Blocarea pe firma (hotararea lui Aurelian, 23.12.2026, R204): unde amandoi au conditii, pastratul neblocat devine blocat cu motivul
    -- celui unit; pastratul deja blocat isi pastreaza motivul. Unde pastratul nu are conditii, blocarea vine odata cu randul mutat mai jos.
    UPDATE k SET IsBlocked = 1, BlockReason = m.BlockReason, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM sales.CustomerTerms AS k
    JOIN sales.CustomerTerms AS m ON m.CompanyId = k.CompanyId AND m.PartnerId = @M
    WHERE k.CompanyId IN (SELECT Id FROM core.Company) AND k.PartnerId = @K AND k.IsBlocked = 0 AND m.IsBlocked = 1;

    -- Conditiile clientului: ale celui unit trec numai in firmele in care pastratul nu are; platitorul care devine clientul insusi se scoate.
    UPDATE t SET PartnerId = @K, PayerPartnerId = NULLIF(t.PayerPartnerId, @K), ModifiedAt = @Now, ModifiedBy = @UserId
    FROM sales.CustomerTerms AS t
    WHERE t.CompanyId IN (SELECT Id FROM core.Company) AND t.PartnerId = @M AND NOT EXISTS (SELECT 1 FROM sales.CustomerTerms AS k WHERE k.CompanyId = t.CompanyId AND k.PartnerId = @K);
    UPDATE sales.CustomerTerms SET PayerPartnerId = CASE WHEN PartnerId = @K THEN NULL ELSE @K END, ModifiedAt = @Now, ModifiedBy = @UserId
    WHERE CompanyId IN (SELECT Id FROM core.Company) AND PayerPartnerId = @M;

    -- Punctele de livrare (adresele sunt deja ale pastratului); implicitul pastratului ramane.
    UPDATE p SET PartnerId = @K,
        IsDefault = CASE WHEN EXISTS (SELECT 1 FROM sales.CustomerDeliveryPoint AS k WHERE k.CompanyId = p.CompanyId AND k.PartnerId = @K AND k.IsDefault = 1)
                         THEN 0 ELSE p.IsDefault END,
        ModifiedAt = @Now, ModifiedBy = @UserId
    FROM sales.CustomerDeliveryPoint AS p
    WHERE p.CompanyId IN (SELECT Id FROM core.Company) AND p.PartnerId = @M;

    -- Codurile clientului pentru articole: fara cele pe care pastratul le are deja active.
    UPDATE c SET PartnerId = @K
    FROM sales.CustomerItem AS c
    WHERE c.PartnerId = @M
      AND NOT (c.CustomerCode IS NOT NULL AND c.IsActive = 1 AND EXISTS (
          SELECT 1 FROM sales.CustomerItem AS k
          WHERE k.PartnerId = @K AND k.IsActive = 1 AND k.CustomerCode IS NOT NULL AND k.CompanyKey = c.CompanyKey
            AND k.CustomerCodeKey = c.CustomerCodeKey AND k.OrderUomId = c.OrderUomId));

    -- Listele de preturi ale clientului: lista activa a celui unit trece daca pastratul nu are una activa in aceeasi moneda.
    UPDATE l SET PartnerId = @K
    FROM sales.PriceList AS l
    WHERE l.CompanyId IN (SELECT Id FROM core.Company) AND l.PartnerId = @M
      AND NOT (l.IsActive = 1 AND EXISTS (SELECT 1 FROM sales.PriceList AS k
                                         WHERE k.CompanyId = l.CompanyId AND k.PartnerId = @K AND k.CurrencyCode = l.CurrencyCode AND k.IsActive = 1));

    -- Portofoliul agentilor: agentul principal al pastratului ramane; celelalte atribuiri trec.
    UPDATE a SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM sales.AgentPortfolio AS a
    WHERE a.CompanyId IN (SELECT Id FROM core.Company) AND a.PartnerId = @M
      AND NOT (a.IsPrimary = 1 AND a.ValidTo IS NULL AND EXISTS (
          SELECT 1 FROM sales.AgentPortfolio AS k WHERE k.CompanyId = a.CompanyId AND k.PartnerId = @K AND k.IsPrimary = 1 AND k.ValidTo IS NULL));

    UPDATE sales.OrderImportProfile SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M;
    UPDATE sales.RebateAgreement SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] IN (1, 2);
END;
