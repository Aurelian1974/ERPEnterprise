CREATE OR ALTER PROCEDURE fa.usp_GroupTransfer_Source
    @CompanyId        int,
    @AssetDisposalId  bigint,
    @TargetCompanyId  int
AS
BEGIN
    -- Datele ciornei MFI-GRP a firmei primitoare dintr-un transfer in grup IMF-GRP validat (02.15 M5 3.6; pasul M5.4). 65651: firma primitoare
    -- e inactiva, n-are tranzactia MFI-GRP activa sau nicio grupa activa. Grupa propusa: acelasi cod; altfel o grupa cu aceeasi clasa implicita;
    -- altfel prima grupa activa (primitorul o schimba pe ciorna). Articolul trece numai daca e comun sau al firmei primitoare.
    -- Seturi: (1) tranzactia si partenerul vanzator din firma primitoare; (2) liniile; (3) regimurile vanzatorului cu lunile ramase dupa iesire.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Company WHERE Id = @TargetCompanyId AND IsActive = 1)
        THROW 65651, N'Firma primitoare a transferului în grup nu este activă.', 1;

    DECLARE @TransactionTypeId int = (
        SELECT TOP (1) Id FROM core.TransactionType
        WHERE DocumentType = 'FixedAssets.AssetIntake' AND Behavior = 'Intake.IntraGroup' AND IsActive = 1
          AND (CompanyId IS NULL OR CompanyId = @TargetCompanyId)
        ORDER BY CompanyKey DESC, Id);
    IF @TransactionTypeId IS NULL
        THROW 65651, N'Firma primitoare nu are o tranzacție activă de intrare prin transfer în grup (MFI-GRP).', 1;
    IF NOT EXISTS (SELECT 1 FROM fa.AssetGroup WHERE CompanyId = @TargetCompanyId AND IsActive = 1)
        THROW 65651, N'Firma primitoare nu are grupe de mijloace fixe active: configurați Mijloacele fixe în firma primitoare.', 1;

    SELECT @TransactionTypeId AS TransactionTypeId,
           -- Partenerul activ, neunit, care reprezinta firma vanzatoare: legatura lui sau, daca nu o are, a celor uniti in el (R128), la mai multe
           -- legaturi cea spre firma cu Id-ul cel mai mare, ca in fin.v_PartnerGroupCompany. Se porneste de la partenerii cu legatura spre firma, din
           -- indexul ei (R158), si se urca la cel efectiv.
           (SELECT TOP (1) p.Id
            FROM core.Partner AS k
            LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = k.Id
            JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, k.Id)
            WHERE k.IntraGroupCompanyId = @CompanyId
              AND p.IsActive = 1 AND p.MergedIntoId IS NULL AND (p.OwnerCompanyId IS NULL OR p.OwnerCompanyId = @TargetCompanyId)
              AND (p.IntraGroupCompanyId = @CompanyId
                   OR (p.IntraGroupCompanyId IS NULL
                       AND NOT EXISTS (SELECT 1 FROM core.v_PartnerEffective AS x JOIN core.Partner AS m ON m.Id = x.PartnerId
                                       WHERE x.EffectivePartnerId = p.Id AND m.IntraGroupCompanyId > @CompanyId)))
            ORDER BY p.Id) AS SellerPartnerId,
           d.Number, d.DocumentDate
    FROM fa.AssetDisposal AS d
    WHERE d.Id = @AssetDisposalId AND d.CompanyId = @CompanyId;

    SELECT l.Id AS DisposalLineId, a.Id AS AssetId, a.InventoryNumber, a.Name,
           CASE WHEN i.Id IS NOT NULL AND (i.OwnerCompanyId IS NULL OR i.OwnerCompanyId = @TargetCompanyId) THEN a.ItemId END AS ItemId,
           CASE WHEN i.Id IS NOT NULL AND (i.OwnerCompanyId IS NULL OR i.OwnerCompanyId = @TargetCompanyId) THEN a.ItemVariantId END AS ItemVariantId,
           a.ClassificationId, g.Code AS GroupCode, tg.Id AS TargetGroupId, ISNULL(l.IncomeAmount, 0) AS IncomeAmount, a.SerialNumber, a.ManufactureYear,
           a.WarrantyUntil
    FROM fa.AssetDisposalLine AS l
    JOIN fa.AssetDisposal AS d ON d.Id = l.AssetDisposalId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN core.Item AS i ON i.Id = a.ItemId
    OUTER APPLY (
        SELECT TOP (1) x.Id FROM fa.AssetGroup AS x
        WHERE x.CompanyId = @TargetCompanyId AND x.IsActive = 1
        ORDER BY CASE WHEN x.CodeKey = g.CodeKey THEN 0 WHEN x.DefaultClassificationId = a.ClassificationId THEN 1 ELSE 2 END, x.CodeKey) AS tg
    WHERE d.Id = @AssetDisposalId AND d.CompanyId = @CompanyId AND l.ParentLineId IS NULL
    ORDER BY l.LineNumber;

    SELECT l.Id AS DisposalLineId, b.BookCode, b.DepreciationProfileId, b.UsefulLifeMonths,
           CAST(CASE WHEN b.UsefulLifeMonths - b.PriorDepreciationMonths - ISNULL(m.Months, 0) > 0
                     THEN b.UsefulLifeMonths - b.PriorDepreciationMonths - ISNULL(m.Months, 0) ELSE 0 END AS smallint) AS RemainingMonths
    FROM fa.AssetDisposalLine AS l
    JOIN fa.AssetDisposal AS d ON d.Id = l.AssetDisposalId
    JOIN fa.AssetBook AS b ON b.AssetId = l.AssetId
    OUTER APPLY (SELECT SUM(CAST(le.MonthsDelta AS int)) AS Months FROM fa.AssetLedger AS le WHERE le.AssetId = b.AssetId AND le.BookCode = b.BookCode) AS m
    WHERE d.Id = @AssetDisposalId AND d.CompanyId = @CompanyId AND l.ParentLineId IS NULL;
END;
