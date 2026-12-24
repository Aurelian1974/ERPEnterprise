CREATE OR ALTER PROCEDURE fin.usp_Partner_Merge
    @KeptPartnerId   int,
    @MergedPartnerId int,
    @UserId          int
AS
BEGIN
    -- SP-25, exceptie: unificarea unui nomenclator comun muta randurile din toate firmele.
    -- Consumatorul PartenerUnificat in Finante (02.01, 3.6 punctul 7, decizia D6; N5.4): ciornele (dispozitii de casa, ordine de plata, importul
    -- soldurilor initiale), liniile de extras nevalidate si datele proprii (profilul financiar, regulile de potrivire bancara si de mapare) trec pe
    -- partenerul pastrat. Partidele, notele contabile, registrele, confirmarile de sold, penalitatile, propunerile de plata si instrumentele de plata
    -- raman pe cel unit: soldul si fisa le citesc pe partenerul efectiv (N5.6). La conflict raman datele pastratului; blocarea platilor se pastreaza.
    -- Idempotent: a doua rulare nu mai gaseste nimic de mutat.
    -- Cifrele (SP-29): Status = 1 ciorna (dispozitie, ordin de plata, import); MatchStatus 1 nepotrivita, 2 propusa, 3 explicata (4 validata).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Coloanele de partener filtrate aici au indecsi (cei lipsa, in migrarea 2026.12.267). Profilul si regulile de potrivire au index (CompanyId,
    -- PartnerId, ...), cautat prin filtrul pe firme (SQL-16c, migrarea 2026.12.273), la fel dispozitiile si ordinele de plata (2026.12.287).
    -- Celelalte nu-l primesc: liniile de extras si randurile importului nu au CompanyId, iar regulile de mapare au CompanyId NULL pentru toate
    -- firmele (filtrul le-ar sari).
    DECLARE @K int = @KeptPartnerId, @M int = @MergedPartnerId, @Now datetime2(3) = SYSUTCDATETIME();

    -- Ciornele.
    UPDATE fin.CashDocument SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] = 1;
    UPDATE fin.PaymentOrder SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] = 1;
    UPDATE r SET PartnerId = @K
    FROM fin.OpeningBalanceImportRow AS r
    JOIN fin.OpeningBalanceImport AS i ON i.Id = r.ImportId
    WHERE r.PartnerId = @M AND i.[Status] = 1;

    -- Liniile de extras nevalidate (nepotrivite, propuse, explicate) si partile lor.
    UPDATE fin.BankStatementLine SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE PartnerId = @M AND MatchStatus IN (1, 2, 3);
    UPDATE p SET PartnerId = @K
    FROM fin.BankStatementLinePart AS p
    JOIN fin.BankStatementLine AS l ON l.Id = p.BankStatementLineId
    WHERE p.PartnerId = @M AND l.MatchStatus IN (1, 2, 3);

    -- Profilul financiar: al celui unit trece in firma si rolul in care pastratul nu are; altfel ramane al pastratului, dar blocarea platilor
    -- celui unit se pastreaza.
    UPDATE k SET IsPaymentBlocked = 1, BlockReason = m.BlockReason, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM fin.PartnerFinanceProfile AS k
    JOIN fin.PartnerFinanceProfile AS m ON m.CompanyId = k.CompanyId AND m.Role = k.Role AND m.PartnerId = @M
    WHERE k.CompanyId IN (SELECT Id FROM core.Company) AND k.PartnerId = @K AND k.IsPaymentBlocked = 0 AND m.IsPaymentBlocked = 1;
    UPDATE p SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM fin.PartnerFinanceProfile AS p
    WHERE p.CompanyId IN (SELECT Id FROM core.Company) AND p.PartnerId = @M
      AND NOT EXISTS (SELECT 1 FROM fin.PartnerFinanceProfile AS k WHERE k.CompanyId = p.CompanyId AND k.Role = p.Role AND k.PartnerId = @K);

    -- Regulile.
    UPDATE fin.MatchingRule SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M;
    UPDATE fin.AccountMappingRule SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE PartnerId = @M;
END;
