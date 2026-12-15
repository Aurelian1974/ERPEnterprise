CREATE OR ALTER PROCEDURE fa.usp_GroupTransfer_Lives
    @CompanyId      int,
    @AssetIntakeId  bigint
AS
BEGIN
    -- Durata ramasa la vanzator pentru liniile ciornei MFI-GRP a firmei primitoare (02.15 M5 3.6, optiunea pe document; plan 5.1, 13.12.2026):
    -- pe fiecare linie si regim al fisei vandute, lunile ramase dupa iesire, cu aceeasi formula ca fa.usp_GroupTransfer_Source. Fisa vanzatorului
    -- e in alta firma a grupului; se citesc numai regimurile ei (cod, profil, luni). Fara randuri: intrarea nu e din transfer in grup.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT il.LineNumber, b.BookCode, b.DepreciationProfileId,
           CAST(CASE WHEN b.UsefulLifeMonths - b.PriorDepreciationMonths - ISNULL(m.Months, 0) > 0
                     THEN b.UsefulLifeMonths - b.PriorDepreciationMonths - ISNULL(m.Months, 0) ELSE 0 END AS smallint) AS RemainingMonths
    FROM fa.AssetIntake AS i
    JOIN fa.AssetIntakeLine AS il ON il.AssetIntakeId = i.Id
    JOIN fa.AssetDisposalLine AS dl ON dl.Id = il.SourceLineId AND dl.AssetDisposalId = il.SourceDocumentId
    JOIN fa.AssetDisposal AS d ON d.Id = dl.AssetDisposalId AND d.CompanyId <> @CompanyId
    JOIN fa.AssetBook AS b ON b.AssetId = dl.AssetId
    OUTER APPLY (SELECT SUM(CAST(le.MonthsDelta AS int)) AS Months FROM fa.AssetLedger AS le WHERE le.AssetId = b.AssetId AND le.BookCode = b.BookCode) AS m
    WHERE i.Id = @AssetIntakeId AND i.CompanyId = @CompanyId AND il.SourceDocumentType = 'FixedAssets.AssetDisposal'
    ORDER BY il.LineNumber, b.BookCode;
END;
