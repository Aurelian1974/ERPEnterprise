CREATE OR ALTER PROCEDURE fa.usp_Saft_Assets
    @CompanyId  int,
    @FromMonth  date,
    @ToMonth    date
AS
BEGIN
    -- Sectiunea de active a D406 anuale (SAF-T Active; 02.15 M7 3.4, 6; pasul M7.6), pe regimul contabil, din jurnal, fara obiectele de inventar (natura 5).
    -- Setul 1 (MasterFiles/Assets): fisele in evidenta in perioada (sold la inceput sau miscari in perioada), cu valoarea bruta la inceput si la sfarsit,
    -- intrarile (achizitii si modernizari), transferurile, iesirile (bruta scoasa), amortizarea perioadei, reevaluarea, deprecierea, amortizarea cumulata si
    -- valorile nete (bruta - amortizare - depreciere). Setul 2 (SourceDocuments/AssetTransactions): miscarile perioadei pe fisa si document, cu codul din
    -- nomenclatorul ANAF al miscarilor de active (10 achizitie ... 130 alte tranzactii), valoarea de achizitie (numai la intrari), variatia valorii
    -- contabile (scaderile negative) si suma tranzactiei (castigul sau pierderea la vanzare, variatia neta la reevaluare).
    -- Furnizorul fisei (fa.Asset.SupplierPartnerId, din receptie) intra in setul 1 pentru elementul optional AssetSupplier (5.1, 12.12.2026).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id AS AssetId, a.InventoryNumber, g.AssetAccountCode AS AccountCode, a.Name, a.IntakeDate, a.CommissioningDate,
           COALESCE(c.Code, g.Code) AS ValuationClass, b.UsefulLifeMonths, p.Method AS DepreciationMethod,
           SUM(CASE WHEN l.PeriodDate < @FromMonth THEN l.GrossDelta ELSE 0 END) AS GrossBegin,
           SUM(l.GrossDelta) AS GrossEnd,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.MovementType IN ('INTAKE', 'IMPROVEMENT') THEN l.GrossDelta ELSE 0 END) AS Additions,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.MovementType IN ('RECLASS', 'TRANSFER', 'COMPOSE', 'MERGE_OUT', 'MERGE_IN', 'SPLIT_OUT', 'SPLIT_IN')
                    THEN l.GrossDelta ELSE 0 END) AS Transfers,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.MovementType = 'DISPOSAL' THEN -l.GrossDelta ELSE 0 END) AS Disposals,
           SUM(CASE WHEN l.PeriodDate < @FromMonth THEN l.GrossDelta - l.DepreciationDelta - l.ImpairmentDelta ELSE 0 END) AS BookValueBegin,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.MovementType = 'DEPRECIATION' THEN l.DepreciationDelta ELSE 0 END) AS DepreciationForPeriod,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.MovementType = 'REVALUATION' THEN l.GrossDelta - l.DepreciationDelta ELSE 0 END) AS Appreciation,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth THEN l.ImpairmentDelta ELSE 0 END) AS Impairment,
           SUM(l.DepreciationDelta) AS AccumulatedDepreciation,
           SUM(l.GrossDelta - l.DepreciationDelta - l.ImpairmentDelta) AS BookValueEnd,
           sp.Name AS SupplierName, sp.Code AS SupplierCode, sp.FiscalCode AS SupplierFiscalCode, sp.Address AS SupplierAddress, sp.City AS SupplierCity,
           sp.CountryCode AS SupplierCountryCode,
           -- InvestmentSupport: restul 475x de reluat la sfarsitul perioadei (raspunsul 14 al contabilului, plan 5.1).
           ISNULL((SELECT gr.Remaining FROM fa.tvf_AssetGrantAt(@CompanyId, EOMONTH(@ToMonth)) AS gr WHERE gr.AssetId = a.Id), 0) AS InvestmentSupport,
           CAST(ISNULL(cn.IsEu, 0) AS bit) AS SupplierIsEu
    FROM fa.AssetLedger AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN fa.AssetClassification AS c ON c.Id = a.ClassificationId
    LEFT JOIN fa.AssetBook AS b ON b.AssetId = a.Id AND b.BookCode = 'BOOK'
    LEFT JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
    LEFT JOIN core.Partner AS sp ON sp.Id = a.SupplierPartnerId
    LEFT JOIN core.Country AS cn ON cn.Code = sp.CountryCode
    WHERE a.CompanyId = @CompanyId AND l.BookCode = 'BOOK' AND l.PeriodDate <= @ToMonth AND g.Nature <> 5
    GROUP BY a.Id, a.InventoryNumber, g.AssetAccountCode, a.Name, a.IntakeDate, a.CommissioningDate, c.Code, g.Code, b.UsefulLifeMonths, p.Method,
             sp.Name, sp.Code, sp.FiscalCode, sp.Address, sp.City, sp.CountryCode, cn.IsEu
    HAVING SUM(CASE WHEN l.PeriodDate >= @FromMonth THEN 1 ELSE 0 END) > 0
        OR SUM(CASE WHEN l.PeriodDate < @FromMonth THEN l.GrossDelta ELSE 0 END) <> 0
        OR SUM(CASE WHEN l.PeriodDate < @FromMonth THEN l.DepreciationDelta ELSE 0 END) <> 0
    ORDER BY a.InventoryNumber
    OPTION (RECOMPILE);

    WITH moves AS (
        SELECT l.AssetId, a.InventoryNumber, l.MovementType, l.DocumentType, l.DocumentId, MIN(l.Id) AS FirstId, MIN(l.PeriodDate) AS PeriodDate,
               SUM(l.GrossDelta) AS GrossDelta, SUM(l.GrossDelta - l.DepreciationDelta - l.ImpairmentDelta) AS BookValueDelta,
               SUM(l.GrossDelta - l.DepreciationDelta) AS RevaluationDelta, SUM(l.ImpairmentDelta) AS ImpairmentDelta
        FROM fa.AssetLedger AS l
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
        WHERE a.CompanyId = @CompanyId AND l.BookCode = 'BOOK' AND l.PeriodDate BETWEEN @FromMonth AND @ToMonth AND g.Nature <> 5
        GROUP BY l.AssetId, a.InventoryNumber, l.MovementType, l.DocumentType, l.DocumentId
    )
    SELECT m.FirstId AS Id, m.AssetId, m.InventoryNumber, m.MovementType,
           CASE m.MovementType
               WHEN 'INTAKE' THEN CASE WHEN t.Behavior = 'Intake.CountSurplus' THEN '80' ELSE '10' END
               -- Plan 5.4 (13.12.2026, varianta defensiva aleasa de responsabilul proiectului): modernizarea pe 130 („Alte tranzactii”), nomenclatorul
               -- neavand cod propriu; gruparea si divizarea fiselor (restructurarea) pe 40, valoarea trecand intre fise fara sa iasa din registru.
               WHEN 'IMPROVEMENT' THEN '130'
               WHEN 'DEPRECIATION' THEN '30'
               WHEN 'RECLASS' THEN '40'
               WHEN 'TRANSFER' THEN '40'
               WHEN 'COMPOSE' THEN '40'
               WHEN 'MERGE_OUT' THEN '40'
               WHEN 'MERGE_IN' THEN '40'
               WHEN 'SPLIT_OUT' THEN '40'
               WHEN 'SPLIT_IN' THEN '40'
               WHEN 'DISPOSAL' THEN CASE dsp.DisposalKind WHEN 'SALE' THEN '20' WHEN 'SCRAP' THEN '50' WHEN 'SHORTAGE' THEN '90' WHEN 'DONATION' THEN '120'
                                    ELSE '130' END
               WHEN 'IMPAIRMENT' THEN CASE WHEN m.ImpairmentDelta >= 0 THEN '100' ELSE '110' END
               WHEN 'REVALUATION' THEN CASE WHEN m.RevaluationDelta >= 0 THEN '70' ELSE '60' END
               ELSE '130'
           END AS TypeCode,
           m.DocumentType, m.DocumentId, d.Number AS DocumentNumber, COALESCE(d.DocumentDate, EOMONTH(m.PeriodDate)) AS TransactionDate,
           CASE WHEN m.MovementType IN ('INTAKE', 'IMPROVEMENT') THEN m.GrossDelta ELSE 0 END AS AcquisitionCost,
           m.BookValueDelta AS BookValue,
           CASE WHEN m.MovementType = 'REVALUATION' THEN m.RevaluationDelta
                -- Venitul cu notele de credit valorice pana la sfarsitul perioadei (decizia D4).
                WHEN m.MovementType = 'DISPOSAL' AND dsp.DisposalKind = 'SALE' THEN ISNULL(dl.IncomeAmount, 0) + m.BookValueDelta
                    + (SELECT ISNULL(SUM(j.Amount), 0) FROM fa.AssetDisposalIncomeAdjustment AS j WHERE j.AssetDisposalLineId = dl.Id AND j.AdjustmentDate <= EOMONTH(@ToMonth))
                ELSE 0 END AS Amount
    FROM moves AS m
    OUTER APPLY (
        SELECT Number, AccountingDate AS DocumentDate FROM fa.AssetIntake WHERE m.DocumentType = 'FixedAssets.AssetIntake' AND Id = m.DocumentId
        UNION ALL SELECT Number, DocumentDate FROM fa.AssetDisposal WHERE m.DocumentType = 'FixedAssets.AssetDisposal' AND Id = m.DocumentId
        UNION ALL SELECT Number, DocumentDate FROM fa.AssetTransfer WHERE m.DocumentType = 'FixedAssets.AssetTransfer' AND Id = m.DocumentId
        UNION ALL SELECT Number, DocumentDate FROM fa.AssetValueChange WHERE m.DocumentType = 'FixedAssets.AssetValueChange' AND Id = m.DocumentId
        UNION ALL SELECT Number, DocumentDate FROM fa.AssetConservation WHERE m.DocumentType = 'FixedAssets.AssetConservation' AND Id = m.DocumentId
        UNION ALL SELECT Number, DocumentDate FROM fa.AssetRestructure WHERE m.DocumentType = 'FixedAssets.AssetRestructure' AND Id = m.DocumentId
        UNION ALL SELECT Number, EOMONTH(PeriodMonth) FROM fa.DepreciationRun WHERE m.DocumentType = 'FixedAssets.DepreciationRun' AND Id = m.DocumentId
    ) AS d
    LEFT JOIN fa.AssetIntake AS i ON m.DocumentType = 'FixedAssets.AssetIntake' AND i.Id = m.DocumentId
    LEFT JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
    LEFT JOIN fa.AssetDisposal AS dsp ON m.DocumentType = 'FixedAssets.AssetDisposal' AND dsp.Id = m.DocumentId
    LEFT JOIN fa.AssetDisposalLine AS dl ON dl.AssetDisposalId = dsp.Id AND dl.AssetId = m.AssetId
    ORDER BY m.FirstId
    OPTION (RECOMPILE);
END;
