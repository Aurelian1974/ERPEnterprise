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
    -- PartnerId, ...), la fel dispozitiile si ordinele de plata (SQL-16c; migrarile 2026.12.273 si 2026.12.287). Filtrul CompanyId IN (SELECT Id FROM
    -- core.Company) nu impune insa cautarea in ei: serverul il elimina, fiindca cheia straina valida il face mereu adevarat, deci tabelele se pot parcurge
    -- (R262). Profilul e cautat dupa cheie, cu firmele intr-o variabila tabel.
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
    -- celui unit trece pe pastrat, cu motivul ei: cand era blocat si pastratul, motivele se alatura (core.fn_BlockReasonJoin, cel mult 500 de unitati
    -- UTF-16; R159). Trecuta, nu mai ramane si pe profilul celui unit.
    -- Intai se blocheaza cheile partenerului efectiv al grupului, chiar daca nu are profil, ca in fin.usp_PartnerFinanceProfile_Save (SP-16): altfel o
    -- salvare facuta in acelasi timp si mutarea profilului s-ar astepta una pe alta.
    DECLARE @Effective int = COALESCE((SELECT m.PartnerId FROM core.fn_PartnerMembers(@K) AS m
                                       JOIN core.Partner AS p ON p.Id = m.PartnerId AND p.MergedIntoId IS NULL), @K);
    DECLARE @Company TABLE (Id int PRIMARY KEY);
    INSERT INTO @Company (Id) SELECT Id FROM core.Company;
    DECLARE @Locked TABLE (Id int PRIMARY KEY);
    INSERT INTO @Locked (Id)
    SELECT f.Id
    FROM @Company AS c
    INNER LOOP JOIN fin.PartnerFinanceProfile AS f WITH (UPDLOCK, HOLDLOCK, FORCESEEK (UQ_PartnerFinanceProfile_CompanyId_PartnerId_Role (CompanyId, PartnerId)))
        ON f.CompanyId = c.Id AND f.PartnerId = @Effective;
    UPDATE k SET IsPaymentBlocked = 1, ModifiedAt = @Now, ModifiedBy = @UserId,
        BlockReason = core.fn_BlockReasonJoin(CASE WHEN k.IsPaymentBlocked = 1 THEN k.BlockReason END, m.BlockReason, 500)
    FROM @Company AS c
    JOIN fin.PartnerFinanceProfile AS k WITH (FORCESEEK (UQ_PartnerFinanceProfile_CompanyId_PartnerId_Role (CompanyId, PartnerId)))
        ON k.CompanyId = c.Id AND k.PartnerId = @K
    JOIN fin.PartnerFinanceProfile AS m ON m.CompanyId = k.CompanyId AND m.Role = k.Role AND m.PartnerId = @M
    WHERE m.IsPaymentBlocked = 1;
    UPDATE m SET IsPaymentBlocked = 0, BlockReason = NULL, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM @Company AS c
    JOIN fin.PartnerFinanceProfile AS m WITH (FORCESEEK (UQ_PartnerFinanceProfile_CompanyId_PartnerId_Role (CompanyId, PartnerId)))
        ON m.CompanyId = c.Id AND m.PartnerId = @M
    JOIN fin.PartnerFinanceProfile AS k ON k.CompanyId = m.CompanyId AND k.Role = m.Role AND k.PartnerId = @K
    WHERE m.IsPaymentBlocked = 1;
    UPDATE p SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM @Company AS c
    JOIN fin.PartnerFinanceProfile AS p WITH (FORCESEEK (UQ_PartnerFinanceProfile_CompanyId_PartnerId_Role (CompanyId, PartnerId)))
        ON p.CompanyId = c.Id AND p.PartnerId = @M
    WHERE NOT EXISTS (SELECT 1 FROM fin.PartnerFinanceProfile AS k WHERE k.CompanyId = p.CompanyId AND k.Role = p.Role AND k.PartnerId = @K);

    -- Regulile.
    UPDATE fin.MatchingRule SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M;
    UPDATE fin.AccountMappingRule SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE PartnerId = @M;
END;
