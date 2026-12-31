CREATE OR ALTER PROCEDURE purch.usp_Partner_Merge
    @KeptPartnerId   int,
    @MergedPartnerId int,
    @UserId          int
AS
BEGIN
    -- SP-25, exceptie: unificarea unui nomenclator comun muta randurile din toate firmele.
    -- Consumatorul PartenerUnificat in Achizitii (02.01, 3.6 punctul 7, decizia D6; N5.4): ciornele si documentele deschise ale furnizorului unit
    -- trec pe cel pastrat, la fel datele proprii (conditii, catalog, reguli, UM-uri, liste de preturi, achizitori); la conflict raman cele ale
    -- pastratului (in afara blocarii pe firma, care trece pe pastrat, R204), iar ale celui unit raman pe el (inactiv). Documentele validate si istoricul (VIES, abateri, performanta) nu se ating.
    -- Idempotent: a doua rulare nu mai gaseste nimic de mutat.
    -- Cifrele (SP-29), Status: 1 ciorna peste tot, cu exceptiile: aviz 1 sosit, 2 in receptie; transport de import < 6 = pana la costurile complete.
    -- Comanda: 2 de aprobat, 3 confirmata, 5 aprobata, 6 trimisa. NIR: 2 in numarare. Factura: 2 in aprobare. Oferta: 3 inregistrata, 5 acceptata.
    -- Cererea de oferta: 3 trimisa. Referat: 2 de aprobat, 3 aprobat. Necesar: 3 validat. Avizul sters e 9 (anulat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Filtrul pe firme (core.Company, cateva randuri) lasa cautarea pe indecsii (CompanyId, partener, ...) (SQL-16c, migrarea 2026.12.287). Nu-l
    -- primesc liniile (n-au CompanyId) si catalogul (CompanyId NULL = toate firmele; filtrul l-ar sari).
    DECLARE @K int = @KeptPartnerId, @M int = @MergedPartnerId, @Now datetime2(3) = SYSUTCDATETIME();

    -- Documentele: ciorne si deschise.
    UPDATE purch.PurchaseOrder SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] IN (1, 2, 3, 5, 6);
    UPDATE n SET PartnerId = @K
    FROM purch.SupplierDeliveryNote AS n
    WHERE n.CompanyId IN (SELECT Id FROM core.Company) AND n.PartnerId = @M AND n.[Status] IN (1, 2)
      AND NOT EXISTS (SELECT 1 FROM purch.SupplierDeliveryNote AS k
                      WHERE k.CompanyId = n.CompanyId AND k.PartnerId = @K AND k.SupplierDocKey = n.SupplierDocKey
                        AND k.SupplierDocYear = n.SupplierDocYear AND k.[Status] <> 9);
    UPDATE purch.SupplierDeliveryNote SET CarrierPartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND CarrierPartnerId = @M AND [Status] IN (1, 2);
    UPDATE purch.GoodsReceipt SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] IN (1, 2);
    UPDATE purch.SupplierReturn SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] = 1;
    UPDATE purch.SupplierInvoice SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] IN (1, 2);
    UPDATE purch.ImportCustomsDeclaration SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] = 1;
    UPDATE purch.ImportCustomsDeclaration SET BrokerPartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND BrokerPartnerId = @M AND [Status] = 1;
    UPDATE purch.ImportShipment SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] < 6;
    UPDATE q SET PartnerId = @K
    FROM purch.SupplierQuotation AS q
    WHERE q.CompanyId IN (SELECT Id FROM core.Company) AND q.PartnerId = @M AND q.[Status] IN (1, 3)
      AND NOT (q.RfqId IS NOT NULL AND EXISTS (SELECT 1 FROM purch.SupplierQuotation AS k
                                              WHERE k.RfqId = q.RfqId AND k.PartnerId = @K AND k.[Status] IN (1, 3, 5)));
    UPDATE s SET PartnerId = @K
    FROM purch.RfqSupplier AS s
    JOIN purch.Rfq AS r ON r.Id = s.RfqId
    WHERE s.PartnerId = @M AND r.[Status] IN (1, 3)
      AND NOT EXISTS (SELECT 1 FROM purch.RfqSupplier AS k WHERE k.RfqId = s.RfqId AND k.PartnerId = @K);
    UPDATE l SET SuggestedPartnerId = @K
    FROM purch.PurchaseRequestLine AS l
    JOIN purch.PurchaseRequest AS r ON r.Id = l.RequestId
    WHERE l.SuggestedPartnerId = @M AND r.[Status] IN (1, 2, 3);
    UPDATE l SET PartnerId = @K
    FROM purch.PurchaseNeedLine AS l
    JOIN purch.PurchaseNeed AS n ON n.Id = l.NeedId
    WHERE l.PartnerId = @M AND n.[Status] IN (1, 3);

    -- Blocarea pe firma (hotararea lui Aurelian, 23.12.2026, R204): unde amandoi au conditii, pastratul neblocat devine blocat cu motivul
    -- celui unit; pastratul deja blocat isi pastreaza motivul. Unde pastratul nu are conditii, blocarea vine odata cu randul mutat mai jos.
    UPDATE k SET IsBlocked = 1, BlockReason = m.BlockReason, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM purch.SupplierTerms AS k
    JOIN purch.SupplierTerms AS m ON m.CompanyId = k.CompanyId AND m.PartnerId = @M
    WHERE k.CompanyId IN (SELECT Id FROM core.Company) AND k.PartnerId = @K AND k.IsBlocked = 0 AND m.IsBlocked = 1;

    -- Conditiile furnizorului: ale celui unit trec numai in firmele in care pastratul nu are.
    UPDATE t SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM purch.SupplierTerms AS t
    WHERE t.CompanyId IN (SELECT Id FROM core.Company) AND t.PartnerId = @M AND NOT EXISTS (SELECT 1 FROM purch.SupplierTerms AS k WHERE k.CompanyId = t.CompanyId AND k.PartnerId = @K);

    -- Catalogul furnizorului: fara codurile pe care pastratul le are deja active.
    UPDATE c SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM purch.SupplierItem AS c
    WHERE c.PartnerId = @M
      AND NOT (c.SupplierCode IS NOT NULL AND c.IsActive = 1 AND EXISTS (
          SELECT 1 FROM purch.SupplierItem AS k
          WHERE k.PartnerId = @K AND k.IsActive = 1 AND k.SupplierCode IS NOT NULL AND k.CompanyKey = c.CompanyKey
            AND k.SupplierCodeKey = c.SupplierCodeKey AND k.PurchaseUomId = c.PurchaseUomId));
    -- Regulile pe denumire: fara cele active cu un tipar deja activ la pastrat, in firma (UX_SupplierItemMatchRule_Pattern).
    UPDATE r SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM purch.SupplierItemMatchRule AS r
    WHERE r.CompanyId IN (SELECT Id FROM core.Company) AND r.PartnerId = @M
      AND NOT (r.IsActive = 1 AND EXISTS (SELECT 1 FROM purch.SupplierItemMatchRule AS k
                                          WHERE k.CompanyId = r.CompanyId AND k.PartnerId = @K AND k.PatternSearch = r.PatternSearch AND k.IsActive = 1));
    UPDATE m SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM purch.SupplierUomMap AS m
    WHERE m.PartnerId = @M
      AND NOT EXISTS (SELECT 1 FROM purch.SupplierUomMap AS k WHERE k.PartnerId = @K AND k.SupplierUomKey = m.SupplierUomKey AND k.VariantKey = m.VariantKey);

    -- Listele de preturi: fara cele cu acelasi cod la pastrat in aceeasi firma.
    UPDATE l SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM purch.SupplierPriceList AS l
    WHERE l.CompanyId IN (SELECT Id FROM core.Company) AND l.PartnerId = @M
      AND NOT EXISTS (SELECT 1 FROM purch.SupplierPriceList AS k WHERE k.CompanyId = l.CompanyId AND k.PartnerId = @K AND k.CodeKey = l.CodeKey);

    -- Achizitorii: achizitorul principal al pastratului ramane; celelalte atribuiri trec.
    UPDATE a SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM purch.BuyerAssignment AS a
    WHERE a.CompanyId IN (SELECT Id FROM core.Company) AND a.PartnerId = @M
      AND NOT (a.IsPrimary = 1 AND EXISTS (SELECT 1 FROM purch.BuyerAssignment AS k WHERE k.CompanyId = a.CompanyId AND k.PartnerId = @K AND k.IsPrimary = 1));

    UPDATE purch.CostSplitTemplate SET PartnerId = @K WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M;
END;
