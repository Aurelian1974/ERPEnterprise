CREATE OR ALTER FUNCTION fin.fn_MergedPartnerProfile (@CompanyId int)
RETURNS TABLE
AS
RETURN
    -- Profilul financiar ramas pe partenerii uniti in altul, pana il muta consumatorul Finantelor (fin.usp_Partner_Merge; R159), cate un rand pe partenerul
    -- efectiv (PartnerId) si rol. Citirile iau setarile din profilul efectivului, iar fara el, de aici; blocarea la plata a oricarui unit conteaza si cand
    -- efectivul are profilul lui, cum o va pastra consumatorul. Cu mai multi uniti, setarile sunt ale celui cu Id-ul cel mai mic, ca in fin.usp_OpenItem_Create.
    -- Motivele blocarii: fin.fn_PartnerBlockReason.
    -- Porneste de la partenerii uniti (putini), nu de la toate profilurile firmei.
    SELECT x.PartnerId, x.Role, x.AutoAllocationMode, x.PenaltyRatePerDay, x.PenaltyGraceDays, x.PenaltyCapAtPrincipal, x.ApplyFixedRecoveryCost,
        x.BalanceConfirmationEmail, x.CrossCurrencyRule, x.CrossCurrencyMarkupPercent, x.PaymentPriority, x.PreferredTreasuryAccountId, x.IsPaymentBlocked
    FROM (SELECT e.EffectivePartnerId AS PartnerId, f.Role, f.AutoAllocationMode, f.PenaltyRatePerDay, f.PenaltyGraceDays, f.PenaltyCapAtPrincipal,
              f.ApplyFixedRecoveryCost, f.BalanceConfirmationEmail, f.CrossCurrencyRule, f.CrossCurrencyMarkupPercent, f.PaymentPriority, f.PreferredTreasuryAccountId,
              CAST(MAX(CAST(f.IsPaymentBlocked AS tinyint)) OVER (PARTITION BY e.EffectivePartnerId, f.Role) AS bit) AS IsPaymentBlocked,
              ROW_NUMBER() OVER (PARTITION BY e.EffectivePartnerId, f.Role ORDER BY f.PartnerId) AS Place
          FROM core.v_PartnerEffective AS e
          JOIN fin.PartnerFinanceProfile AS f ON f.CompanyId = @CompanyId AND f.PartnerId = e.PartnerId) AS x
    WHERE x.Place = 1;
