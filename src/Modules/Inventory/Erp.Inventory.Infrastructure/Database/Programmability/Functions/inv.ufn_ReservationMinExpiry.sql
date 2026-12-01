CREATE OR ALTER FUNCTION inv.ufn_ReservationMinExpiry (@CompanyId int, @ItemVariantId int, @PartnerId int, @RequiredDate date)
RETURNS TABLE
AS
RETURN
    -- Termenul minim al loturilor eligibile pentru rezervarea unui client (02.05, S5 regula 4, S4 3.2): data ceruta plus durata minima ramasa a
    -- clientului (regula pe model, apoi pe grupa, apoi setarea modelului). Fara client sau fara durata minima: NULL (orice lot e eligibil).
    SELECT CASE WHEN @PartnerId IS NOT NULL AND COALESCE(pi.MinRemainingDays, pg.MinRemainingDays, s.MinRemainingShelfLifeDays, 0) > 0
                THEN DATEADD(DAY, COALESCE(pi.MinRemainingDays, pg.MinRemainingDays, s.MinRemainingShelfLifeDays), @RequiredDate) END AS MinExpiryDate
    FROM core.ItemVariant AS v
    JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN inv.ItemStockSettings AS s ON s.CompanyId = @CompanyId AND s.ItemId = i.Id
    LEFT JOIN inv.PartnerShelfLifeRule AS pi ON pi.CompanyId = @CompanyId AND pi.PartnerId = @PartnerId AND pi.ItemId = i.Id
    LEFT JOIN inv.PartnerShelfLifeRule AS pg ON pg.CompanyId = @CompanyId AND pg.PartnerId = @PartnerId AND pg.ItemGroupId = i.ItemGroupId
    WHERE v.Id = @ItemVariantId;
