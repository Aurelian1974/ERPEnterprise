CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_Effects
    @Id  bigint
AS
BEGIN
    -- SP-25, exceptie: procedura interna a validarii si stornarii iesirii, care au filtrat documentul pe firma.
    -- Valorile la iesire ale documentului (02.15 M5 3.1), cate un rand pe linie si regim: folosite de validare si stornare pentru eveniment si nota.
    -- GrantRelease (M7.8): soldul donatiei sau al plusului la inventar reluat la venituri, cu operatia intrarii (contul de debit 4753 sau 4754).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id AS LineId, l.AssetId, a.InventoryNumber, l.AssetGroupId, l.CostCenterId, l.ParentLineId, l.IncomeAmount,
           k.BookCode, k.GrossValue, k.AccumulatedDepreciation, k.ExitDepreciation, k.ExitMonths, k.Impairment, k.RevaluationReserve, k.NetValue,
           k.GrantRelease, CASE WHEN k.GrantRelease > 0 THEN
               (SELECT TOP (1) CASE t.Behavior WHEN 'Intake.Donation' THEN 'DONATION' ELSE 'COUNT_SURPLUS' END
                FROM fa.AssetLedger AS g
                JOIN fa.AssetIntake AS i ON i.Id = g.DocumentId
                JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
                WHERE g.AssetId = l.AssetId AND g.DocumentType = 'FixedAssets.AssetIntake' AND t.Behavior IN ('Intake.Donation', 'Intake.CountSurplus'))
           END AS GrantOperation
    FROM fa.AssetDisposalLine AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    JOIN fa.AssetDisposalLineBook AS k ON k.AssetDisposalLineId = l.Id
    WHERE l.AssetDisposalId = @Id
    ORDER BY l.LineNumber, k.BookCode;
END;
