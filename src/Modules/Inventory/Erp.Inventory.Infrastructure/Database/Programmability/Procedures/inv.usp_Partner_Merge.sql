CREATE OR ALTER PROCEDURE inv.usp_Partner_Merge
    @KeptPartnerId   int,
    @MergedPartnerId int,
    @UserId          int
AS
BEGIN
    -- SP-25, exceptie: unificarea unui nomenclator comun muta randurile din toate firmele.
    -- Consumatorul PartenerUnificat in Stocuri (02.01, 3.6 punctul 7, decizia D6; N5.4): documentele de stoc, costurile de achizitie si rechemarile
    -- ciorna, rezervarile deschise si regulile partenerului (termen de valabilitate, rezervare) trec pe partenerul pastrat; la conflict raman
    -- regulile pastratului. Miscarile, loturile, seriile si imputarile raman pe cel unit. Idempotent: a doua rulare nu mai gaseste nimic de mutat.
    -- Cifrele (SP-29): Status = 1 ciorna (document, cost, rechemare); la rezervare 1 activa, 2 in asteptare, 3 partial livrata, 7 neacoperita.
    -- Filtrul pe firme (core.Company, cateva randuri) lasa cautarea pe indecsii (CompanyId, partener, ...) (SQL-16c, migrarea 2026.12.287).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @K int = @KeptPartnerId, @M int = @MergedPartnerId, @Now datetime2(3) = SYSUTCDATETIME();

    UPDATE inv.StockDocument SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] = 1;
    UPDATE inv.LandedCost SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] = 1;
    UPDATE inv.Recall SET SupplierPartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND SupplierPartnerId = @M AND [Status] = 1;
    -- Rezervarile deschise (activa, in asteptare, partial livrata, neacoperita) urmeaza comanda mutata de Vanzari.
    UPDATE inv.Reservation SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] IN (1, 2, 3, 7);

    UPDATE r SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM inv.PartnerShelfLifeRule AS r
    WHERE r.CompanyId IN (SELECT Id FROM core.Company) AND r.PartnerId = @M
      AND NOT EXISTS (SELECT 1 FROM inv.PartnerShelfLifeRule AS k
                      WHERE k.CompanyId = r.CompanyId AND k.PartnerId = @K AND k.ItemKey = r.ItemKey AND k.ItemGroupKey = r.ItemGroupKey);
    UPDATE r SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM inv.PartnerReservationRule AS r
    WHERE r.CompanyId IN (SELECT Id FROM core.Company) AND r.PartnerId = @M AND NOT EXISTS (SELECT 1 FROM inv.PartnerReservationRule AS k WHERE k.CompanyId = r.CompanyId AND k.PartnerId = @K);
END;
