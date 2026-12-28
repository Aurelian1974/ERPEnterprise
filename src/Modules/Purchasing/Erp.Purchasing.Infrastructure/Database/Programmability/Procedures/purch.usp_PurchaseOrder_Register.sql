CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Register
    @CompanyId   int,
    @Today       date,
    @View        tinyint = 7,
    @PartnerId   int = NULL,
    @BuyerUserId int = NULL,
    @Search      nvarchar(300) = NULL,
    @Skip        int,
    @Take        int
AS
BEGIN
    -- Registrul comenzilor de pe ecran (02.04 A3 4.5; R258): o pagina, apoi totalul pe filtru. Vederea (@View, cu numerele din purch.fn_PurchaseOrderViews),
    -- furnizorul (cu tot grupul unificat, SP-24), responsabilul si cautarea (numar, furnizor) se aplica inaintea paginarii. @Search vine cu caracterele speciale ale lui LIKE marcate literal.
    -- Ordinea: cele mai noi intai; la vederea 8 (asteptate pana azi), dupa data asteptata, cele mai vechi intai.
    -- Doua seturi: randurile paginii si totalul, numarat separat, ca o pagina de dincolo de capat (goala) sa-l poarte tot pe cel real.
    -- Pagina se alege intai numai pe chei, iar primitul, facturatul si data asteptata se calculeaza apoi pentru comenzile ei, nu pentru toate cele din vedere.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Key nvarchar(300) = UPPER(@Search);

    WITH PageKeys AS (
        SELECT r.Id, r.DocDate, CASE WHEN @View = 8 THEN r.NextExpectedDate END AS SortDate
        FROM purch.fn_PurchaseOrderViews(@CompanyId, @Today) AS v
        JOIN purch.fn_PurchaseOrderRows(@CompanyId, @Today) AS r ON r.Id = v.PurchaseOrderId
        WHERE v.[View] = @View AND (@PartnerId IS NULL OR r.PartnerId IN (SELECT m.PartnerId FROM core.fn_PartnerMembers(@PartnerId) AS m)) AND (@BuyerUserId IS NULL OR r.BuyerUserId = @BuyerUserId)
          AND (@Search IS NULL OR r.NumberKey LIKE N'%' + @Key + N'%' OR r.PartnerNameSearch LIKE @Search + N'%')
        ORDER BY SortDate, r.DocDate DESC, r.Id DESC
        OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY)
    SELECT r.Id, r.Number, r.DocDate, r.PartnerId, r.PartnerName, r.BuyerUserId, r.CurrencyCode, r.[Status], r.Revision, r.ConfirmationRequired, r.NetAmount,
           r.NetAmountRon, r.TotalAmount, r.SentAt, r.RequiredLevel, r.CurrentLevel, r.NextExpectedDate, r.ReceivedPct, r.InvoicedPct, r.IsOverdue, r.RowVersion
    FROM PageKeys AS k
    JOIN purch.fn_PurchaseOrderRows(@CompanyId, @Today) AS r ON r.Id = k.Id
    ORDER BY k.SortDate, k.DocDate DESC, k.Id DESC
    OPTION (RECOMPILE);

    SELECT COUNT(*) AS Total
    FROM purch.fn_PurchaseOrderViews(@CompanyId, @Today) AS v
    JOIN purch.fn_PurchaseOrderRows(@CompanyId, @Today) AS r ON r.Id = v.PurchaseOrderId
    WHERE v.[View] = @View AND (@PartnerId IS NULL OR r.PartnerId IN (SELECT m.PartnerId FROM core.fn_PartnerMembers(@PartnerId) AS m)) AND (@BuyerUserId IS NULL OR r.BuyerUserId = @BuyerUserId)
      AND (@Search IS NULL OR r.NumberKey LIKE N'%' + @Key + N'%' OR r.PartnerNameSearch LIKE @Search + N'%')
    OPTION (RECOMPILE);
END;
