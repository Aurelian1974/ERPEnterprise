CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_UninvoicedOfSupplier
    @CompanyId    int,
    @PartnerId    int,
    @DocumentDate date,
    @Variants     core.IdList READONLY
AS
BEGIN
    -- NIR-ul validat al furnizorului cu una din variantele date, inca nefacturata (02.04, A5 4.3, R315): factura cu receptie scrisa de mana ar aduce marfa a doua oara in stoc.
    -- Aceleasi NIR-uri ca la sursele propuse in inbox (purch.usp_EInvoiceInbox_ProposeSources): primite cu cel mult 60 de zile inaintea facturii, cu marfa nestornata, ale
    -- intregului grup al furnizorului (core.fn_PartnerMembers, NUCLEU §7). In plus fata de ele, marfa nefacturata returnata furnizorului nu mai e in stoc,
    -- deci nu opreste (KeptQty din purch.fn_ReceiptLineToInvoice). Articolul se cauta si pe NIR-urile celor unite cu el (purch.fn_VariantMembers), si cu alta unitate de baza:
    -- conteaza numai ca marfa e deja primita. Intoarce cel mult un rand, cel mai nou NIR: Id, Number, ItemVariantId = varianta ceruta, nu cea de pe NIR.
    -- Cifrele (SP-29): purch.GoodsReceipt.[Status] 3 = validat; IsReversal 1 = NIR de stornare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Members TABLE (PartnerId int PRIMARY KEY);
    INSERT INTO @Members (PartnerId) SELECT PartnerId FROM core.fn_PartnerMembers(@PartnerId);
    DECLARE @Goods TABLE (MemberId int NOT NULL, ItemVariantId int NOT NULL, PRIMARY KEY (MemberId, ItemVariantId));
    INSERT INTO @Goods (MemberId, ItemVariantId) SELECT x.ItemVariantId, v.Id FROM @Variants AS v CROSS APPLY purch.fn_VariantMembers(v.Id) AS x;

    SELECT TOP (1) r.Id, r.Number, g.ItemVariantId
    FROM @Members AS m
    JOIN purch.GoodsReceipt AS r ON r.CompanyId = @CompanyId AND r.PartnerId = m.PartnerId
    JOIN purch.GoodsReceiptLine AS gl ON gl.ReceiptId = r.Id
    JOIN @Goods AS g ON g.MemberId = gl.ItemVariantId
    CROSS APPLY purch.fn_ReceiptLineToInvoice(@CompanyId, gl.Id) AS rest
    WHERE r.[Status] = 3 AND r.IsReversal = 0 AND r.ReceiptDate >= DATEADD(DAY, -60, @DocumentDate) AND rest.KeptQty > 0
      AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS rv WHERE rv.ReversalOfLineId = gl.Id)
    ORDER BY r.ReceiptDate DESC, r.Id DESC, gl.Id, g.ItemVariantId;
END;
