CREATE OR ALTER PROCEDURE sales.usp_Invoice_Context
    @CompanyId          int,
    @PartnerId          int,
    @DocDate            date,
    @VariantIds         nvarchar(max),
    @ScheduleTemplateId int = NULL
AS
BEGIN
    -- Contextul facturii (02.03, V5 3.2, 3.4, 3.10): (1) clientul (tipul, codul fiscal, tara si UE, platitor de TVA, CNP-ul), conditiile lui (autoritate
    -- publica, sablonul de scadente) si setarile V5 ale firmei; (2) articolele (stocabil, taxare inversa interna, NC); (3) cotele de TVA; (4) motivele de
    -- scutire active (si seria facturilor de avans, V5.2); (5) transele sablonului cerut sau, fara el, ale celui din conditii; (6) modalitatile de plata numerar (Kind 1); (7) unitatea generica;
    -- (8) regulile e-Factura active ale firmei si cele livrate (V5.5).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Template int = @ScheduleTemplateId;
    IF @Template IS NULL
        SELECT @Template = PaymentScheduleTemplateId FROM sales.CustomerTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId;

    SELECT p.Id AS PartnerId, p.Name AS PartnerName, p.PartnerType, p.FiscalCode, ISNULL(p.CountryCode, 'RO') AS CountryCode,
           CAST(ISNULL(c.IsEu, 0) AS bit) AS PartnerIsEu, p.VatPayer AS PartnerVatPayer,
           CAST(CASE WHEN p.PersonalIdEncrypted IS NULL THEN 0 ELSE 1 END AS bit) AS HasPersonalId,
           CAST(ISNULL(ct.IsPublicAuthority, 0) AS bit) AS IsPublicAuthority, CAST(ISNULL(ct.AuthorityLongerTermAllowed, 0) AS bit) AS AuthorityLongerTermAllowed,
           ct.PaymentScheduleTemplateId, ISNULL(s.MaxPaymentTermDays, 60) AS MaxPaymentTermDays, ISNULL(s.PublicAuthorityMaxTermDays, 30) AS PublicAuthorityMaxTermDays,
           CAST(ISNULL(s.CashPaymentLimitCheck, 1) AS bit) AS CashPaymentLimitCheck, ISNULL(s.CashPaymentLimitAmount, 5000) AS CashPaymentLimitAmount,
           ISNULL(s.EInvoiceSendDeadlineDays, 5) AS EInvoiceSendDeadlineDays, CAST(ISNULL(s.EInvoiceForeignPartners, 0) AS bit) AS EInvoiceForeignPartners,
           CAST(ISNULL(s.PodRequiredForInvoice, 0) AS bit) AS PodRequiredForInvoice, s.DefaultPaymentMethodId, s.AdvanceInvoiceSeriesId
    FROM core.Partner AS p
    LEFT JOIN core.Country AS c ON c.Code = p.CountryCode
    LEFT JOIN sales.CustomerTerms AS ct ON ct.CompanyId = @CompanyId AND ct.PartnerId = p.Id
    LEFT JOIN sales.SalesSettings AS s ON s.CompanyId = @CompanyId
    WHERE p.Id = @PartnerId;

    SELECT v.Id AS ItemVariantId, CAST(ISNULL(i.IsStockable, 0) AS bit) AS IsStockable, i.DomesticReverseChargeCode, i.CnCode
    FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId
    WHERE v.Id IN (SELECT TRY_CAST([value] AS int) FROM OPENJSON(@VariantIds));

    SELECT Id, Code, Category, [Percent], ValidFrom, ValidTo FROM core.VatRate ORDER BY Category, ValidFrom DESC;

    SELECT Id, Code, VatCategoryCode AS Category, MentionText, IsDefault FROM core.VatExemptionReason WHERE IsActive = 1 ORDER BY VatCategoryCode, Code;

    SELECT l.Pct, l.DaysAfter
    FROM sales.PaymentScheduleTemplateLine AS l JOIN sales.PaymentScheduleTemplate AS t ON t.Id = l.TemplateId
    WHERE l.TemplateId = @Template AND t.IsActive = 1 AND (t.CompanyId IS NULL OR t.CompanyId = @CompanyId)
    ORDER BY l.Seq;

    SELECT Id FROM core.PaymentMethod WHERE Kind = 1;

    -- (7) unitatea generica (UN/ECE C62), pentru liniile fara articol ale facturii de avans si ale regularizarii (V5.2).
    SELECT TOP (1) Id FROM core.UnitOfMeasure WHERE UneceCode = 'C62' ORDER BY Id;

    -- (8) regulile e-Factura (V5 3.7, V5.5): cele livrate si ale firmei, active; alegerea o face aplicatia dupa tipul clientului si data facturii.
    SELECT PartnerScope, Mode, ValidFrom, ValidTo, CAST(CASE WHEN CompanyId IS NULL THEN 0 ELSE 1 END AS bit) AS IsCompanyRule
    FROM sales.EInvoiceScopeRule
    WHERE IsActive = 1 AND (CompanyId IS NULL OR CompanyId = @CompanyId);
END;
